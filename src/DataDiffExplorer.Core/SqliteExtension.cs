using System.Security.Cryptography;

namespace DataDiffExplorer.Core;

public static class SqliteExtension
{
    public const string Sha256 = "8EA084754E9BA052E072B351E64A52B8DFC9498D1E0A18EF421C2C793C5AF2A1";
    public const string RelativePath = "v1.5.6/windows_amd64/sqlite_scanner.duckdb_extension";
    public static string DefaultPath => Path.Combine(AppContext.BaseDirectory, "extensions", RelativePath);
    public static string Validate(string? path)
    {
        if (!OperatingSystem.IsWindows() || System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture != System.Runtime.InteropServices.Architecture.X64)
            throw new NotSupportedException("SQLite solo está validado con esta extensión Windows x64.");
        path ??= DefaultPath;
        if (!File.Exists(path)) throw new FileNotFoundException("Falta la extensión SQLite preparada. Ejecuta la preparación con red antes de usar este formato offline.");
        path = LocalDuckDbReader.ValidatePath(path);
        using var stream = File.OpenRead(path);
        if (Convert.ToHexString(SHA256.HashData(stream)) != Sha256)
            throw new InvalidDataException("La extensión SQLite no coincide con la versión/hash verificados; no se carga.");
        return path;
    }
}
