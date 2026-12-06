using DataDiffExplorer.Core;
using DuckDB.NET.Data;

if (args.Length != 1 || args[0] != "prepare") throw new ArgumentException("Usage: ReaderSetup prepare (network preparation only)");
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../.."));
var cache = Path.Combine(root, ".tools", "reader-extensions"); Directory.CreateDirectory(cache);
var extension = Path.Combine(cache, SqliteExtension.RelativePath);
if (!File.Exists(extension))
{
    var builder = new DuckDBConnectionStringBuilder { DataSource = ":memory:" };
    builder["extension_directory"] = cache; builder["autoinstall_known_extensions"] = "false"; builder["autoload_known_extensions"] = "false";
    builder["allow_unsigned_extensions"] = "false"; builder["allow_community_extensions"] = "false";
    using var db = new DuckDBConnection(builder.ConnectionString); db.Open(); using var cmd = db.CreateCommand();
    cmd.CommandText = "INSTALL sqlite"; cmd.ExecuteNonQuery();
}
SqliteExtension.Validate(extension);
Console.WriteLine("SQLite prepared and SHA256 verified for DuckDB 1.5.6/windows_amd64. No global installation.");
