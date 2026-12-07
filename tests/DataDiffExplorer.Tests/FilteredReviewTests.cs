using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class FilteredReviewTests
{
    public TestContext TestContext { get; set; }=null!;

    [TestMethod]
    public async Task FiltersUseNativeEqualityAndLiteralBinaryTextOnBothSnapshots()
    {
        using var f=new Fixture("CREATE TABLE a(id BIGINT,txt VARCHAR COLLATE NOCASE,n DOUBLE); INSERT INTO a VALUES(1,'same',1),(2,NULL,'NaN'),(3,'AAA',0),(4,'removed',4),(5,'same',1),(7,'needle%_'';--',7); CREATE TABLE b(key BIGINT,txt VARCHAR COLLATE NOCASE,n DOUBLE); INSERT INTO b VALUES(1,'same',1),(2,'','NaN'),(3,'aaa','-0'),(5,'same',2),(6,'needle',6),(7,'other',7);");
        var (a,b)=await f.Schemas(); var before=f.Hash();
        await using(var s=await RowDiffSession.CreateAsync(a,b,new("id","key")))
        {
            Assert.AreEqual(new DiffSummary(1,1,4),s.Summary);
            Assert.AreEqual(new DiffSummary(0,0,1),await s.SummarizeAsync(new(ChangedColumn:"n")));
            CollectionAssert.AreEqual(new long[]{2,3,7},(await s.ReadFilteredPageAsync(new(ChangedColumn:"txt"))).Rows.Select(r=>(long)r.Key).ToArray());
            Assert.AreEqual(0L,(await s.SummarizeAsync(new(RowChangeKind.Added,"txt"))).Total);
            Assert.AreEqual(1L,(await s.SummarizeAsync(new(TextColumn:"txt",Text:"AAA"))).Total);
            Assert.AreEqual(0L,(await s.SummarizeAsync(new(TextColumn:"txt",Text:"AaA"))).Total);
            Assert.AreEqual(2L,(await s.SummarizeAsync(new(TextColumn:"txt",Text:"needle"))).Total); // Before and after, without double counting.
            var literal=await s.ReadFilteredPageAsync(new(TextColumn:"txt",Text:"%_';--"));
            Assert.HasCount(1,literal.Rows); Assert.AreEqual(7L,literal.Rows[0].Key);
            Assert.AreEqual(0L,(await s.SummarizeAsync(new(TextColumn:"txt",Text:"' OR true --"))).Total);
            Assert.AreEqual(s.Summary,await s.SummarizeAsync(new())); // Empty text means no search, not a NULL filter.
        }
        CollectionAssert.AreEqual(before,f.Hash()); Assert.HasCount(1,Directory.GetFiles(f.Root));
    }

    [TestMethod]
    public async Task ChangedColumnUsesExactBlobDecimalAndTimestampValuesRegardlessOfPhysicalOrder()
    {
        using var f=new Fixture("CREATE TABLE a(id BIGINT,blob BLOB,n DECIMAL(18,2),z TIMESTAMPTZ); INSERT INTO a VALUES(1,from_hex('00FF'),0.10,TIMESTAMPTZ '2026-01-01 00:00:00+00'),(2,NULL,NULL,NULL); CREATE TABLE b AS SELECT z,n,blob,id FROM a; UPDATE b SET z=TIMESTAMPTZ '2026-01-01 01:00:00+01' WHERE id=1; UPDATE b SET blob=from_hex('0001') WHERE id=1; UPDATE b SET n=0.10 WHERE id=2;");
        var (a,b)=await f.Schemas(); await using var s=await RowDiffSession.CreateAsync(a,b,new("id","id"));
        Assert.AreEqual(0L,(await s.SummarizeAsync(new(ChangedColumn:"z"))).Total);
        Assert.AreEqual(1L,(await s.SummarizeAsync(new(ChangedColumn:"blob"))).Total);
        Assert.AreEqual(2L,(await s.ReadFilteredPageAsync(new(ChangedColumn:"n"))).Rows.Single().Key);
    }

    [TestMethod]
    public async Task RejectsUnknownColumnsCategoriesUnboundedSearchAndMismatchedCursors()
    {
        using var f=Fixture.Numbered(125); var (a,b)=await f.Schemas();
        await using var s=await RowDiffSession.CreateAsync(a,b,new("id","id"));
        foreach(var filter in new[]{new DiffFilter((RowChangeKind)99),new(ChangedColumn:"id"),new(ChangedColumn:"txt; DROP TABLE diff_rows"),new(TextColumn:"n",Text:"1"),new(Text:"x"),new(TextColumn:"txt",Text:new string('x',257))})
            await Assert.ThrowsExactlyAsync<ArgumentException>(()=>s.SummarizeAsync(filter));
        var filtered=new DiffFilter(TextColumn:"txt",Text:"needle");
        var page=await s.ReadFilteredPageAsync(filtered,size:1); Assert.IsNotNull(page.Next);
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>s.ReadFilteredPageAsync(new(),page.Next));
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>s.ReadFilteredPageAsync(filtered,new(Guid.NewGuid(),0,filtered)));
        await Assert.ThrowsExactlyAsync<ArgumentOutOfRangeException>(()=>s.ReadFilteredPageAsync(filtered,size:101));
        await Assert.ThrowsAsync<OperationCanceledException>(()=>s.SummarizeAsync(filtered,new(true)));
        Assert.AreEqual(125L,(await s.SummarizeAsync(new())).Total);
    }

    [TestMethod]
    public async Task TextKeyMappingAndQuotedColumnNamesNeverBecomeSql()
    {
        using var f=new Fixture("CREATE TABLE a(id VARCHAR,\"c\"\";--\" VARCHAR); INSERT INTO a VALUES('a','old'),('A','old'); CREATE TABLE b(key VARCHAR,\"c\"\";--\" VARCHAR); INSERT INTO b VALUES('a','new'),('A','new');");
        var (a,b)=await f.Schemas(); await using var s=await RowDiffSession.CreateAsync(a,b,new("id","key"));
        var filter=new DiffFilter(ChangedColumn:"c\";--",TextColumn:"id",Text:"A");
        Assert.AreEqual(1L,(await s.SummarizeAsync(filter)).Total);
        Assert.AreEqual("A",(await s.ReadFilteredPageAsync(filter)).Rows.Single().Key);
    }

    [TestMethod]
    public async Task ViewmodelFiltersNavigateSparsePositionsAndKeepPriorViewOnCancelOrRejection()
    {
        using var f=Fixture.Numbered(250); var (a,b)=await f.Schemas();
        await using var model=new DiffReviewViewModel(); await model.StartAsync(a,b,new("id","id"));
        model.TextColumn=model.TextColumns.Single(c=>c.Name=="txt"); model.SearchText="needle";
        StringAssert.Contains(model.FilterDescription,"pendientes"); Assert.AreEqual(250L,model.FilteredSummary!.Total);
        await model.ApplyFilterAsync(); Assert.AreEqual(84L,model.FilteredSummary!.Total); Assert.HasCount(50,model.Rows);
        Assert.IsFalse(model.CanPrevious); var first=model.Rows.Select(r=>r.Difference.Position).ToArray();
        await model.NextAsync(); Assert.HasCount(34,model.Rows); Assert.IsTrue(model.CanPrevious); Assert.IsFalse(model.CanNext);
        await model.PreviousAsync(); CollectionAssert.AreEqual(first,model.Rows.Select(r=>r.Difference.Position).ToArray()); Assert.IsFalse(model.CanPrevious);
        var cancel=true;
        model.PropertyChanged+=(_,e)=> {if(cancel && e.PropertyName==nameof(model.Status) && model.Status.StartsWith("Aplicando",StringComparison.Ordinal)){cancel=false;model.Cancel();}};
        model.SearchText="no match"; await model.ApplyFilterAsync(); StringAssert.Contains(model.Status,"cancelado");
        Assert.AreEqual(84L,model.FilteredSummary!.Total); CollectionAssert.AreEqual(first,model.Rows.Select(r=>r.Difference.Position).ToArray());
        model.SearchText=new string('x',257); await model.ApplyFilterAsync(); StringAssert.Contains(model.Status,"rechazado"); Assert.HasCount(50,model.Rows);
        model.SearchText="no match"; await model.ApplyFilterAsync(); Assert.HasCount(0,model.Rows); Assert.AreEqual(0L,model.FilteredSummary!.Total); Assert.AreEqual("Sin coincidencias del filtro",model.PageLabel);
        Assert.AreEqual(250L,model.Summary!.Total);
        model.ExportPath=Path.Combine(f.Root,"all.json"); await model.ExportAsync();
        using(var json=JsonDocument.Parse(await File.ReadAllTextAsync(model.ExportPath))) Assert.AreEqual(250,json.RootElement.GetProperty("rows").GetArrayLength());
        await model.ResetFilterAsync(); Assert.AreEqual(250L,model.FilteredSummary!.Total); Assert.HasCount(50,model.Rows);
        model.Invalidate(); Assert.IsNull(model.FilteredSummary); Assert.IsFalse(model.CanFilter);
    }

    [TestMethod]
    public async Task MillionRowFilteredSnapshotPagesMatchReferenceWithMeasuredLatency()
    {
        const int rows=1_000_000;
        using var f=new Fixture($"CREATE TABLE a AS SELECT i::BIGINT id,'old'::VARCHAR txt,0::BIGINT n FROM range({rows}) t(i); CREATE TABLE b AS SELECT i::BIGINT id,CASE WHEN i%997=0 THEN 'needle' ELSE 'changed' END txt,CASE WHEN i%3=0 THEN 1 ELSE 0 END::BIGINT n FROM range({rows}) t(i);");
        var (a,b)=await f.Schemas(); var hash=f.Hash();
        await using var s=await RowDiffSession.CreateAsync(a,b,new("id","id"));
        var filter=new DiffFilter(RowChangeKind.Modified,"n","txt","needle");
        using var process=Process.GetCurrentProcess(); long resident=0,privateBytes=0,managed=0;
        void Sample(){process.Refresh();resident=Math.Max(resident,process.WorkingSet64);privateBytes=Math.Max(privateBytes,process.PrivateMemorySize64);managed=Math.Max(managed,GC.GetTotalMemory(false));}
        Sample(); var baseline=resident;
        using var timer=new Timer(_=> {lock(process)Sample();},null,0,20);
        var watch=Stopwatch.StartNew(); var summary=await s.SummarizeAsync(filter); watch.Stop(); var summaryMs=watch.Elapsed.TotalMilliseconds;
        var keys=new List<long>(); var pageTimes=new List<double>(); DiffCursor? cursor=null; DiffPage page;
        do {watch.Restart();page=await s.ReadFilteredPageAsync(filter,cursor,50);watch.Stop();pageTimes.Add(watch.Elapsed.TotalMilliseconds);Assert.IsTrue(page.Rows.Count<=50);keys.AddRange(page.Rows.Select(r=>(long)r.Key));cursor=page.Next;} while(cursor!=null);
        CollectionAssert.AreEqual(Enumerable.Range(0,rows).Where(i=>i%2991==0).Select(i=>(long)i).ToArray(),keys.ToArray());
        Assert.AreEqual((long)keys.Count,summary.Total);
        var previous=await s.ReadPreviousFilteredPageAsync(filter,new(s.Id,page.Rows[0].Position,filter),50);
        CollectionAssert.AreEqual(keys.Skip(keys.Count-page.Rows.Count-50).Take(50).ToArray(),previous.Rows.Select(r=>(long)r.Key).ToArray());
        lock(process)Sample(); await timer.DisposeAsync(); CollectionAssert.AreEqual(hash,f.Hash());
        TestContext.WriteLine(JsonSerializer.Serialize(new{filterRowsPerTable=rows,inputBytes=new FileInfo(f.Path).Length,filteredRows=summary.Total,summaryMs,pageCount=pageTimes.Count,pageMilliseconds=pageTimes,retainedRows=50,baselineResidentBytes=baseline,sampledResidentBytes=resident,sampledPrivateBytes=privateBytes,sampledManagedBytes=managed,samplePeriodMs=20,logicalProcessors=Environment.ProcessorCount,availableMemoryBytes=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,runtime=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,os=Environment.OSVersion.ToString(),inputUnchanged=true,limitation="One testhost run, warm snapshot; process includes fixture generation/other tests; sampling may miss peaks; no Avalonia rendering or extrapolation"}));
    }

    private sealed class Fixture : IDisposable
    {
        public string Root {get;}=Directory.CreateTempSubdirectory("data-diff-filter-").FullName;
        public string Path=>System.IO.Path.Combine(Root,"synthetic.duckdb");
        public Fixture(string sql){using var db=new DuckDBConnection(new DuckDBConnectionStringBuilder{DataSource=Path}.ConnectionString);db.Open();using var cmd=db.CreateCommand();cmd.CommandText=sql;cmd.ExecuteNonQuery();}
        public static Fixture Numbered(int rows)=>new($"CREATE TABLE a AS SELECT i::BIGINT id,'old'::VARCHAR txt,0::BIGINT n FROM range({rows}) t(i); CREATE TABLE b AS SELECT i::BIGINT id,CASE WHEN i%3=0 THEN 'needle' ELSE 'changed' END txt,1::BIGINT n FROM range({rows}) t(i);");
        public byte[] Hash(){using var file=File.OpenRead(Path);return SHA256.HashData(file);}
        public async Task<(DatasetSchema,DatasetSchema)> Schemas(){var reader=new SchemaComparisonService();return(await reader.ReadSchemaAsync(new(Path,new("main","a"))),await reader.ReadSchemaAsync(new(Path,new("main","b"))));}
        public void Dispose(){foreach(var file in Directory.GetFiles(Root))File.Delete(file);Directory.Delete(Root);}
    }
}
