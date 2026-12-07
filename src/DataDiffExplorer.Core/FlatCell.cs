using DuckDB.NET.Data;

namespace DataDiffExplorer.Core;

/// <summary>Bounded, detached values; provider-owned BLOB streams never escape a live row.</summary>
internal static class FlatCell
{
    internal const int MaxBinaryLength = 4096;
    internal static bool IsSupported(string type) => SchemaComparisonService.IsSupportedKeyType(type) || type is "FLOAT" or "DOUBLE" or "BOOLEAN" or "BLOB";

    internal static object? Read(DuckDBDataReader reader, int index, ColumnSchema column)
    {
        if (reader.IsDBNull(index)) return null;
        if (column.Type == "BLOB")
        {
            using var stream = reader.GetStream(index);
            if (stream.Length > MaxBinaryLength) throw new NotSupportedException("BLOB supera 4096 bytes; no se trunca.");
            var bytes = new byte[checked((int)stream.Length)];
            stream.ReadExactly(bytes);
            return bytes;
        }
        var value = reader.GetValue(index);
        // DuckDB TIMESTAMPTZ stores an instant, not the original zone/offset. Sessions use UTC.
        return column.Type == "TIMESTAMP WITH TIME ZONE" && value is DateTime instant
            ? new DateTimeOffset(DateTime.SpecifyKind(instant, DateTimeKind.Utc)) : value;
    }

    internal static string? InvalidPredicate(ColumnSchema column)
    {
        var name = SchemaComparisonService.Quote(column.Name);
        return column.Type switch
        {
            "VARCHAR" => $"length({name})>{RowDiffSession.MaxTextLength}",
            "BLOB" => $"octet_length({name})>{MaxBinaryLength}",
            "DATE" => $"{name} NOT BETWEEN DATE '0001-01-01' AND DATE '9999-12-31'",
            "TIMESTAMP" => $"{name} NOT BETWEEN TIMESTAMP '0001-01-01 00:00:00' AND TIMESTAMP '9999-12-31 23:59:59.999999'",
            "TIMESTAMP WITH TIME ZONE" => $"{name} NOT BETWEEN TIMESTAMPTZ '0001-01-01 00:00:00+00' AND TIMESTAMPTZ '9999-12-31 23:59:59.999999+00'",
            _ => null
        };
    }
}
