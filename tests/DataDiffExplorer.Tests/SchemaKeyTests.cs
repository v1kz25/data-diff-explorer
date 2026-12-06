using System.Security.Cryptography;
using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class SchemaKeyTests
{
    private static DatasetSchema Shape(params ColumnSchema[] columns) => new(new("unused", new("main", "data")), columns);

    [TestMethod]
    public void ReorderingDoesNotInventColumnChanges()
    {
        var id = new ColumnSchema("id", "BIGINT", false); var text = new ColumnSchema("text", "VARCHAR", true);
        var report = SchemaComparisonService.Compare(Shape(id, text), Shape(text, id));
        Assert.IsTrue(report.OrderChanged); Assert.HasCount(0, report.Changes);
    }

    [TestMethod]
    public void ReportsAddRemoveTypeAndNullabilitySeparately()
    {
        var report = SchemaComparisonService.Compare(
            Shape(new("id", "BIGINT", false), new("old", "VARCHAR", true)),
            Shape(new("id", "DOUBLE", true), new("new", "VARCHAR", true)));
        CollectionAssert.AreEquivalent(Enum.GetValues<SchemaChangeKind>(), report.Changes.Select(c => c.Kind).ToArray());
        var nullability = report.Changes.Single(c => c.Kind == SchemaChangeKind.NullabilityChanged);
        Assert.AreEqual("NOT NULL", nullability.Before); Assert.AreEqual("NULL", nullability.After);
        Assert.IsFalse(report.OrderChanged);
    }

    [TestMethod]
    public async Task ExplicitDifferentKeyNamesValidateAndLeaveSourceUnchanged()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,txt VARCHAR); INSERT INTO a VALUES(1,'a'),(2,NULL); CREATE TABLE b(txt VARCHAR,key BIGINT); INSERT INTO b VALUES('a',1),(NULL,2);");
        var before = SHA256.HashData(File.ReadAllBytes(fixture.Path));
        var service = new SchemaComparisonService();
        var a = await service.ReadSchemaAsync(fixture.Source("a")); var b = await service.ReadSchemaAsync(fixture.Source("b"));
        var result = await service.ValidateKeysAsync(a, b, new("id", "key"));
        Assert.IsTrue(result.IsValid); Assert.AreEqual(2L, result.Left.Rows);
        CollectionAssert.AreEqual(before, SHA256.HashData(File.ReadAllBytes(fixture.Path)));
        Assert.HasCount(1, Directory.GetFiles(fixture.Directory));
        using var exclusive = new FileStream(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [TestMethod]
    public async Task DuplicateNullAndEmptyKeysAreAmbiguous()
    {
        using var fixture = new Fixture("CREATE TABLE a(id VARCHAR); INSERT INTO a VALUES('a'),('a'),(NULL),(''); CREATE TABLE b(id VARCHAR); INSERT INTO b VALUES('a'),('b'),('c'),('d');");
        var service = new SchemaComparisonService();
        var a = await service.ReadSchemaAsync(fixture.Source("a")); var b = await service.ReadSchemaAsync(fixture.Source("b"));
        var result = await service.ValidateKeysAsync(a, b, new("id", "id"));
        Assert.IsFalse(result.IsValid); Assert.AreEqual(2L, result.Left.MissingRows); Assert.AreEqual(1L, result.Left.DuplicateGroups);
        Assert.IsTrue(result.Right.IsValid);
    }

    [TestMethod]
    public async Task IncompatibleMissingAndFloatingKeysAreRejected()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT); CREATE TABLE b(id DECIMAL(20,0)); CREATE TABLE c(id DOUBLE); INSERT INTO c VALUES('NaN'::DOUBLE);");
        var service = new SchemaComparisonService();
        var a = await service.ReadSchemaAsync(fixture.Source("a")); var b = await service.ReadSchemaAsync(fixture.Source("b")); var c = await service.ReadSchemaAsync(fixture.Source("c"));
        Assert.ThrowsExactly<ArgumentException>(() => service.ValidateKeysAsync(a, b, new("id", "id")));
        Assert.ThrowsExactly<ArgumentException>(() => service.ValidateKeysAsync(a, a, new("absent", "id")));
        Assert.ThrowsExactly<ArgumentException>(() => service.ValidateKeysAsync(c, c, new("id", "id")));
    }

    [TestMethod]
    public async Task QuotesIdentifiersAndRejectsSpoofedSchemasAndViews()
    {
        using var fixture = new Fixture("CREATE TABLE \"a.b\"(\"key\"\";--\" BIGINT); INSERT INTO \"a.b\" VALUES(1); CREATE VIEW v AS SELECT * FROM \"a.b\";");
        var service = new SchemaComparisonService();
        var schema = await service.ReadSchemaAsync(fixture.Source("a.b"));
        Assert.IsTrue((await service.ValidateKeysAsync(schema, schema, new("key\";--", "key\";--"))).IsValid);
        var spoofed = schema with { Columns = [new("key\";--", "INTEGER", true)] };
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => service.ValidateKeysAsync(spoofed, spoofed, new("key\";--", "key\";--")));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => service.ReadSchemaAsync(fixture.Source("v")));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => service.ReadSchemaAsync(fixture.Source("a'; DROP TABLE \"a.b\";--")));
    }

    [TestMethod]
    public async Task ViewModelRequiresExplicitKeysAndWarnsAboutDuplicates()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT); INSERT INTO a VALUES(1),(1); CREATE TABLE b(id BIGINT); INSERT INTO b VALUES(1),(2);");
        var model = new MainWindowViewModel(new LocalSourceReader());
        model.Left.PathText = fixture.Path; await model.Left.LoadAsync(); await model.Left.SelectTableAsync(new("main", "a"));
        model.Right.PathText = fixture.Path; await model.Right.LoadAsync(); await model.Right.SelectTableAsync(new("main", "b"));
        Assert.IsFalse(model.CanValidate);
        model.Left.SelectedKey = model.Left.Columns.Single(); model.Right.SelectedKey = model.Right.Columns.Single();
        Assert.IsTrue(model.CanValidate);
        await model.ValidateAsync(); Assert.IsTrue(model.Status.Contains("ADVERTENCIA", StringComparison.Ordinal));
        Assert.IsTrue(model.Status.Contains("bloqueada", StringComparison.Ordinal));
        // Replacing a source invalidates the old mapping and results.
        await model.Left.LoadAsync(); Assert.IsFalse(model.CanValidate); Assert.IsNull(model.Left.SelectedKey);
    }

    private sealed class Fixture : IDisposable
    {
        public string Directory { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "data-diff-schema-" + Guid.NewGuid().ToString("N"));
        public string Path => System.IO.Path.Combine(Directory, "synthetic.duckdb");
        public Fixture(string sql)
        {
            System.IO.Directory.CreateDirectory(Directory);
            var builder = new DuckDBConnectionStringBuilder { DataSource = Path };
            using var db = new DuckDBConnection(builder.ConnectionString); db.Open();
            using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
        }
        public DatasetReference Source(string name) => new(Path, new("main", name));
        public void Dispose() { File.Delete(Path); System.IO.Directory.Delete(Directory); }
    }
}
