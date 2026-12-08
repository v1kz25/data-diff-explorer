using System.Collections.ObjectModel;
using DuckDB.NET.Data;

namespace DataDiffExplorer.Core;

public enum RowChangeKind { Added, Removed, Modified }
public enum DiffStage { Validating, Materializing, Ready }
public sealed record DiffSummary(long Added, long Removed, long Modified)
{
    public long Total => Added + Removed + Modified;
}
public sealed record DiffFilter(RowChangeKind? Kind = null, string? ChangedColumn = null, string? TextColumn = null, string Text = "");
public sealed record DiffCursor(Guid SessionId, long After, DiffFilter? Filter = null);
public sealed record RowDifference(long Position, RowChangeKind Kind, object Key,
    IReadOnlyDictionary<string, object?>? Before, IReadOnlyDictionary<string, object?>? After);
public sealed record DiffPage(IReadOnlyList<RowDifference> Rows, DiffCursor? Next);
public sealed record DiffSourceEvidence(TableReference Table, string Key, KeyQuality Quality, IReadOnlyList<ColumnSchema> Columns);
public sealed class AmbiguousKeyException(KeyValidation quality) : InvalidOperationException("Hay claves ausentes o duplicadas; no se puede generar un diff fiable.")
{
    public KeyValidation Quality { get; } = quality;
}

/// <summary>Immutable local result, exact/binary comparison, one explicit key per side. No UI or export.</summary>
public sealed class RowDiffSession : IAsyncDisposable
{
    public const int MaxPageSize = 100;
    public const int MaxColumns = 32;
    public const int MaxTextLength = 4096;
    public const int MaxBinaryLength = FlatCell.MaxBinaryLength;
    private readonly DiffWorkspace workspace;
    private readonly IReadOnlyList<ColumnSchema> leftColumns, rightColumns;
    private readonly SemaphoreSlim gate = new(1, 1);
    private bool disposed;
    public Guid Id { get; } = Guid.NewGuid();
    public DiffSummary Summary { get; }
    public DiffSourceEvidence LeftEvidence { get; }
    public DiffSourceEvidence RightEvidence { get; }
    public SchemaReport SchemaChanges { get; }
    private readonly string leftPath, rightPath;
    // Diagnostics only: this private directory must never be treated as an input or a durable project.
    public string WorkingDirectory => workspace.DirectoryPath;

    private RowDiffSession(DiffWorkspace work, DatasetSchema left, DatasetSchema right, KeyMapping keys, KeyValidation quality, DiffSummary summary)
    {
        workspace = work; leftColumns = left.Columns.ToArray(); rightColumns = right.Columns.ToArray(); Summary = summary;
        leftPath = Path.GetFullPath(left.Source.Path); rightPath = Path.GetFullPath(right.Source.Path);
        LeftEvidence = new(left.Source.Table, keys.LeftColumn, quality.Left, Array.AsReadOnly(leftColumns.ToArray()));
        RightEvidence = new(right.Source.Table, keys.RightColumn, quality.Right, Array.AsReadOnly(rightColumns.ToArray()));
        var changes = SchemaComparisonService.Compare(left, right);
        SchemaChanges = changes with { Changes = Array.AsReadOnly(changes.Changes.ToArray()) };
    }

    internal bool IsProtectedReportPath(string path) => new[] { leftPath, rightPath }.Contains(path, StringComparer.OrdinalIgnoreCase) ||
        path.StartsWith(WorkingDirectory + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    public static Task<RowDiffSession> CreateAsync(DatasetSchema left, DatasetSchema right, KeyMapping mapping,
        CancellationToken token = default, IProgress<DiffStage>? progress = null) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        ValidateContract(left, right, mapping);
        var work = new DiffWorkspace();
        try
        {
            var db = work.Connection;
            progress?.Report(DiffStage.Validating);
            var aPath = LocalDuckDbReader.ValidatePath(left.Source.Path);
            var bPath = LocalDuckDbReader.ValidatePath(right.Source.Path);
            Attach(db, aPath, "source_a", token);
            var bCatalog = string.Equals(aPath, bPath, OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal)
                ? "source_a" : "source_b";
            if (bCatalog == "source_b") Attach(db, bPath, bCatalog, token);
            Execute(db, "SET enable_external_access=false; SET lock_configuration=true; BEGIN TRANSACTION;", token);
            var a = Relation("source_a", left.Source.Table); var b = Relation(bCatalog, right.Source.Table);
            foreach (var (schema, catalog) in new[] { (left, "source_a"), (right, bCatalog) })
            {
                SchemaComparisonService.EnsurePhysicalTable(db, schema.Source.Table, catalog);
                if (!SchemaComparisonService.ReadColumns(db, schema.Source.Table, catalog).SequenceEqual(schema.Columns))
                    throw new ArgumentException("El esquema ha cambiado. Vuelve a cargar y validar las fuentes.");
                ValidateValues(db, Relation(catalog, schema.Source.Table), schema.Columns, token);
            }
            var quality = new KeyValidation(CheckKey(db, a, Key(left, mapping.LeftColumn), token),
                CheckKey(db, b, Key(right, mapping.RightColumn), token));
            if (!quality.IsValid) throw new AmbiguousKeyException(quality);
            progress?.Report(DiffStage.Materializing);
            var aKey = Expression("a", Key(left, mapping.LeftColumn)); var bKey = Expression("b", Key(right, mapping.RightColumn));
            var changed = string.Join(" OR ", left.Columns.Where(c => c.Name != mapping.LeftColumn)
                .Select(c => $"{Expression("a", c)} IS DISTINCT FROM {Expression("b", c)}"));
            if (changed.Length == 0) changed = "false";
            var values = left.Columns.Select((c, i) => $"a.{Q(c.Name)} AS l{i}")
                .Concat(right.Columns.Select((c, i) => $"b.{Q(c.Name)} AS r{i}"));
            var key = $"coalesce({aKey},{bKey})";
            Execute(db, $"CREATE TABLE diff_rows AS SELECT row_number() OVER(ORDER BY {key}) AS position," +
                $"CASE WHEN {aKey} IS NULL THEN 'Added' WHEN {bKey} IS NULL THEN 'Removed' ELSE 'Modified' END AS kind," +
                $"{key} AS row_key, {aKey} IS NOT NULL AS has_left, {bKey} IS NOT NULL AS has_right," + string.Join(",", values) +
                $" FROM {a} a FULL OUTER JOIN {b} b ON {aKey}={bKey}" +
                $" WHERE {aKey} IS NULL OR {bKey} IS NULL OR ({changed}); COMMIT;", token);
            Execute(db, "DETACH source_a;" + (bCatalog == "source_b" ? " DETACH source_b;" : ""), token);
            using var command = db.CreateCommand();
            command.CommandText = "SELECT count(*) FILTER(WHERE kind='Added'),count(*) FILTER(WHERE kind='Removed'),count(*) FILTER(WHERE kind='Modified') FROM diff_rows";
            using var cancel = token.Register(command.Cancel);
            using var reader = command.ExecuteReader(); reader.Read();
            var session = new RowDiffSession(work, left, right, mapping, quality, new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2)));
            token.ThrowIfCancellationRequested();
            progress?.Report(DiffStage.Ready);
            return session;
        }
        catch (Exception ex)
        {
            work.Dispose();
            if (token.IsCancellationRequested) throw new OperationCanceledException("Comparación cancelada; espacio de trabajo eliminado.", ex, token);
            throw;
        }
    }, token);

    public async Task<DiffPage> ReadPageAsync(DiffCursor? cursor = null, int size = 50, CancellationToken token = default)
        => await ReadFilteredPageAsync(new(), cursor, size, token).ConfigureAwait(false);

    public async Task<DiffPage> ReadFilteredPageAsync(DiffFilter filter, DiffCursor? cursor = null, int size = 50, CancellationToken token = default)
        => await ReadDirectionalAsync(filter,cursor,size,false,token).ConfigureAwait(false);

    public async Task<DiffPage> ReadPreviousFilteredPageAsync(DiffFilter filter, DiffCursor before, int size = 50, CancellationToken token = default)
        => await ReadDirectionalAsync(filter,before,size,true,token).ConfigureAwait(false);

    private async Task<DiffPage> ReadDirectionalAsync(DiffFilter filter, DiffCursor? cursor, int size, bool previous, CancellationToken token)
    {
        ValidateFilter(filter);
        if (size is < 1 or > MaxPageSize) throw new ArgumentOutOfRangeException(nameof(size));
        if (cursor != null && (cursor.SessionId != Id || cursor.After < 0 || cursor.After > Summary.Total || (cursor.Filter ?? new DiffFilter()) != filter))
            throw new ArgumentException("El cursor no pertenece a esta sesión/filtro o está fuera de rango.", nameof(cursor));
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return await Task.Run(() => ReadPage(cursor?.After ?? 0, size, filter, previous, token), token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    public async Task<DiffSummary> SummarizeAsync(DiffFilter filter, CancellationToken token = default)
    {
        ValidateFilter(filter);
        await gate.WaitAsync(token).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            return await Task.Run(() =>
            {
                using var command = workspace.Connection.CreateCommand();
                command.CommandText = "SELECT count(*) FILTER(WHERE kind='Added'),count(*) FILTER(WHERE kind='Removed'),count(*) FILTER(WHERE kind='Modified') FROM diff_rows WHERE " + Predicate(filter,command);
                using var cancel = token.Register(command.Cancel);
                try { using var reader = command.ExecuteReader(); reader.Read(); token.ThrowIfCancellationRequested(); return new DiffSummary(reader.GetInt64(0),reader.GetInt64(1),reader.GetInt64(2)); }
                catch(Exception ex) when(token.IsCancellationRequested) { throw new OperationCanceledException("Resumen cancelado.",ex,token); }
            },token).ConfigureAwait(false);
        }
        finally { gate.Release(); }
    }

    private void ValidateFilter(DiffFilter filter)
    {
        ArgumentNullException.ThrowIfNull(filter);
        if(filter.Kind is {} kind && !Enum.IsDefined(kind)) throw new ArgumentException("Categoría de filtro desconocida.");
        if(filter.ChangedColumn is {} changed && !leftColumns.Any(c=>c.Name==changed && c.Name!=LeftEvidence.Key))
            throw new ArgumentException("La columna de cambios debe ser una columna no clave del resultado.");
        if(filter.Text==null || filter.Text.Length>256) throw new ArgumentException("La búsqueda literal admite hasta 256 caracteres; no se trunca.");
        if(filter.TextColumn is {} text && !leftColumns.Any(c=>c.Name==text && c.Type=="VARCHAR"))
            throw new ArgumentException("La búsqueda solo admite una columna VARCHAR explícita.");
        if(filter.Text.Length>0 && filter.TextColumn==null) throw new ArgumentException("Selecciona una columna de texto para buscar.");
    }

    private string Predicate(DiffFilter filter, DuckDBCommand command)
    {
        var terms=new List<string>{"true"};
        if(filter.Kind is {} kind) { terms.Add("kind=$kind"); command.Parameters.Add(new DuckDBParameter("kind",kind.ToString())); }
        (string Left,string Right) Cells(string name)
        {
            var a=leftColumns.Select((c,i)=>(c,i)).Single(x=>x.c.Name==name);
            var rightName=name==LeftEvidence.Key ? RightEvidence.Key : name;
            var b=rightColumns.Select((c,i)=>(c,i)).Single(x=>x.c.Name==rightName);
            return ("l"+a.i,"r"+b.i);
        }
        if(filter.ChangedColumn is {} changed)
        {
            var (a,b)=Cells(changed); var binary=leftColumns.Single(c=>c.Name==changed).Type=="VARCHAR";
            terms.Add($"kind='Modified' AND ({a}{(binary ? " COLLATE C" : "")}) IS DISTINCT FROM ({b}{(binary ? " COLLATE C" : "")})");
        }
        if(filter.Text.Length>0)
        {
            var (a,b)=Cells(filter.TextColumn!);
            terms.Add($"(coalesce(contains({a} COLLATE C,$text),false) OR coalesce(contains({b} COLLATE C,$text),false))");
            command.Parameters.Add(new DuckDBParameter("text",filter.Text));
        }
        return string.Join(" AND ",terms);
    }

    private DiffPage ReadPage(long after, int size, DiffFilter filter, bool previous, CancellationToken token)
    {
        using var command = workspace.Connection.CreateCommand();
        command.CommandText = $"SELECT * FROM diff_rows WHERE position{(previous ? "<" : ">")}$after AND " + Predicate(filter,command) + $" ORDER BY position{(previous ? " DESC" : "")} LIMIT $size";
        command.Parameters.Add(new DuckDBParameter("after", after)); command.Parameters.Add(new DuckDBParameter("size", size+1));
        command.UseStreamingMode = true;
        using var cancel = token.Register(command.Cancel);
        try
        {
            using var reader = command.ExecuteReader();
            var rows = new List<RowDifference>(size);
            while (reader.Read())
            {
                token.ThrowIfCancellationRequested();
                IReadOnlyDictionary<string, object?> Snapshot(IReadOnlyList<ColumnSchema> columns, int offset) =>
                    new ReadOnlyDictionary<string, object?>(columns.Select((c, i) => (c.Name, Value: FlatCell.Read(reader, offset + i, c)))
                        .ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal));
                rows.Add(new(reader.GetInt64(0), Enum.Parse<RowChangeKind>(reader.GetString(1)), FlatCell.Read(reader, 2, LeftEvidence.Columns.Single(c => c.Name == LeftEvidence.Key))!,
                    reader.GetBoolean(3) ? Snapshot(leftColumns, 5) : null,
                    reader.GetBoolean(4) ? Snapshot(rightColumns, 5 + leftColumns.Count) : null));
            }
            var more=rows.Count>size;
            if(more)rows.RemoveAt(rows.Count-1);
            if(previous)rows.Reverse();
            return new(rows.AsReadOnly(), rows.Count>0 && (previous || more) ? new(Id, rows[^1].Position,filter) : null);
        }
        catch (Exception ex) when (token.IsCancellationRequested) { throw new OperationCanceledException("Página cancelada; se puede reintentar el mismo cursor.", ex, token); }
    }

    public async ValueTask DisposeAsync()
    {
        await gate.WaitAsync().ConfigureAwait(false);
        try { if (!disposed) { disposed = true; workspace.Dispose(); } }
        finally { gate.Release(); }
    }

    internal static void ValidateContract(DatasetSchema left, DatasetSchema right, KeyMapping mapping)
    {
        if (left.Source.Format != DatasetFormat.DuckDb || right.Source.Format != DatasetFormat.DuckDb)
            throw new NotSupportedException("Este núcleo todavía requiere tablas DuckDB. Los lectores de otros formatos tienen un contrato independiente hasta integrar la revisión de diferencias.");
        var a = Key(left, mapping.LeftColumn); var b = Key(right, mapping.RightColumn);
        if (a.Type != b.Type || !SchemaComparisonService.IsSupportedKeyType(a.Type))
            throw new ArgumentException("Mapping de clave incompatible: mismo tipo exacto admitido, DECIMAL hasta 28 dígitos; sin claves flotantes/BLOB/anidadas.");
        foreach (var schema in new[] { left, right })
            if (schema.Columns.Count is < 1 or > MaxColumns || schema.Columns.Any(c => !IsValueType(c.Type)))
                throw new ArgumentException("Diff inicial: 1..32 columnas planas: numéricos (DECIMAL hasta 28 dígitos), texto, booleano, fecha/timestamp o BLOB acotado; otros tipos requieren una política explícita.");
        var aValues = left.Columns.Where(c => c.Name != a.Name).ToDictionary(c => c.Name, c => c.Type, StringComparer.Ordinal);
        var bValues = right.Columns.Where(c => c.Name != b.Name).ToDictionary(c => c.Name, c => c.Type, StringComparer.Ordinal);
        if (aValues.Count != bValues.Count || aValues.Any(c => !bValues.TryGetValue(c.Key, out var type) || type != c.Value))
            throw new ArgumentException("Los nombres y tipos de columnas no clave deben coincidir exactamente.");
    }

    private static bool IsValueType(string type) => FlatCell.IsSupported(type);
    private static ColumnSchema Key(DatasetSchema schema, string name) => schema.Columns.SingleOrDefault(c => c.Name == name)
        ?? throw new ArgumentException("La clave seleccionada no existe.");
    private static string Q(string value) => SchemaComparisonService.Quote(value);
    private static string Relation(string catalog, TableReference table) => Q(catalog) + "." + SchemaComparisonService.SqlTable(table);
    private static string Expression(string alias, ColumnSchema column) => $"({alias}.{Q(column.Name)}" + (column.Type == "VARCHAR" ? " COLLATE C)" : ")");

    private static void ValidateValues(DuckDBConnection db, string relation, IReadOnlyList<ColumnSchema> columns, CancellationToken token)
    {
        var predicates = columns.Select(FlatCell.InvalidPredicate).Where(p => p != null).ToArray();
        if (predicates.Length == 0) return;
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT count(*) FROM {relation} WHERE " + string.Join(" OR ", predicates);
        using var cancel = token.Register(command.Cancel);
        if (Convert.ToInt64(command.ExecuteScalar()) != 0)
            throw new ArgumentException("Hay texto de más de 4096 caracteres, BLOB de más de 4096 bytes o fechas/timestamps fuera de 0001–9999 (incluidos infinitos); no se truncan ni convierten.");
    }

    private static KeyQuality CheckKey(DuckDBConnection db, string relation, ColumnSchema key, CancellationToken token)
    {
        var column = key.Type == "VARCHAR" ? $"({Q(key.Name)} COLLATE C)" : Q(key.Name);
        using var command = db.CreateCommand();
        command.CommandText = $"SELECT count(*),count(*) FILTER(WHERE {column} IS NULL" +
            (key.Type == "VARCHAR" ? $" OR {column}=''" : "") +
            $"),(SELECT count(*) FROM (SELECT {column} FROM {relation} GROUP BY {column} HAVING count(*)>1)) FROM {relation}";
        using var cancel = token.Register(command.Cancel);
        using var reader = command.ExecuteReader(); reader.Read(); token.ThrowIfCancellationRequested();
        return new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    private static void Attach(DuckDBConnection db, string path, string alias, CancellationToken token)
    {
        using var command = db.CreateCommand();
        // DuckDB 1.5.6 does not accept a prepared parameter in ATTACH's path position.
        // The already validated local path is escaped as a SQL string literal; alias is internal and quoted.
        command.CommandText = $"ATTACH '{path.Replace("'", "''", StringComparison.Ordinal)}' AS {Q(alias)} (READ_ONLY)";
        using var cancel = token.Register(command.Cancel); token.ThrowIfCancellationRequested(); command.ExecuteNonQuery();
        using var verify = db.CreateCommand();
        verify.CommandText = "SELECT readonly FROM duckdb_databases() WHERE database_name=$name";
        verify.Parameters.Add(new DuckDBParameter("name", alias));
        if (!Convert.ToBoolean(verify.ExecuteScalar())) throw new InvalidOperationException("La fuente no confirmó el modo solo lectura.");
    }
    private static void Execute(DuckDBConnection db, string sql, CancellationToken token)
    {
        using var command = db.CreateCommand(); command.CommandText = sql;
        using var cancel = token.Register(command.Cancel); token.ThrowIfCancellationRequested(); command.ExecuteNonQuery();
    }
}

internal sealed class DiffWorkspace : IDisposable
{
    private readonly string parent = Path.GetFullPath(Path.GetTempPath()).TrimEnd(Path.DirectorySeparatorChar);
    public string DirectoryPath { get; }
    public DuckDBConnection Connection { get; }
    public DiffWorkspace()
    {
        DirectoryPath = Directory.CreateTempSubdirectory("data-diff-session-").FullName;
        var builder = new DuckDBConnectionStringBuilder { DataSource = Path.Combine(DirectoryPath, "work.duckdb") };
        builder["temp_directory"] = Path.Combine(DirectoryPath, "spill");
        builder["memory_limit"] = "256MB"; builder["threads"] = "2"; builder["max_temp_directory_size"] = "1GB";
        builder["autoinstall_known_extensions"] = "false"; builder["autoload_known_extensions"] = "false";
        builder["allow_persistent_secrets"] = "false"; builder["allow_unsigned_extensions"] = "false"; builder["allow_community_extensions"] = "false";
        Connection = new DuckDBConnection(builder.ConnectionString);
        try
        {
            Connection.Open();
            using var command = Connection.CreateCommand(); command.CommandText = "SET TimeZone='UTC'"; command.ExecuteNonQuery();
        }
        catch { Connection.Dispose(); Cleanup(); throw; }
    }
    public void Dispose() { Connection.Dispose(); Cleanup(); }
    private void Cleanup()
    {
        var full = Path.GetFullPath(DirectoryPath);
        if (Path.GetDirectoryName(full) != parent || !Path.GetFileName(full).StartsWith("data-diff-session-", StringComparison.Ordinal) ||
            new DirectoryInfo(full).LinkTarget != null) throw new IOException("No se puede verificar el directorio de trabajo para limpiarlo.");
        // Absolute target and parent checked; recursive deletion is confined to this newly created workspace.
        if (Directory.Exists(full)) Directory.Delete(full, recursive: true);
    }
}
