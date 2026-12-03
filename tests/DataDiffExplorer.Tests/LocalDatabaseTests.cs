using System.Security.Cryptography;
using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class LocalDatabaseTests
{
    [TestMethod]
    public async Task ReadsSyntheticCatalogWithoutChangingOrLockingInput()
    {
        var directory = Path.Combine(Path.GetTempPath(), "data-diff-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "synthetic.duckdb");
        try
        {
            var builder = new DuckDBConnectionStringBuilder { DataSource = path };
            using (var connection = new DuckDBConnection(builder.ConnectionString))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "CREATE TABLE synthetic(id BIGINT, label VARCHAR); INSERT INTO synthetic VALUES (1,'test');";
                command.ExecuteNonQuery();
            }
            var before = SHA256.HashData(File.ReadAllBytes(path));
            var overview = await new LocalDuckDbReader().InspectAsync(path);
            CollectionAssert.AreEqual(new[] { "main.synthetic" }, overview.Tables.Select(t => t.ToString()).ToArray());
            CollectionAssert.AreEqual(before, SHA256.HashData(File.ReadAllBytes(path)));
            Assert.HasCount(1, Directory.GetFiles(directory));
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        finally { File.Delete(path); Directory.Delete(directory); }
    }

    [TestMethod]
    public void MissingPathIsNotCreated()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".duckdb");
        Assert.ThrowsExactly<FileNotFoundException>(() => new LocalDuckDbReader().InspectAsync(path));
        Assert.IsFalse(File.Exists(path));
    }

    [TestMethod]
    [DataRow("https://example.invalid/data.duckdb")]
    [DataRow(@"\\server\share\data.duckdb")]
    [DataRow("relative.duckdb")]
    public void RejectsNonLocalOrRelativePaths(string path) =>
        Assert.ThrowsExactly<ArgumentException>(() => new LocalDuckDbReader().InspectAsync(path));

    [TestMethod]
    public async Task InvalidDatabaseShowsUsefulErrorAndRecoversButton()
    {
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".duckdb");
        await File.WriteAllTextAsync(path, "synthetic invalid database");
        try
        {
            var model = new MainWindowViewModel(new LocalSourceReader());
            model.Left.PathText = path; await model.Left.LoadAsync();
            Assert.IsTrue(model.CanOpen);
            Assert.IsTrue(model.Left.Status.StartsWith("No se pudo abrir", StringComparison.Ordinal));
            Assert.HasCount(0, model.Left.Tables);
        }
        finally { File.Delete(path); }
    }
}
