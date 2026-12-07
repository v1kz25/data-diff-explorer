using System.Collections.ObjectModel;
using DuckDB.NET.Data;

namespace DataDiffExplorer.Core;

/// <summary>Local format adapters. No SQL or remote paths supplied by callers; no auto-downloads.</summary>
public sealed class LocalSourceReader(string? sqliteExtensionPath = null)
{
    public Task<SourceCatalog> CatalogAsync(DatasetReference source, CancellationToken token = default) => Run(source, token, session =>
    {
        if (source.Format is DatasetFormat.Csv or DatasetFormat.Parquet)
        {
            Describe(session, source); // Bind the real file before claiming that a table is available.
            return new SourceCatalog([new("file", "data")], session.Warnings);
        }
        using var cmd = session.Connection.CreateCommand();
        cmd.CommandText = "SELECT table_schema,table_name FROM information_schema.tables WHERE table_catalog='input' AND table_type='BASE TABLE' ORDER BY table_schema,table_name LIMIT 100";
        using var rows = cmd.ExecuteReader(); var tables = new List<TableReference>();
        while (rows.Read()) tables.Add(new(rows.GetString(0), rows.GetString(1)));
        return new SourceCatalog(tables.AsReadOnly(), session.Warnings);
    });

    public Task<SourceSchema> DescribeAsync(DatasetReference source, CancellationToken token = default) => Run(source, token, session => Describe(session, source));

    public Task<IReadOnlyList<IReadOnlyDictionary<string, object?>>> SampleAsync(DatasetReference source, int limit = 10, CancellationToken token = default)
    {
        if (limit is < 1 or > 25) throw new ArgumentOutOfRangeException(nameof(limit));
        return Run<IReadOnlyList<IReadOnlyDictionary<string, object?>>>(source, token, session =>
        {
            var schema = Describe(session, source).Schema;
            if (schema.Columns.Count > 32 || schema.Columns.Any(c => !FlatCell.IsSupported(c.Type)))
                throw new NotSupportedException("La muestra requiere hasta 32 columnas planas admitidas (DECIMAL hasta 28 dígitos, BLOB hasta 4096 bytes); anidados y otros tipos solo se describen.");
            using var cmd = session.Connection.CreateCommand(); cmd.UseStreamingMode = true;
            var columns = schema.Columns.Select(c => FlatCell.InvalidPredicate(c) is { } invalid
                ? $"CASE WHEN {invalid} THEN error('Celda fuera del contrato de muestra; no se trunca') ELSE {Q(c.Name)} END AS {Q(c.Name)}" : Q(c.Name));
            cmd.CommandText = "SELECT " + string.Join(",", columns) + " FROM " + session.Relation(source.Table) + " LIMIT $limit";
            cmd.Parameters.Add(new DuckDBParameter("limit", limit)); using var cancel = token.Register(cmd.Cancel);
            using var rows = cmd.ExecuteReader(); var result = new List<IReadOnlyDictionary<string, object?>>();
            while (rows.Read())
            {
                token.ThrowIfCancellationRequested();
                var values = schema.Columns.Select((c, i) => (c.Name, Value: FlatCell.Read(rows, i, c))).ToDictionary(c => c.Name, c => c.Value, StringComparer.Ordinal);
                result.Add(new ReadOnlyDictionary<string, object?>(values));
            }
            return result.AsReadOnly();
        });
    }

    public Task<KeyQuality> CheckKeyAsync(SourceSchema schema, string keyName, CancellationToken token = default)
    {
        if (schema.Confidence == SchemaConfidence.UnconfirmedCsvText) throw new ArgumentException("Confirma un esquema CSV explícito antes de validar identidad; el texto sin tipos no es una clave fiable.");
        var key = schema.Schema.Columns.SingleOrDefault(c => c.Name == keyName) ?? throw new ArgumentException("Columna clave ausente.");
        if (!SchemaComparisonService.IsSupportedKeyType(key.Type)) throw new ArgumentException("Tipo de clave no admitido: DECIMAL se limita a 28 dígitos; flotantes, BLOB y anidados no son claves.");
        return Run(schema.Schema.Source, token, session =>
        {
            if (!Describe(session, schema.Schema.Source).Schema.Columns.SequenceEqual(schema.Schema.Columns)) throw new ArgumentException("El esquema cambió; recarga la fuente.");
            var column = key.Type == "VARCHAR" ? $"({Q(key.Name)} COLLATE C)" : Q(key.Name); var relation = session.Relation(schema.Schema.Source.Table);
            using var cmd = session.Connection.CreateCommand();
            cmd.CommandText = $"SELECT count(*),count(*) FILTER(WHERE {column} IS NULL" + (key.Type == "VARCHAR" ? $" OR {column}=''" : "") +
                $"),(SELECT count(*) FROM (SELECT {column} FROM {relation} GROUP BY {column} HAVING count(*)>1)) FROM {relation}";
            using var cancel = token.Register(cmd.Cancel); using var rows = cmd.ExecuteReader(); rows.Read();
            return new KeyQuality(rows.GetInt64(0), rows.GetInt64(1), rows.GetInt64(2));
        });
    }

    private static SourceSchema Describe(SourceReadSession session, DatasetReference source)
    {
        using var cmd = session.Connection.CreateCommand(); cmd.CommandText = "DESCRIBE SELECT * FROM " + session.Relation(source.Table);
        using var rows = cmd.ExecuteReader(); var columns = new List<ColumnSchema>();
        while (rows.Read()) columns.Add(new(rows.GetString(0), rows.GetString(1), rows.GetString(2) == "YES"));
        return new(new(source, columns.AsReadOnly()), session.Confidence, session.Warnings);
    }
    private Task<T> Run<T>(DatasetReference source, CancellationToken token, Func<SourceReadSession, T> action) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        try { using var session = new SourceReadSession(source, sqliteExtensionPath); var result = action(session); token.ThrowIfCancellationRequested(); return result; }
        catch (Exception ex) when (token.IsCancellationRequested) { throw new OperationCanceledException("Lectura cancelada.", ex, token); }
    }, token);
    internal static string Q(string value) => SchemaComparisonService.Quote(value);
    internal static string Lit(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
}

internal sealed class SourceReadSession : IDisposable
{
    private readonly DiffWorkspace work;
    private readonly FileStream input;
    private string? fileRelation;
    public DuckDBConnection Connection => work.Connection;
    public SchemaConfidence Confidence { get; }
    public IReadOnlyList<string> Warnings { get; }
    public SourceReadSession(DatasetReference source, string? sqlitePath)
    {
        if (!Enum.IsDefined(source.Format)) throw new ArgumentException("Formato no admitido.");
        var path = LocalDuckDbReader.ValidatePath(source.Path);
        var auxiliary = source.Format switch { DatasetFormat.Sqlite => new[] { path + "-wal", path + "-shm", path + "-journal" }, DatasetFormat.DuckDb => [path + ".wal"], _ => Array.Empty<string>() };
        if (auxiliary.Any(File.Exists)) throw new IOException("La base tiene archivos de journal/WAL; se necesita una copia estática coherente. No se modifican ni eliminan auxiliares.");
        input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        try { work = new DiffWorkspace(); } catch { input.Dispose(); throw; }
        try
        {
            using var cmd = Connection.CreateCommand();
            if (source.Format == DatasetFormat.Sqlite) { var extension = SqliteExtension.Validate(sqlitePath); cmd.CommandText = "LOAD " + LocalSourceReader.Lit(extension); cmd.ExecuteNonQuery(); }
            Confidence = source.Format switch { DatasetFormat.Csv => source.Csv?.Columns == null ? SchemaConfidence.UnconfirmedCsvText : SchemaConfidence.ExplicitCsv, DatasetFormat.Sqlite => SchemaConfidence.SqliteAffinity, _ => SchemaConfidence.Native };
            Warnings = source.Format switch
            {
                DatasetFormat.Csv when Confidence == SchemaConfidence.UnconfirmedCsvText => ["CSV leído como texto: tipos sin confirmar; hace falta esquema explícito antes de validar claves."],
                DatasetFormat.Sqlite => ["Tipos SQLite por afinidad: NUMERIC/DECIMAL pueden mapear a DOUBLE y perder exactitud. Valores incompatibles fallan al leerse; no se garantiza una conversión sin pérdida."],
                DatasetFormat.Parquet => ["Tipos interpretados por DuckDB: timestamps Parquet UTC de nanosegundos pueden perder precisión al leerse como TIMESTAMPTZ. No se afirma equivalencia ni diff de filas de Parquet."],
                DatasetFormat.Csv => ["Tipos CSV explícitos: TIMESTAMP no conserva zona/offset; elige TIMESTAMPTZ para instantes con offset. No se infieren tipos ni zonas."],
                _ => Array.Empty<string>()
            };
            if (source.Format is DatasetFormat.Sqlite or DatasetFormat.DuckDb)
            {
                cmd.CommandText = "ATTACH " + LocalSourceReader.Lit(path) + " AS input (" + (source.Format == DatasetFormat.Sqlite ? "TYPE SQLITE, " : "") + "READ_ONLY)"; cmd.ExecuteNonQuery();
                cmd.CommandText = "SELECT readonly FROM duckdb_databases() WHERE database_name='input'";
                if (!Convert.ToBoolean(cmd.ExecuteScalar())) throw new InvalidOperationException("La fuente no confirmó modo read-only.");
            }
            else
            {
                if (source.Format == DatasetFormat.Parquet) fileRelation = "read_parquet(" + LocalSourceReader.Lit(path) + ",hive_partitioning=false)";
                else
                {
                    var csv = source.Csv ?? new CsvSettings(); var names = CsvHeader.Read(path, csv);
                    var types = csv.Columns ?? names.Select(n => new CsvColumn(n, "VARCHAR")).ToArray();
                    fileRelation = "read_csv(" + LocalSourceReader.Lit(path) + ",header=true,auto_detect=false,delim=" + LocalSourceReader.Lit(csv.Delimiter.ToString()) +
                        ",nullstr=" + LocalSourceReader.Lit(csv.NullMarker) + ",allow_quoted_nulls=false,strict_mode=true,ignore_errors=false,null_padding=false,columns={" +
                        string.Join(",", types.Select(c => LocalSourceReader.Lit(c.Name) + ":" + LocalSourceReader.Lit(c.Type))) + "})";
                }
            }
            // Only the selected file is exempted; all unrelated filesystem/network access stays disabled.
            cmd.CommandText = "SET allowed_paths=[" + LocalSourceReader.Lit(path) + "]; SET enable_external_access=false; SET lock_configuration=true;"; cmd.ExecuteNonQuery();
        }
        catch { try { work.Dispose(); } finally { input.Dispose(); } throw; }
    }
    public string Relation(TableReference table)
    {
        if (fileRelation != null)
        {
            if (table != new TableReference("file", "data")) throw new ArgumentException("CSV/Parquet exponen solo la tabla file.data.");
            return fileRelation;
        }
        SchemaComparisonService.EnsurePhysicalTable(Connection, table, "input");
        return "input." + SchemaComparisonService.SqlTable(table);
    }
    public void Dispose() { try { work.Dispose(); } finally { input.Dispose(); } }
}
