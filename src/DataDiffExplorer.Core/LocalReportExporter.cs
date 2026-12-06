using System.Globalization;
using System.Text.Json;

namespace DataDiffExplorer.Core;

/// <summary>Versioned, deterministic JSON. No source paths, SQL, session IDs or wall-clock timestamps.</summary>
public static class LocalReportExporter
{
    public const long MaxRows = 100_000;
    public const long MaxBytes = 256L * 1024 * 1024;
    public static Task ExportAsync(RowDiffSession result, string destination, CancellationToken token = default,
        IProgress<long>? progress = null) => Task.Run(async () =>
    {
        token.ThrowIfCancellationRequested();
        if (result.Summary.Total > MaxRows) throw new NotSupportedException($"El informe inicial admite hasta {MaxRows} diferencias completas; no se trunca. Este resultado supera el límite.");
        var path = ValidateDestination(destination);
        if (result.IsProtectedReportPath(path)) throw new ArgumentException("El informe debe estar separado de las entradas y del espacio de trabajo.");
        if (File.Exists(path) || Directory.Exists(path)) throw new IOException("El destino ya existe. Elige un nombre nuevo; nunca se sobrescribe.");
        var temporary = Path.Combine(Path.GetDirectoryName(path)!, ".data-diff-report-" + Guid.NewGuid().ToString("N") + ".tmp");
        var created = false;
        try
        {
            await using (var file = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, FileOptions.Asynchronous))
            {
                created = true;
                using var bounded = new LimitedReportStream(file);
                await using var json = new Utf8JsonWriter(bounded, new() { Indented = true });
                json.WriteStartObject(); json.WriteString("reportFormat", "data-diff-explorer/1");
                json.WriteString("valueEncoding", "null or invariant string; BLOB uses base64; native type is declared in columns");
                json.WriteString("policy", "typed exact; text/BLOB binary; NULL differs from empty; NaN=NaN; signed zero equal; TIMESTAMPTZ by instant UTC");
                json.WriteStartObject("limits"); json.WriteNumber("maxRows", MaxRows); json.WriteNumber("maxBytes", MaxBytes);
                json.WriteNumber("maxColumnsPerSide", RowDiffSession.MaxColumns); json.WriteNumber("maxTextLength", RowDiffSession.MaxTextLength); json.WriteNumber("maxBinaryLength", RowDiffSession.MaxBinaryLength); json.WriteEndObject();
                WriteSource(json, "left", result.LeftEvidence); WriteSource(json, "right", result.RightEvidence);
                json.WriteBoolean("columnOrderChanged", result.SchemaChanges.OrderChanged);
                json.WriteStartArray("schemaChanges");
                foreach (var change in result.SchemaChanges.Changes)
                {
                    json.WriteStartObject(); json.WriteString("kind", change.Kind.ToString()); json.WriteString("column", change.Column);
                    json.WriteString("before", change.Before); json.WriteString("after", change.After); json.WriteEndObject();
                }
                json.WriteEndArray();
                json.WriteStartObject("summary"); json.WriteNumber("added", result.Summary.Added); json.WriteNumber("removed", result.Summary.Removed);
                json.WriteNumber("modified", result.Summary.Modified); json.WriteNumber("unknown", 0); json.WriteEndObject();
                json.WriteStartArray("rows");
                DiffCursor? cursor = null; long written = 0;
                do
                {
                    var page = await result.ReadPageAsync(cursor, 50, token).ConfigureAwait(false);
                    foreach (var row in page.Rows)
                    {
                        token.ThrowIfCancellationRequested();
                        json.WriteStartObject(); json.WriteNumber("position", row.Position); json.WriteString("kind", row.Kind.ToString());
                        json.WriteString("key", Value(row.Key, result.LeftEvidence.Columns.Single(c => c.Name == result.LeftEvidence.Key).Type));
                        WriteSnapshot(json, "before", row.Before, result.LeftEvidence.Columns); WriteSnapshot(json, "after", row.After, result.RightEvidence.Columns);
                        json.WriteEndObject(); written++;
                        // Flush each bounded row: Utf8JsonWriter must not accumulate the whole report in its buffer.
                        await json.FlushAsync(token).ConfigureAwait(false);
                    }
                    cursor = page.Next; progress?.Report(written);
                } while (cursor != null);
                if (written != result.Summary.Total) throw new IOException("El resultado no coincide con sus conteos. No se publica el informe.");
                json.WriteEndArray(); json.WriteEndObject(); await json.FlushAsync(token).ConfigureAwait(false);
            }
            token.ThrowIfCancellationRequested(); ValidateDestination(path);
            File.Move(temporary, path, overwrite: false); created = false;
        }
        finally { if (created) File.Delete(temporary); } // Only the exact random file created by this operation.
    }, token);

    private static void WriteSource(Utf8JsonWriter json, string side, DiffSourceEvidence evidence)
    {
        json.WriteStartObject(side); json.WriteString("tableSchema", evidence.Table.Schema); json.WriteString("tableName", evidence.Table.Name);
        json.WriteString("key", evidence.Key);
        json.WriteStartObject("keyEvidence"); json.WriteNumber("rows", evidence.Quality.Rows); json.WriteNumber("missingRows", evidence.Quality.MissingRows);
        json.WriteNumber("duplicateGroups", evidence.Quality.DuplicateGroups); json.WriteEndObject();
        json.WriteStartArray("columns");
        foreach (var column in evidence.Columns)
        {
            json.WriteStartObject(); json.WriteString("name", column.Name); json.WriteString("type", column.Type);
            json.WriteBoolean("nullable", column.IsNullable); json.WriteEndObject();
        }
        json.WriteEndArray(); json.WriteEndObject();
    }
    private static void WriteSnapshot(Utf8JsonWriter json, string name, IReadOnlyDictionary<string, object?>? values, IReadOnlyList<ColumnSchema> columns)
    {
        if (values == null) { json.WriteNull(name); return; }
        json.WriteStartObject(name);
        foreach (var pair in values.OrderBy(p => p.Key, StringComparer.Ordinal))
            json.WriteString(pair.Key, pair.Value == null ? null : Value(pair.Value, columns.Single(c => c.Name == pair.Key).Type));
        json.WriteEndObject();
    }
    private static string Value(object value, string nativeType) => value switch
    {
        byte[] bytes => Convert.ToBase64String(bytes),
        string text => text,
        DateOnly date => date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime date when nativeType == "TIMESTAMP WITH TIME ZONE" => DateTime.SpecifyKind(date, DateTimeKind.Utc).ToString("O", CultureInfo.InvariantCulture),
        DateTime date => date.ToString("O", CultureInfo.InvariantCulture),
        DateTimeOffset date => date.UtcDateTime.ToString("O", CultureInfo.InvariantCulture),
        bool boolean => boolean ? "true" : "false",
        IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
        _ => throw new NotSupportedException("El informe no admite este tipo nativo sin una representación explícita.")
    };
    private static string ValidateDestination(string destination)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(destination);
        if (!Path.IsPathFullyQualified(destination) || destination.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("Elige una ruta absoluta local para un informe nuevo.");
        var path = Path.GetFullPath(destination);
        if (OperatingSystem.IsWindows() && (new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network || path.IndexOf(':', 2) >= 0))
            throw new ArgumentException("El informe no admite red ni streams alternativos.");
        if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("El informe debe tener extensión .json.");
        var ancestors = new Stack<DirectoryInfo>();
        for (var dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent) ancestors.Push(dir);
        while (ancestors.TryPop(out var dir))
            if ((dir.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                throw new ArgumentException("El destino debe estar fuera de directorios enlazados o remotos/offline.");
        return path;
    }

    private sealed class LimitedReportStream(Stream inner) : Stream
    {
        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => inner.Length;
        public override long Position { get => inner.Position; set => throw new NotSupportedException(); }
        private void Check(int count) { if (Position + count > MaxBytes) throw new IOException("El informe supera 256 MiB. No se publica una salida truncada."); }
        public override void Flush() => inner.Flush();
        public override Task FlushAsync(CancellationToken cancellationToken) => inner.FlushAsync(cancellationToken);
        public override void Write(byte[] buffer, int offset, int count) { Check(count); inner.Write(buffer, offset, count); }
        public override void Write(ReadOnlySpan<byte> buffer) { Check(buffer.Length); inner.Write(buffer); }
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
        { Check(buffer.Length); return inner.WriteAsync(buffer, cancellationToken); }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
    }
}
