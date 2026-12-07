using DuckDB.NET.Data;

namespace DataDiffExplorer.Core;

public sealed record DatasetReference(string Path, TableReference Table)
{
    public DatasetFormat Format { get; init; } = DatasetFormat.DuckDb;
    public CsvSettings? Csv { get; init; }
}
public sealed record ColumnSchema(string Name, string Type, bool IsNullable)
{
    public override string ToString() => Name + " · " + Type + (IsNullable ? " · NULL" : " · NOT NULL");
}
public sealed record DatasetSchema(DatasetReference Source, IReadOnlyList<ColumnSchema> Columns);
public enum SchemaChangeKind { Added, Removed, TypeChanged, NullabilityChanged }
public sealed record SchemaChange(string Column, SchemaChangeKind Kind, string? Before, string? After);
public sealed record SchemaReport(IReadOnlyList<SchemaChange> Changes, bool OrderChanged);
public sealed record KeyMapping(string LeftColumn, string RightColumn);
public sealed record KeyQuality(long Rows, long MissingRows, long DuplicateGroups)
{
    public bool IsValid => MissingRows == 0 && DuplicateGroups == 0;
}
public sealed record KeyValidation(KeyQuality Left, KeyQuality Right)
{
    public bool IsValid => Left.IsValid && Right.IsValid;
}

public sealed class SchemaComparisonService
{
    public Task<DatasetSchema> ReadSchemaAsync(DatasetReference source, CancellationToken token = default) => Task.Run(() =>
    {
        token.ThrowIfCancellationRequested();
        using var session = LocalDuckDbReader.OpenReadOnly(source.Path);
        var db = session.Connection;
        EnsurePhysicalTable(db, source.Table);
        return new DatasetSchema(source, ReadColumns(db, source.Table));
    }, token);

    public static SchemaReport Compare(DatasetSchema left, DatasetSchema right)
    {
        var a = left.Columns.ToDictionary(c => c.Name, StringComparer.Ordinal);
        var b = right.Columns.ToDictionary(c => c.Name, StringComparer.Ordinal);
        var changes = new List<SchemaChange>();
        foreach (var c in left.Columns)
        {
            if (!b.TryGetValue(c.Name, out var other)) changes.Add(new(c.Name, SchemaChangeKind.Removed, c.Type, null));
            else
            {
                if (c.Type != other.Type) changes.Add(new(c.Name, SchemaChangeKind.TypeChanged, c.Type, other.Type));
                if (c.IsNullable != other.IsNullable) changes.Add(new(c.Name, SchemaChangeKind.NullabilityChanged,
                    c.IsNullable ? "NULL" : "NOT NULL", other.IsNullable ? "NULL" : "NOT NULL"));
            }
        }
        foreach (var c in right.Columns.Where(c => !a.ContainsKey(c.Name))) changes.Add(new(c.Name, SchemaChangeKind.Added, null, c.Type));
        return new(changes.AsReadOnly(), a.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(b.Keys) &&
            !left.Columns.Select(c => c.Name).SequenceEqual(right.Columns.Select(c => c.Name), StringComparer.Ordinal));
    }

    public Task<KeyValidation> ValidateKeysAsync(DatasetSchema left, DatasetSchema right, KeyMapping mapping, CancellationToken token = default)
    {
        var a = FindKey(left, mapping.LeftColumn);
        var b = FindKey(right, mapping.RightColumn);
        if (a.Type != b.Type) throw new ArgumentException("Las claves tienen tipos distintos. Elige un mapping compatible sin conversiones implícitas.");
        if (!IsSupportedKeyType(a.Type)) throw new ArgumentException("La clave debe ser entera, DECIMAL de hasta 28 dígitos, texto o fecha/timestamp; flotantes, BLOB y anidados no están admitidos.");
        return Task.Run(() => new KeyValidation(ValidateOne(left, a, token), ValidateOne(right, b, token)), token);
    }

    private static ColumnSchema FindKey(DatasetSchema schema, string name) => schema.Columns.SingleOrDefault(c => c.Name == name)
        ?? throw new ArgumentException("La clave seleccionada no existe en el esquema actual.");

    internal static bool IsSupportedKeyType(string type) => type is "TINYINT" or "SMALLINT" or "INTEGER" or "BIGINT" or "HUGEINT" or
        "UTINYINT" or "USMALLINT" or "UINTEGER" or "UBIGINT" or "UHUGEINT" or "VARCHAR" or "DATE" or "TIMESTAMP" or "TIMESTAMP WITH TIME ZONE"
        || IsLosslessDecimal(type);

    // GetValue uses System.Decimal; the pinned provider can truncate scales above 28.
    // Restrict the declared width, rather than accepting a subset of values accidentally.
    private static bool IsLosslessDecimal(string type)
    {
        var match = System.Text.RegularExpressions.Regex.Match(type, @"^DECIMAL\(([0-9]{1,2}),\s*([0-9]{1,2})\)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant);
        return match.Success && int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) is >= 1 and <= 28 &&
            int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) <= int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }
    private static KeyQuality ValidateOne(DatasetSchema schema, ColumnSchema key, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var session = LocalDuckDbReader.OpenReadOnly(schema.Source.Path);
        var db = session.Connection;
        using var transaction = db.BeginTransaction();
        EnsurePhysicalTable(db, schema.Source.Table);
        // Re-check schema: callers cannot manufacture a trusted stale descriptor to bypass validation.
        if (!ReadColumns(db, schema.Source.Table).SequenceEqual(schema.Columns))
            throw new ArgumentException("El esquema ha cambiado. Vuelve a seleccionar la tabla antes de validar.");
        using var cmd = db.CreateCommand();
        var table = SqlTable(schema.Source.Table);
        var column = key.Type == "VARCHAR" ? $"({Quote(key.Name)} COLLATE C)" : Quote(key.Name);
        cmd.CommandText = $"SELECT count(*),count(*) FILTER(WHERE {column} IS NULL" +
            (key.Type == "VARCHAR" ? $" OR {column}=''" : "") +
            $"),(SELECT count(*) FROM (SELECT {column} FROM {table} GROUP BY {column} HAVING count(*)>1)) FROM {table}";
        using var cancellation = token.Register(cmd.Cancel);
        using var reader = cmd.ExecuteReader();
        reader.Read(); token.ThrowIfCancellationRequested();
        return new(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
    }

    internal static string Quote(string value) => "\"" + value.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
    internal static IReadOnlyList<ColumnSchema> ReadColumns(DuckDBConnection db, TableReference table, string? catalog = null)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DESCRIBE SELECT * FROM " + (catalog == null ? "" : Quote(catalog) + ".") + SqlTable(table);
        cmd.UseStreamingMode = true;
        using var reader = cmd.ExecuteReader();
        var columns = new List<ColumnSchema>();
        while (reader.Read()) columns.Add(new(reader.GetString(0), reader.GetString(1), reader.GetString(2) == "YES"));
        return columns.AsReadOnly();
    }
    internal static string SqlTable(TableReference table) => Quote(table.Schema) + "." + Quote(table.Name);
    internal static void EnsurePhysicalTable(DuckDBConnection db, TableReference table, string? catalog = null)
    {
        using var cmd = db.CreateCommand();
        cmd.CommandText = "SELECT count(*) FROM information_schema.tables WHERE table_schema=$schema AND table_name=$table AND table_type='BASE TABLE'";
        cmd.Parameters.Add(new DuckDBParameter("schema", table.Schema));
        cmd.Parameters.Add(new DuckDBParameter("table", table.Name));
        if (catalog != null)
        {
            cmd.CommandText += " AND table_catalog=$catalog";
            cmd.Parameters.Add(new DuckDBParameter("catalog", catalog));
        }
        if (Convert.ToInt64(cmd.ExecuteScalar()) != 1) throw new ArgumentException("Selecciona una tabla física existente. Las vistas no están admitidas para validar claves.");
    }
}
