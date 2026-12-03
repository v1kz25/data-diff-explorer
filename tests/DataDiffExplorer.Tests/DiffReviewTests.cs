using System.Security.Cryptography;
using System.Diagnostics;
using System.Text.Json;
using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class DiffReviewTests
{
    public TestContext TestContext { get; set; } = null!;

    [TestMethod]
    public async Task MillionRowViewModelKeepsFiftyRowsWithMeasuredProcessMemory()
    {
        using var fixture = new Fixture(1_000_000);
        var (a, b) = await fixture.Schemas(); var before = fixture.Hash();
        using var process = Process.GetCurrentProcess();
        long resident = 0, privateBytes = 0, managed = 0;
        void Sample()
        {
            process.Refresh();
            resident = Math.Max(resident, process.WorkingSet64);
            privateBytes = Math.Max(privateBytes, process.PrivateMemorySize64);
            managed = Math.Max(managed, GC.GetTotalMemory(false));
        }
        Sample(); var baseline = resident;
        using var timer = new Timer(_ => { lock (process) Sample(); }, null, 0, 20);
        await using var model = new DiffReviewViewModel();
        var watch = Stopwatch.StartNew(); await model.StartAsync(a, b, new("id", "id")); watch.Stop();
        var creationMs = watch.Elapsed.TotalMilliseconds;
        Assert.AreEqual(new DiffSummary(0, 0, 1_000_000), model.Summary);
        watch.Restart();
        for (var i = 0; i < 20; i++)
        {
            Assert.HasCount(50, model.Rows);
            Assert.AreEqual(i * 50 + 1L, model.Rows[0].Difference.Position);
            model.SelectedRow = model.Rows[0]; Assert.IsTrue(model.Details.Length > 0);
            foreach (var row in model.Rows) { _ = row.Before; _ = row.After; _ = row.Key; }
            if (i < 19) await model.NextAsync();
        }
        watch.Stop(); lock (process) Sample(); await timer.DisposeAsync();
        var pagingMs = watch.Elapsed.TotalMilliseconds;
        await model.DisposeAsync();
        CollectionAssert.AreEqual(before, fixture.Hash()); Assert.HasCount(1, Directory.GetFiles(fixture.DirectoryPath));
        Assert.IsLessThan(128L * 1024 * 1024, managed);
        Assert.IsLessThan(768L * 1024 * 1024, resident);
        TestContext.WriteLine(JsonSerializer.Serialize(new
        {
            rowsPerTable = 1_000_000, tables = 2, inputBytes = new FileInfo(fixture.Path).Length,
            creationMs, twentyPagesOfFiftyMs = pagingMs, retainedRows = 50,
            baselineResidentBytes = baseline, sampledResidentBytes = resident, sampledPrivateBytes = privateBytes,
            sampledManagedBytes = managed, samplePeriodMs = 20, inputUnchanged = true,
            os = Environment.OSVersion.ToString(), runtime = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            logicalProcessors = Environment.ProcessorCount, availableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            limitation = "testhost process includes fixture generation and other tests; viewmodel only, no rendering; sampled peaks may be missed"
        }));
    }

    [TestMethod]
    public async Task KeepsOnlyOnePageAndNavigatesBackWithoutGapsThenInvalidatesAndCleans()
    {
        using var fixture = new Fixture(125);
        var (a, b) = await fixture.Schemas(); var before = fixture.Hash();
        await using var model = new DiffReviewViewModel();
        await model.StartAsync(a, b, new("id", "id"));
        Assert.AreEqual(new DiffSummary(0, 0, 125), model.Summary);
        Assert.HasCount(50, model.Rows); Assert.IsFalse(model.CanPrevious); Assert.IsTrue(model.CanNext);
        model.SelectedRow = model.Rows[0]; StringAssert.Contains(model.Details, "old-0"); StringAssert.Contains(model.Details, "new-0");
        var cancelPage = true;
        model.PropertyChanged += (_, e) =>
        {
            if (cancelPage && e.PropertyName == nameof(model.Status) && model.Status == "Leyendo página…")
            { cancelPage = false; model.Cancel(); }
        };
        await model.NextAsync(); Assert.AreEqual(1L, model.Rows[0].Difference.Position); StringAssert.Contains(model.Status, "Página cancelada");
        await model.NextAsync(); Assert.AreEqual(51L, model.Rows[0].Difference.Position); Assert.HasCount(50, model.Rows); Assert.IsNull(model.SelectedRow);
        await model.PreviousAsync(); Assert.AreEqual(1L, model.Rows[0].Difference.Position);
        await model.NextAsync(); await model.NextAsync(); Assert.HasCount(25, model.Rows); Assert.AreEqual(125L, model.Rows[^1].Difference.Position); Assert.IsFalse(model.CanNext);
        await model.PreviousAsync(); Assert.AreEqual(51L, model.Rows[0].Difference.Position);
        model.Invalidate(); Assert.HasCount(0, model.Rows); Assert.IsNull(model.Summary); Assert.IsFalse(model.CanNext);
        await model.DisposeAsync(); CollectionAssert.AreEqual(before, fixture.Hash());
        Assert.HasCount(1, Directory.GetFiles(fixture.DirectoryPath));
        using var exclusive = new FileStream(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [TestMethod]
    public async Task MainSelectionRequiresRevalidationAndDiscardsOldResult()
    {
        using var fixture = new Fixture(3);
        var model = new MainWindowViewModel(new LocalSourceReader());
        try
        {
            model.Left.PathText = fixture.Path; await model.Left.LoadAsync(); await model.Left.SelectTableAsync(new("main", "a"));
            model.Right.PathText = fixture.Path; await model.Right.LoadAsync(); await model.Right.SelectTableAsync(new("main", "b"));
            model.Left.SelectedKey = model.Left.Columns[0]; model.Right.SelectedKey = model.Right.Columns[0];
            Assert.IsFalse(model.CanCompare); await model.ValidateAsync(); Assert.IsTrue(model.CanCompare);
            await model.CompareAsync(); Assert.HasCount(3, model.Review.Rows);
            await model.ValidateAsync(); Assert.HasCount(0, model.Review.Rows);
            await model.CompareAsync(); Assert.HasCount(3, model.Review.Rows);
            model.Left.PathText = fixture.Path + ".missing"; Assert.IsFalse(model.CanCompare); Assert.HasCount(0, model.Review.Rows);
        }
        finally { Assert.IsTrue(await model.TryCloseAsync()); }
    }

    [TestMethod]
    public async Task CancelsLargeCreationAndCanRetryWithoutPublishingPartialRows()
    {
        using var fixture = new Fixture(1_000_000);
        var (a, b) = await fixture.Schemas(); var before = fixture.Hash();
        var prior = Directory.GetDirectories(Path.GetTempPath(), "data-diff-session-*").Order().ToArray();
        await using var model = new DiffReviewViewModel();
        var cancelRequested = false;
        model.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(model.Status) && model.Status.StartsWith("Calculando", StringComparison.Ordinal))
            { cancelRequested = true; model.Cancel(); }
        };
        await model.StartAsync(a, b, new("id", "id"));
        Assert.IsTrue(cancelRequested); Assert.IsFalse(model.IsBusy); Assert.IsFalse(model.CanCancel);
        Assert.HasCount(0, model.Rows); Assert.IsNull(model.Summary); StringAssert.Contains(model.Status, "cancelada");
        CollectionAssert.AreEqual(prior, Directory.GetDirectories(Path.GetTempPath(), "data-diff-session-*").Order().ToArray());
        CollectionAssert.AreEqual(before, fixture.Hash());
        // A later failure also recovers the busy state and never looks like an empty successful result.
        await model.StartAsync(a with { Columns = [new("id", "BIGINT", true), new("n", "STRUCT(v BIGINT)", true)] }, b, new("id", "id"));
        Assert.IsFalse(model.IsBusy); StringAssert.Contains(model.Status, "Desconocido"); Assert.IsNull(model.Summary);
    }

    [TestMethod]
    public async Task UnsupportedFormatAndEmptyResultRemainDistinct()
    {
        using var fixture = new Fixture(0); var (a, b) = await fixture.Schemas();
        await using var model = new DiffReviewViewModel();
        await model.StartAsync(a with { Source = a.Source with { Format = DatasetFormat.Parquet } }, b, new("id", "id"));
        Assert.IsNull(model.Summary); StringAssert.Contains(model.Status, "Desconocido");
        await model.StartAsync(a, b, new("id", "id"));
        Assert.AreEqual(new DiffSummary(0, 0, 0), model.Summary); Assert.AreEqual("Sin diferencias", model.PageLabel);
        Assert.IsFalse(model.CanNext); Assert.IsFalse(model.CanPrevious);
    }

    [TestMethod]
    public void DisplaysNullEmptyAbsentAndControlCharactersUnambiguously()
    {
        Assert.AreEqual("NULL", DifferenceRow.Format(null)); Assert.AreEqual("\"\"", DifferenceRow.Format(""));
        Assert.AreEqual("\"line\\n\\\"\\u202E\"", DifferenceRow.Format("line\n\"\u202e"));
        var row = new DifferenceRow(new(1, RowChangeKind.Added, 1L, null, new Dictionary<string, object?> { ["txt"] = new string('x', 500) }));
        Assert.AreEqual("(fila ausente)", row.Before); StringAssert.Contains(row.After, "abreviada"); StringAssert.Contains(row.Details, new string('x', 500));
    }

    private sealed class Fixture : IDisposable
    {
        public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("data-diff-review-test-").FullName;
        public string Path => System.IO.Path.Combine(DirectoryPath, "synthetic.duckdb");
        public Fixture(int rows)
        {
            using var db = new DuckDBConnection(new DuckDBConnectionStringBuilder { DataSource = Path }.ConnectionString); db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = $"CREATE TABLE a AS SELECT i::BIGINT id,'old-'||i txt FROM range({rows}) t(i); CREATE TABLE b AS SELECT i::BIGINT id,'new-'||i txt FROM range({rows}) t(i);";
            cmd.ExecuteNonQuery();
        }
        public byte[] Hash() { using var file = File.OpenRead(Path); return SHA256.HashData(file); }
        public async Task<(DatasetSchema, DatasetSchema)> Schemas()
        {
            var service = new SchemaComparisonService();
            return (await service.ReadSchemaAsync(new(Path, new("main", "a"))), await service.ReadSchemaAsync(new(Path, new("main", "b"))));
        }
        public void Dispose() { File.Delete(Path); Directory.Delete(DirectoryPath); }
    }
}
