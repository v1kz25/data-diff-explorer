namespace DataDiffExplorer.Core;

internal static class LocalJsonPath
{
    internal static string Absolute(string value)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value);
        if (!Path.IsPathFullyQualified(value)) throw new ArgumentException("Elige una ruta absoluta local.");
        var path = Path.GetFullPath(value);
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal) ||
            OperatingSystem.IsWindows() && (new DriveInfo(Path.GetPathRoot(path)!).DriveType == DriveType.Network || path.IndexOf(':', 2) >= 0))
            throw new ArgumentException("No se admiten rutas remotas, dispositivos ni streams alternativos.");
        return path;
    }

    internal static string NewFile(string value)
    {
        var path = Absolute(value);
        if (!string.Equals(Path.GetExtension(path), ".json", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("El archivo debe tener extensión .json.");
        var ancestors = new Stack<DirectoryInfo>();
        for (var dir = new FileInfo(path).Directory; dir != null; dir = dir.Parent) ancestors.Push(dir);
        while (ancestors.TryPop(out var dir))
            if ((dir.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Offline)) != 0)
                throw new ArgumentException("El destino debe estar fuera de directorios enlazados o remotos/offline.");
        return path;
    }
}
