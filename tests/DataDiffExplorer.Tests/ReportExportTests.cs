using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class ReportExportTests
{
    private const string GoldenSql = """
        CREATE TABLE a(id BIGINT,txt VARCHAR,n DOUBLE);
        INSERT INTO a VALUES(1,NULL,'NaN'),(2,'café "x"'||chr(10)||'=1+1','Infinity');
        CREATE TABLE b(txt VARCHAR,n DOUBLE,id BIGINT);
        INSERT INTO b VALUES('','NaN',1),('雪🚀','-Infinity',3);
        """;

    [TestMethod]
    public async Task MatchesGoldenJsonAndStableBytesAcrossCulturesWithoutPathsOrSql()
    {
        using var fixture = new Fixture(GoldenSql); var before = fixture.Hash();
        await using var result = await fixture.Result();
        var culture = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("es-ES"); await LocalReportExporter.ExportAsync(result, fixture.Output("one.json"));
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("en-US"); await LocalReportExporter.ExportAsync(result, fixture.Output("two.json"));
        }
        finally { CultureInfo.CurrentCulture = culture; }
        var bytes = await File.ReadAllBytesAsync(fixture.Output("one.json")); CollectionAssert.AreEqual(bytes, await File.ReadAllBytesAsync(fixture.Output("two.json")));
        using var actual = JsonDocument.Parse(bytes);
        using var expected = JsonDocument.Parse(await File.ReadAllTextAsync(System.IO.Path.Combine(AppContext.BaseDirectory, "Fixtures", "report-v1.golden.json")));
        Assert.IsTrue(JsonElement.DeepEquals(expected.RootElement, actual.RootElement));
        var text = System.Text.Encoding.UTF8.GetString(bytes);
        Assert.IsFalse(text.Contains(fixture.DirectoryPath, StringComparison.OrdinalIgnoreCase)); Assert.IsFalse(text.Contains("CREATE TABLE", StringComparison.Ordinal));
        CollectionAssert.AreEqual(before, fixture.Hash()); Assert.HasCount(3, Directory.GetFiles(fixture.DirectoryPath));
    }

    [TestMethod]
    public async Task PreservesExactNumbersTimesAndSchemaChanges()
    {
        using var fixture = new Fixture("""
            CREATE TABLE a(id BIGINT NOT NULL,n DECIMAL(18,2),d DATE,t TIMESTAMP,z TIMESTAMPTZ);
            INSERT INTO a VALUES(9007199254740993,0.10,DATE '2026-01-01',TIMESTAMP '2026-01-01 00:00:00.000001',TIMESTAMPTZ '2026-01-01 01:00:00+01');
            CREATE TABLE b AS SELECT * FROM a; UPDATE b SET n=0.20;
            """);
        await using var result = await fixture.Result(); var output = fixture.Output("exact.json");
        await LocalReportExporter.ExportAsync(result, output);
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        var root = json.RootElement; var row = root.GetProperty("rows")[0];
        Assert.AreEqual("9007199254740993", row.GetProperty("key").GetString());
        Assert.AreEqual("0.10", row.GetProperty("before").GetProperty("n").GetString());
        Assert.AreEqual("0.20", row.GetProperty("after").GetProperty("n").GetString());
        Assert.AreEqual("2026-01-01", row.GetProperty("before").GetProperty("d").GetString());
        Assert.AreEqual("2026-01-01T00:00:00.0000000Z", row.GetProperty("before").GetProperty("z").GetString());
        StringAssert.Contains(row.GetProperty("before").GetProperty("t").GetString()!, "000001");
        Assert.AreEqual(row.GetProperty("before").GetProperty("z").GetString(), row.GetProperty("after").GetProperty("z").GetString());
        Assert.HasCount(1, root.GetProperty("schemaChanges").EnumerateArray().ToArray());
        Assert.AreEqual("NullabilityChanged", root.GetProperty("schemaChanges")[0].GetProperty("kind").GetString());
    }

    [TestMethod]
    public async Task RefusesExistingTargetsOriginalsAndUnsafePathsThenRecovers()
    {
        using var fixture = new Fixture(GoldenSql); var before = fixture.Hash();
        await using var result = await fixture.Result();
        var existing = fixture.Output("existing.json"); await File.WriteAllTextAsync(existing, "sentinel");
        await Assert.ThrowsExactlyAsync<IOException>(() => LocalReportExporter.ExportAsync(result, existing));
        Assert.AreEqual("sentinel", await File.ReadAllTextAsync(existing));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => LocalReportExporter.ExportAsync(result, fixture.Path));
        foreach (var path in new[] { "relative.json", @"\\server\share\report.json", fixture.Output("report.csv"), fixture.Output("report.json:stream") })
            await Assert.ThrowsExactlyAsync<ArgumentException>(() => LocalReportExporter.ExportAsync(result, path));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => LocalReportExporter.ExportAsync(result, System.IO.Path.Combine(result.WorkingDirectory, "report.json")));
        await LocalReportExporter.ExportAsync(result, fixture.Output("recovered.json"));
        CollectionAssert.AreEqual(before, fixture.Hash()); Assert.HasCount(0, Directory.GetFiles(fixture.DirectoryPath, ".data-diff-report-*.tmp"));
    }

    [TestMethod]
    public async Task CancellationDuringStreamingDeletesOnlyOwnTemporaryAndLeavesSessionUsable()
    {
        using var fixture = new Fixture("CREATE TABLE a AS SELECT i::BIGINT id FROM range(125) t(i); CREATE TABLE b(id BIGINT);");
        await using var result = await fixture.Result(); var before = fixture.Hash(); var output = fixture.Output("cancel.json");
        using var cts = new CancellationTokenSource();
        var progress = new InlineProgress(_ => cts.Cancel());
        await Assert.ThrowsAsync<OperationCanceledException>(() => LocalReportExporter.ExportAsync(result, output, cts.Token, progress));
        Assert.IsFalse(File.Exists(output)); Assert.HasCount(1, Directory.GetFiles(fixture.DirectoryPath));
        await LocalReportExporter.ExportAsync(result, output); CollectionAssert.AreEqual(before, fixture.Hash());
        using var json = JsonDocument.Parse(await File.ReadAllTextAsync(output)); Assert.AreEqual(125, json.RootElement.GetProperty("rows").GetArrayLength());
    }

    [TestMethod]
    public async Task RowLimitRejectsWholeReportWithoutCreatingPartialOutput()
    {
        using var fixture = new Fixture("CREATE TABLE a AS SELECT i::BIGINT id FROM range(100001) t(i); CREATE TABLE b(id BIGINT);");
        await using var result = await fixture.Result();
        await Assert.ThrowsExactlyAsync<NotSupportedException>(() => LocalReportExporter.ExportAsync(result, fixture.Output("too-many.json")));
        Assert.HasCount(1, Directory.GetFiles(fixture.DirectoryPath));
    }

    [TestMethod]
    public async Task ByteLimitFailsClosedAndCleansTemporaryWithoutTruncatingReport()
    {
        string Columns(char suffix) => string.Join(",", Enumerable.Range(0, 31).Select(i => $"repeat(chr(1),4095)||'{suffix}' c{i}"));
        using var fixture = new Fixture($"CREATE TABLE a AS SELECT i::BIGINT id,{Columns('a')} FROM range(200) t(i); CREATE TABLE b AS SELECT i::BIGINT id,{Columns('b')} FROM range(200) t(i);");
        var before = fixture.Hash(); await using var result = await fixture.Result();
        var output = fixture.Output("too-large.json");
        var error = await Assert.ThrowsExactlyAsync<IOException>(() => LocalReportExporter.ExportAsync(result, output));
        StringAssert.Contains(error.Message, "256 MiB"); Assert.IsFalse(File.Exists(output));
        Assert.HasCount(1, Directory.GetFiles(fixture.DirectoryPath)); CollectionAssert.AreEqual(before, fixture.Hash());
    }

    [TestMethod]
    public async Task DestinationCreatedDuringExportIsPreserved()
    {
        using var fixture = new Fixture(GoldenSql); await using var result = await fixture.Result();
        var output = fixture.Output("race.json");
        await Assert.ThrowsExactlyAsync<IOException>(() => LocalReportExporter.ExportAsync(result, output,
            progress: new InlineProgress(_ => File.WriteAllText(output, "external sentinel"))));
        Assert.AreEqual("external sentinel", await File.ReadAllTextAsync(output));
        Assert.HasCount(2, Directory.GetFiles(fixture.DirectoryPath));
    }

    [TestMethod]
    public async Task ViewModelExportsOnlyValidatedSnapshotAndRecoversFromExistingDestination()
    {
        using var fixture = new Fixture(GoldenSql); var (a, b) = await fixture.Schemas();
        await using var model = new DiffReviewViewModel { ExportPath = fixture.Output("ui.json") };
        Assert.IsFalse(model.CanExport); await model.StartAsync(a, b, new("id", "id")); Assert.IsTrue(model.CanExport);
        await model.ExportAsync(); StringAssert.Contains(model.Status, "guardado completo");
        await model.ExportAsync(); StringAssert.Contains(model.Status, "no se sobrescribe"); Assert.IsTrue(model.CanExport); Assert.IsFalse(model.IsBusy);
        model.Invalidate(); Assert.IsFalse(model.CanExport);
    }

    private sealed class InlineProgress(Action<long> action) : IProgress<long> { public void Report(long value) => action(value); }
    private sealed class Fixture : IDisposable
    {
        public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("data-diff-report-test-").FullName;
        public string Path => System.IO.Path.Combine(DirectoryPath, "original.json"); // Deliberately looks like an export destination.
        public string Output(string name) => System.IO.Path.Combine(DirectoryPath, name);
        public Fixture(string sql)
        {
            using var db = new DuckDBConnection(new DuckDBConnectionStringBuilder { DataSource = Path }.ConnectionString); db.Open();
            using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
        }
        public byte[] Hash() { using var file = File.OpenRead(Path); return SHA256.HashData(file); }
        public async Task<(DatasetSchema, DatasetSchema)> Schemas()
        {
            var service = new SchemaComparisonService();
            return (await service.ReadSchemaAsync(new(Path, new("main", "a"))), await service.ReadSchemaAsync(new(Path, new("main", "b"))));
        }
        public async Task<RowDiffSession> Result() { var (a, b) = await Schemas(); return await RowDiffSession.CreateAsync(a, b, new("id", "id")); }
        public void Dispose()
        {
            // Only own newly created fixture directory; never descend through links or delete arbitrary paths.
            foreach (var file in Directory.GetFiles(DirectoryPath)) File.Delete(file);
            Directory.Delete(DirectoryPath);
        }
    }
}
