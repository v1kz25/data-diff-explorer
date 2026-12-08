using DuckDB.NET.Data;

namespace DataDiffExplorer.Core;

public sealed record TableReference(string Schema, string Name)
{
    public override string ToString() => Schema + "." + Name;
}
public sealed record DatabaseOverview(string FileName, IReadOnlyList<TableReference> Tables);

public interface ILocalDatabaseReader
{
    Task<DatabaseOverview> InspectAsync(string path, CancellationToken cancellationToken = default);
}

/// <summary>Initial read-only metadata probe. Format readers and row comparison belong to later issues.</summary>
public sealed class LocalDuckDbReader : ILocalDatabaseReader
{
    public Task<DatabaseOverview> InspectAsync(string path, CancellationToken cancellationToken = default)
    {
        var fullPath = ValidatePath(path);
        return Task.Run(() => Inspect(fullPath, cancellationToken), cancellationToken);
    }

    internal static string ValidatePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!Path.IsPathFullyQualified(path) || path.StartsWith(@"\\", StringComparison.Ordinal))
            throw new ArgumentException("Selecciona un archivo local con ruta absoluta.", nameof(path));
        var fullPath = Path.GetFullPath(path);
        if(fullPath.StartsWith(@"\\",StringComparison.Ordinal) || fullPath.StartsWith("//",StringComparison.Ordinal))
            throw new ArgumentException("No se admiten rutas remotas ni dispositivos.",nameof(path));
        if (OperatingSystem.IsWindows() && new DriveInfo(Path.GetPathRoot(fullPath)!).DriveType == DriveType.Network)
            throw new ArgumentException("Las unidades de red no están admitidas.", nameof(path));
        if (OperatingSystem.IsWindows() && fullPath.IndexOf(':', 2) >= 0)
            throw new ArgumentException("No se admiten streams alternativos del sistema de archivos.", nameof(path));
        var file = new FileInfo(fullPath);
        var ancestors = new Stack<DirectoryInfo>();
        for (var directory = file.Directory; directory != null; directory = directory.Parent)
            ancestors.Push(directory);
        // Inspect from the local root downward, refusing a junction before probing anything beneath it.
        while (ancestors.TryPop(out var directory))
        {
            var directoryAttributes=directory.Attributes;
            if(directoryAttributes==(FileAttributes)(-1))throw new DirectoryNotFoundException("La carpeta de entrada no existe.");
            if ((directoryAttributes & (FileAttributes.ReparsePoint|FileAttributes.Offline)) != 0) throw new ArgumentException("La ruta debe estar fuera de directorios enlazados o remotos/offline.", nameof(path));
            if(!directory.Exists)throw new DirectoryNotFoundException("La carpeta de entrada no existe.");
        }
        var attributes = File.GetAttributes(fullPath);
        if ((attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
            throw new ArgumentException("No se admiten enlaces ni archivos que requieran hidratación remota.", nameof(path));
        if ((attributes & FileAttributes.Directory) != 0) throw new FileNotFoundException("Selecciona un archivo local existente.");
        return fullPath;
    }

    private static DatabaseOverview Inspect(string path, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        using var session = OpenReadOnly(path);
        using var command = session.Connection.CreateCommand();
        // Catalog metadata only: views are listed without executing stored queries.
        command.CommandText = "SELECT table_schema,table_name FROM information_schema.tables ORDER BY table_schema,table_name LIMIT 100";
        command.UseStreamingMode = true;
        using var reader = command.ExecuteReader();
        var tables = new List<TableReference>();
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            tables.Add(new TableReference(reader.GetString(0), reader.GetString(1)));
        }
        return new DatabaseOverview(Path.GetFileName(path), tables.AsReadOnly());
    }

    internal static ReadOnlyDatabaseSession OpenReadOnly(string path)
    {
        var builder = new DuckDBConnectionStringBuilder { DataSource = ValidatePath(path) };
        var workDirectory = Path.Combine(Path.GetTempPath(), "data-diff-work-" + Guid.NewGuid().ToString("N"));
        builder["access_mode"] = "read_only";
        builder["autoinstall_known_extensions"] = "false";
        builder["autoload_known_extensions"] = "false";
        builder["allow_persistent_secrets"] = "false";
        builder["memory_limit"] = "256MB";
        builder["threads"] = "2";
        builder["temp_directory"] = workDirectory;
        builder["max_temp_directory_size"] = "1GB";
        Directory.CreateDirectory(workDirectory);
        var connection = new DuckDBConnection(builder.ConnectionString);
        try
        {
            connection.Open();
            // DuckDB refuses to configure temp_directory after disabling external access.
            // Finish trusted configuration before exposing the connection to any queries.
            using var command = connection.CreateCommand();
            command.CommandText = "SET enable_external_access=false; SET lock_configuration=true";
            command.ExecuteNonQuery();
        }
        catch { connection.Dispose(); Directory.Delete(workDirectory); throw; }
        return new(connection, workDirectory);
    }
}

internal sealed class ReadOnlyDatabaseSession(DuckDBConnection connection, string workDirectory) : IDisposable
{
    public DuckDBConnection Connection { get; } = connection;
    public void Dispose()
    {
        Connection.Dispose(); // DuckDB releases its spills before removing our private, empty directory.
        Directory.Delete(workDirectory);
    }
}
