using DuckDB.NET.Data;

namespace DataDiffExplorer.Core;

public sealed record DatabaseOverview(string FileName, IReadOnlyList<string> Tables);

public interface ILocalDatabaseReader
{
    Task<DatabaseOverview> InspectAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>Initial read-only metadata probe. Format readers and row comparison belong to later issues.</summary>
public sealed class LocalDuckDbReader : ILocalDatabaseReader
{
    public Task<DatabaseOverview> InspectAsync(string path, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("Selecciona un archivo local con ruta absoluta.", nameof(path));
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath)) throw new FileNotFoundException("El archivo seleccionado ya no existe.");
        if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(fullPath)!).DriveType == DriveType.Network)
            throw new ArgumentException("Las unidades de red no están admitidas.", nameof(path));
        return Task.Run(() => Inspect(fullPath, cancellationToken), cancellationToken);
    }

    private static DatabaseOverview Inspect(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var builder = new DuckDBConnectionStringBuilder { DataSource = path };
        builder["access_mode"] = "read_only";
        builder["enable_external_access"] = "false";
        builder["autoinstall_known_extensions"] = "false";
        builder["autoload_known_extensions"] = "false";
        builder["allow_persistent_secrets"] = "false";
        using var connection = new DuckDBConnection(builder.ConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        // Catalog metadata only: views are listed without executing stored queries.
        command.CommandText = "SELECT table_schema,table_name FROM information_schema.tables ORDER BY table_schema,table_name LIMIT 101";
        command.UseStreamingMode = true;
        using var reader = command.ExecuteReader();
        var tables = new List<string>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            tables.Add(reader.GetString(0) + "." + reader.GetString(1));
        }
        if (tables.Count > 100) tables[100] = "… más tablas (vista limitada a 100)";
        return new DatabaseOverview(Path.GetFileName(path), tables.AsReadOnly());
    }
}
