using System.Security.Cryptography;
using DataDiffExplorer.Core;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class RowDiffTests
{
    [TestMethod]
    public async Task MatchesHandCheckedReferenceAndPagesWithoutGapsOrRepeats()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT, txt VARCHAR, n DOUBLE); INSERT INTO a VALUES(1,'same','NaN'),(2,NULL,2),(3,'removed',3),(5,'same',5); CREATE TABLE b(n DOUBLE,txt VARCHAR,key BIGINT); INSERT INTO b VALUES('NaN','same',1),(2,'',2),(4,'added',4),(6,'changed',5);");
        var (a, b) = await fixture.Schemas();
        var before = fixture.Hash(); string work;
        await using (var session = await RowDiffSession.CreateAsync(a, b, new("id", "key")))
        {
            work = session.WorkingDirectory;
            Assert.AreEqual(new DiffSummary(1, 1, 2), session.Summary);
            var all = new List<RowDifference>(); DiffCursor? cursor = null;
            do { var page = await session.ReadPageAsync(cursor, 1); all.AddRange(page.Rows); cursor = page.Next; } while (cursor != null);
            CollectionAssert.AreEqual(new long[] { 2, 3, 4, 5 }, all.Select(r => Convert.ToInt64(r.Key)).ToArray());
            CollectionAssert.AreEqual(new[] { RowChangeKind.Modified, RowChangeKind.Removed, RowChangeKind.Added, RowChangeKind.Modified }, all.Select(r => r.Kind).ToArray());
            CollectionAssert.AreEqual(new long[] { 1, 2, 3, 4 }, all.Select(r => r.Position).ToArray());
            Assert.IsNull(all[0].Before!["txt"]); Assert.AreEqual("", all[0].After!["txt"]);
            Assert.IsNull(all[1].After); Assert.IsNull(all[2].Before);
            Assert.AreEqual(5d, all[3].Before!["n"]); Assert.AreEqual(6d, all[3].After!["n"]);
            var repeat = await session.ReadPageAsync(size: 1); Assert.AreEqual(2L, repeat.Rows[0].Key);
            Assert.HasCount(0, (await session.ReadPageAsync(new(session.Id, 4), 1)).Rows);
        }
        Assert.IsFalse(Directory.Exists(work)); CollectionAssert.AreEqual(before, fixture.Hash());
        Assert.HasCount(1, Directory.GetFiles(fixture.DirectoryPath));
        using var exclusive = new FileStream(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [TestMethod]
    public async Task SnapshotRemainsStableAfterOriginalChanges()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,txt VARCHAR); INSERT INTO a VALUES(1,'before'); CREATE TABLE b(id BIGINT,txt VARCHAR); INSERT INTO b VALUES(1,'after');");
        var (a, b) = await fixture.Schemas();
        await using var session = await RowDiffSession.CreateAsync(a, b, new("id", "id"));
        fixture.Execute("UPDATE b SET txt='changed later'"); // Deliberate external change after successful snapshot; not a diff write.
        var page = await session.ReadPageAsync(); Assert.AreEqual("after", page.Rows[0].After!["txt"]);
    }

    [TestMethod]
    [DataRow("NULL")]
    [DataRow("1")]
    public async Task RevalidatesBadKeysInsteadOfTrustingPriorValidation(string secondKey)
    {
        using var fixture = new Fixture($"CREATE TABLE a(id BIGINT); INSERT INTO a VALUES(1),({secondKey}); CREATE TABLE b(id BIGINT); INSERT INTO b VALUES(1),(2);");
        var (a, b) = await fixture.Schemas(); var before = fixture.Hash();
        var error = await Assert.ThrowsExactlyAsync<AmbiguousKeyException>(() => RowDiffSession.CreateAsync(a, b, new("id", "id")));
        Assert.IsFalse(error.Quality.Left.IsValid); CollectionAssert.AreEqual(before, fixture.Hash());
    }

    [TestMethod]
    public async Task UsesBinaryTextPolicyEvenOnCollatedColumns()
    {
        using var fixture = new Fixture("CREATE TABLE a(id VARCHAR COLLATE NOCASE, txt VARCHAR COLLATE NOCASE); INSERT INTO a VALUES('A','old'),('a','Same'); CREATE TABLE b(id VARCHAR COLLATE NOCASE,txt VARCHAR COLLATE NOCASE); INSERT INTO b VALUES('A','new'),('a','same');");
        var (a, b) = await fixture.Schemas();
        await using var session = await RowDiffSession.CreateAsync(a, b, new("id", "id"));
        Assert.AreEqual(new DiffSummary(0, 0, 2), session.Summary);
        CollectionAssert.AreEqual(new[] { "A", "a" }, (await session.ReadPageAsync()).Rows.Select(r => (string)r.Key).ToArray());
    }

    [TestMethod]
    public async Task PreservesDecimalIntegersAndTimestampValues()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,n DECIMAL(18,2),d DATE,t TIMESTAMP,z TIMESTAMPTZ); INSERT INTO a VALUES(9007199254740993,0.10,DATE '2026-01-01',TIMESTAMP '2026-01-01 00:00:00.000001',TIMESTAMPTZ '2026-01-01 00:00:00+00'); CREATE TABLE b AS SELECT * FROM a; UPDATE b SET n=0.20,z=TIMESTAMPTZ '2026-01-01 01:00:00+01';");
        var (a, b) = await fixture.Schemas();
        await using var session = await RowDiffSession.CreateAsync(a, b, new("id", "id"));
        var row = (await session.ReadPageAsync()).Rows.Single();
        Assert.AreEqual(9007199254740993L, row.Key); Assert.AreEqual(0.10m, row.Before!["n"]); Assert.AreEqual(0.20m, row.After!["n"]);
        Assert.AreEqual(row.Before["z"], row.After["z"]); Assert.AreEqual(row.Before["t"], row.After["t"]);
    }

    [TestMethod]
    public async Task RejectsStaleSchemaNestedAndOversizedCells()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,txt VARCHAR); INSERT INTO a VALUES(1,repeat('x',4097)); CREATE TABLE b AS SELECT * FROM a;");
        var (a, b) = await fixture.Schemas();
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => RowDiffSession.CreateAsync(a, b, new("id", "id")));
        fixture.Execute("UPDATE a SET txt='x'; UPDATE b SET txt='y'; ALTER TABLE b ADD COLUMN extra BIGINT;");
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => RowDiffSession.CreateAsync(a, b, new("id", "id")));
        var nested = a with { Columns = [new("id", "BIGINT", true), new("txt", "STRUCT(a BIGINT)", true)] };
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => RowDiffSession.CreateAsync(nested, nested, new("id", "id")));
    }

    [TestMethod]
    public async Task EmptyIdenticalAndKeyOnlyTablesHaveCorrectCounts()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT); CREATE TABLE b(id BIGINT);");
        var (a, b) = await fixture.Schemas();
        await using (var empty = await RowDiffSession.CreateAsync(a, b, new("id", "id")))
        { Assert.AreEqual(0L, empty.Summary.Total); Assert.HasCount(0, (await empty.ReadPageAsync()).Rows); }
        fixture.Execute("INSERT INTO a VALUES(1),(2); INSERT INTO b VALUES(2),(3);");
        await using var keys = await RowDiffSession.CreateAsync(a, b, new("id", "id"));
        Assert.AreEqual(new DiffSummary(1, 1, 0), keys.Summary);
    }

    [TestMethod]
    public async Task RejectsForeignCursorPageBoundsAndDisposedSessionAndAllowsCancelRetry()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT); CREATE TABLE b(id BIGINT); INSERT INTO a VALUES(1);");
        var (a, b) = await fixture.Schemas();
        var session = await RowDiffSession.CreateAsync(a, b, new("id", "id")); var work = session.WorkingDirectory;
        try
        {
            await Assert.ThrowsExactlyAsync<ArgumentException>(() => session.ReadPageAsync(new(Guid.NewGuid(), 0)));
            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => session.ReadPageAsync(size: 101));
            await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(() => session.ReadPageAsync(size: 0));
            await Assert.ThrowsAsync<OperationCanceledException>(() => session.ReadPageAsync(token: new CancellationToken(true)));
            Assert.HasCount(1, (await session.ReadPageAsync()).Rows);
        }
        finally { await session.DisposeAsync(); }
        await Assert.ThrowsExactlyAsync<ObjectDisposedException>(() => session.ReadPageAsync());
        await session.DisposeAsync(); Assert.IsFalse(Directory.Exists(work));
    }

    [TestMethod]
    public async Task CancellationDuringLargeMaterializationCleansWorkspaceAndPreservesInput()
    {
        using var fixture = new Fixture("CREATE TABLE a AS SELECT i::BIGINT id,'old-'||i txt FROM range(1000000) t(i); CREATE TABLE b AS SELECT i::BIGINT id,'new-'||i txt FROM range(1000000) t(i);");
        var (a, b) = await fixture.Schemas(); var before = fixture.Hash();
        var directories = Directory.GetDirectories(Path.GetTempPath(), "data-diff-session-*").Order().ToArray();
        using var cancellation = new CancellationTokenSource(); var started = false;
        var progress = new InlineProgress(stage => { if (stage == DiffStage.Materializing) { started = true; cancellation.CancelAfter(25); } });
        await Assert.ThrowsExactlyAsync<OperationCanceledException>(() => RowDiffSession.CreateAsync(a, b, new("id", "id"), cancellation.Token, progress));
        Assert.IsTrue(started); CollectionAssert.AreEqual(before, fixture.Hash());
        CollectionAssert.AreEqual(directories, Directory.GetDirectories(Path.GetTempPath(), "data-diff-session-*").Order().ToArray());
        using var exclusive = new FileStream(fixture.Path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [TestMethod]
    public async Task AttachesTwoSeparateFilesReadOnlyAndReleasesBothAfterSnapshot()
    {
        const string sql = "CREATE TABLE a(id BIGINT,txt VARCHAR); INSERT INTO a VALUES(1,'old'); CREATE TABLE b(id BIGINT,txt VARCHAR); INSERT INTO b VALUES(1,'new');";
        using var left = new Fixture(sql); using var right = new Fixture(sql);
        var (a, _) = await left.Schemas(); var (_, b) = await right.Schemas();
        var aHash = left.Hash(); var bHash = right.Hash();
        await using var session = await RowDiffSession.CreateAsync(a, b, new("id", "id"));
        Assert.AreEqual(new DiffSummary(0, 0, 1), session.Summary);
        using var aExclusive = new FileStream(left.Path, FileMode.Open, FileAccess.Read, FileShare.None);
        using var bExclusive = new FileStream(right.Path, FileMode.Open, FileAccess.Read, FileShare.None);
        CollectionAssert.AreEqual(aHash, SHA256.HashData(aExclusive)); CollectionAssert.AreEqual(bHash, SHA256.HashData(bExclusive));
    }

    [TestMethod]
    public async Task QuotedColumnIdentifiersAreComparedWithoutExecutingSql()
    {
        using var fixture = new Fixture("CREATE TABLE a(\"k\"\";--\" BIGINT, \"text.field\" VARCHAR); INSERT INTO a VALUES(1,'old'); CREATE TABLE b AS SELECT * FROM a; UPDATE b SET \"text.field\"='new';");
        var (a, b) = await fixture.Schemas();
        await using var session = await RowDiffSession.CreateAsync(a, b, new("k\";--", "k\";--"));
        var row = (await session.ReadPageAsync()).Rows.Single();
        Assert.AreEqual("old", row.Before!["text.field"]); Assert.AreEqual("new", row.After!["text.field"]);
    }

    private sealed class InlineProgress(Action<DiffStage> report) : IProgress<DiffStage> { public void Report(DiffStage value) => report(value); }
    private sealed class Fixture : IDisposable
    {
        public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("data-diff-row-test-").FullName;
        public string Path => System.IO.Path.Combine(DirectoryPath, "síntesis ' prueba.duckdb");
        public Fixture(string sql) => Execute(sql);
        public void Execute(string sql)
        {
            var builder = new DuckDBConnectionStringBuilder { DataSource = Path };
            using var db = new DuckDBConnection(builder.ConnectionString); db.Open();
            using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
        }
        public byte[] Hash() { using var stream = File.OpenRead(Path); return SHA256.HashData(stream); }
        public async Task<(DatasetSchema, DatasetSchema)> Schemas()
        {
            var service = new SchemaComparisonService();
            return (await service.ReadSchemaAsync(new(Path, new("main", "a"))), await service.ReadSchemaAsync(new(Path, new("main", "b"))));
        }
        public void Dispose() { File.Delete(Path); Directory.Delete(DirectoryPath); }
    }
}
