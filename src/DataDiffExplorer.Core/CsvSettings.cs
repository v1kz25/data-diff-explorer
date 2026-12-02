using System.Text;
using System.Text.RegularExpressions;

namespace DataDiffExplorer.Core;

public enum DatasetFormat { DuckDb, Sqlite, Csv, Parquet }
public enum SchemaConfidence { Native, ExplicitCsv, UnconfirmedCsvText, SqliteAffinity }
public sealed record CsvColumn(string Name, string Type);
public sealed record CsvSettings(char Delimiter = ',', string NullMarker = "\\N", IReadOnlyList<CsvColumn>? Columns = null);
public sealed record SourceCatalog(IReadOnlyList<TableReference> Tables, IReadOnlyList<string> Warnings);
public sealed record SourceSchema(DatasetSchema Schema, SchemaConfidence Confidence, IReadOnlyList<string> Warnings);

internal static class CsvHeader
{
    // Only the header is parsed in C#: data remains in DuckDB. Strict UTF-8/header/delimiter contract.
    public static IReadOnlyList<string> Read(string path, CsvSettings options)
    {
        if (options.Delimiter is not (',' or ';' or '\t' or '|') || options.NullMarker.Length is < 1 or > 32 || options.NullMarker.Any(char.IsControl) ||
            options.NullMarker.Contains(options.Delimiter) || options.NullMarker.Contains('"'))
            throw new ArgumentException("Elige delimitador coma, punto y coma, tabulador o barra, y marcador NULL explícito de 1–32 caracteres.");
        using var stream = File.OpenRead(path);
        using var reader = new StreamReader(stream, new UTF8Encoding(false, true), detectEncodingFromByteOrderMarks: false);
        var names = new List<string>(); var field = new StringBuilder(); bool quoted = false, closed = false, atStart = true;
        int seen = 0;
        if (reader.Peek() == '\uFEFF') reader.Read();
        void Add()
        {
            var value = field.ToString();
            if (value.Length == 0 || value.Any(c => c == '\0') || names.Contains(value, StringComparer.OrdinalIgnoreCase))
                throw new ArgumentException("El header CSV contiene nombres vacíos o duplicados; corrígelo o usa una copia sintética inequívoca.");
            names.Add(value); if (names.Count > 128) throw new ArgumentException("El lector inicial admite hasta 128 columnas CSV.");
            field.Clear(); closed = false; atStart = true;
        }
        while (true)
        {
            if (++seen > 65536) throw new ArgumentException("El header CSV supera 64 Ki caracteres.");
            var next = reader.Read();
            if (next < 0) { if (quoted) throw new ArgumentException("Header CSV con comillas sin cerrar."); Add(); break; }
            var c = (char)next;
            if (quoted)
            {
                if (c == '"') { if (reader.Peek() == '"') { reader.Read(); field.Append('"'); } else { quoted = false; closed = true; } }
                else field.Append(c);
            }
            else if (c == options.Delimiter) Add();
            else if (c is '\r' or '\n') { if (c == '\r' && reader.Peek() == '\n') reader.Read(); Add(); break; }
            else if (c == '"' && atStart) { quoted = true; atStart = false; }
            else { if (closed || c == '"') throw new ArgumentException("Header CSV no válido: comillas o caracteres tras el cierre."); field.Append(c); atStart = false; }
        }
        if (options.Columns != null)
        {
            if (!names.SequenceEqual(options.Columns.Select(c => c.Name), StringComparer.Ordinal))
                throw new ArgumentException("Los nombres y orden del esquema CSV explícito deben coincidir con el header.");
            if (options.Columns.Any(c => !ValidType(c.Type))) throw new ArgumentException("Tipo CSV no admitido; usa tipos primitivos explícitos sin expresiones SQL.");
        }
        return names.AsReadOnly();
    }
    private static bool ValidType(string type)
    {
        if (type is "BIGINT" or "INTEGER" or "SMALLINT" or "TINYINT" or "UBIGINT" or "UINTEGER" or "USMALLINT" or "UTINYINT" or
            "DOUBLE" or "FLOAT" or "BOOLEAN" or "VARCHAR" or "DATE" or "TIMESTAMP" or "TIMESTAMPTZ") return true;
        var match = Regex.Match(type, @"^DECIMAL\((\d{1,2}),(\d{1,2})\)$", RegexOptions.CultureInvariant);
        return match.Success && int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture) is >= 1 and <= 38 &&
            int.Parse(match.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) <= int.Parse(match.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
    }
}
