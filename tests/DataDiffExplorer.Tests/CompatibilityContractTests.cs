using System.Security.Cryptography;
using System.Text.Json;
using DataDiffExplorer.Core;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class CompatibilityContractTests
{
    [TestMethod]
    [DataRow("0.1.0")]
    [DataRow("0.2.0")]
    public async Task PreviouslyPublishedReportPayloadAndTypesRemainCompatible(string version)
    {
        using var f=new Fixture("CREATE TABLE a(id BIGINT,txt VARCHAR,n DOUBLE); INSERT INTO a VALUES(1,NULL,'NaN'),(2,'café \"x\"'||chr(10)||'=1+1','Infinity'); CREATE TABLE b(txt VARCHAR,n DOUBLE,id BIGINT); INSERT INTO b VALUES('','NaN',1),('雪🚀','-Infinity',3);");
        var (a,b)=await f.Schemas(); var before=f.Hash();
        await using var result=await RowDiffSession.CreateAsync(a,b,new("id","id"));
        var output=Path.Combine(f.Root,"new.json"); await LocalReportExporter.ExportAsync(result,output);
        using var actual=JsonDocument.Parse(await File.ReadAllTextAsync(output));
        using var old=JsonDocument.Parse(await File.ReadAllTextAsync(Golden("report-"+version+".golden.json")));
        Assert.AreEqual(LocalReportExporter.Format,old.RootElement.GetProperty("reportFormat").GetString());
        Assert.AreEqual(LocalReportExporter.Format,actual.RootElement.GetProperty("reportFormat").GetString());
        foreach(var field in new[]{"left","right","columnOrderChanged","schemaChanges","summary","rows"})
            Assert.IsTrue(JsonElement.DeepEquals(old.RootElement.GetProperty(field),actual.RootElement.GetProperty(field)),version+" payload changed: "+field);
        foreach(var field in old.RootElement.GetProperty("limits").EnumerateObject())
            Assert.AreEqual(field.Value.GetInt64(),actual.RootElement.GetProperty("limits").GetProperty(field.Name).GetInt64());
        // Descriptive metadata grew in 0.2; original typed rows and existing limits remain unchanged.
        Assert.AreEqual(JsonValueKind.String,actual.RootElement.GetProperty("valueEncoding").ValueKind);
        Assert.AreEqual(JsonValueKind.String,actual.RootElement.GetProperty("policy").ValueKind);
        CollectionAssert.AreEqual(before,f.Hash());
    }

    [TestMethod]
    public async Task PublishedProfileContractLoadsWithoutOpeningMissingInputsOrRewritingEvidence()
    {
        using var f=new Fixture("CREATE TABLE a(id BIGINT); CREATE TABLE b(id BIGINT);");
        var directory=Directory.CreateDirectory(Path.Combine(f.Root,"profiles")).FullName;
        var path=Path.Combine(directory,"previous.json"); File.Copy(Golden("profile-0.2.0.golden.json"),path);
        var before=await File.ReadAllBytesAsync(path);
        var loaded=await ComparisonProfiles.LoadAsync(path);
        Assert.AreEqual(1,loaded.Profile.Version); Assert.AreEqual("typed-exact-v2",loaded.Profile.Policy);
        Assert.AreEqual("v1.5.6/069cc9f9b5;provider=1.5.6.1",loaded.Profile.Engine);
        Assert.AreEqual("id",loaded.Profile.Left.Key); Assert.AreEqual(6,loaded.Profile.Left.Columns.Count);
        Assert.AreEqual(Path.Combine(f.Root,"inputs","a.duckdb"),loaded.LeftPath);
        Assert.IsFalse(Directory.Exists(Path.Combine(f.Root,"inputs")));
        Directory.CreateDirectory(Path.Combine(f.Root,"inputs")); // Fixture preparation, never created by loading the profile.
        await Assert.ThrowsExactlyAsync<FileNotFoundException>(()=>ComparisonProfiles.PrepareAsync(loaded));
        await Assert.ThrowsExactlyAsync<FileNotFoundException>(()=>ComparisonProfiles.PrepareAsync(loaded,true));
        CollectionAssert.AreEqual(before,await File.ReadAllBytesAsync(path));
        File.Delete(path); Directory.Delete(directory); Directory.Delete(Path.Combine(f.Root,"inputs"));
    }

    [TestMethod]
    public async Task LegacySchemaKeyValidationMustUseTheSameBinaryPolicyAsRowDiff()
    {
        using var f=new Fixture("CREATE TABLE a(id VARCHAR COLLATE NOCASE); INSERT INTO a VALUES('A'),('a'); CREATE TABLE b AS SELECT * FROM a;");
        var (a,b)=await f.Schemas(); var service=new SchemaComparisonService();
        Assert.IsTrue((await service.ValidateKeysAsync(a,b,new("id","id"))).IsValid);
        await using var result=await RowDiffSession.CreateAsync(a,b,new("id","id"));
        Assert.AreEqual(0L,result.Summary.Total);
    }

    [TestMethod]
    public async Task UnknownNeverBecomesSuccessfulEmptyWhenKeysOrTypesAreAmbiguous()
    {
        using var f=new Fixture("CREATE TABLE a(id BIGINT,txt VARCHAR); INSERT INTO a VALUES(NULL,'x'),(1,'y'),(1,'z'); CREATE TABLE b AS SELECT * FROM a;");
        var (a,b)=await f.Schemas(); var before=f.Hash();
        var error=await Assert.ThrowsExactlyAsync<AmbiguousKeyException>(()=>RowDiffSession.CreateAsync(a,b,new("id","id")));
        Assert.AreEqual(1L,error.Quality.Left.MissingRows); Assert.AreEqual(1L,error.Quality.Left.DuplicateGroups);
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>RowDiffSession.CreateAsync(a with{Columns=[new("id","BIGINT",true),new("txt","STRUCT(v BIGINT)",true)]},b,new("id","id")));
        CollectionAssert.AreEqual(before,f.Hash());
    }

    private static string Golden(string name)=>Path.Combine(AppContext.BaseDirectory,"Fixtures",name);
    private sealed class Fixture : IDisposable
    {
        public string Root {get;}=Directory.CreateTempSubdirectory("data-diff-contract-").FullName;
        public string Path=>System.IO.Path.Combine(Root,"synthetic.duckdb");
        public Fixture(string sql){using var db=new DuckDBConnection(new DuckDBConnectionStringBuilder{DataSource=Path}.ConnectionString);db.Open();using var cmd=db.CreateCommand();cmd.CommandText=sql;cmd.ExecuteNonQuery();}
        public async Task<(DatasetSchema,DatasetSchema)> Schemas(){var reader=new SchemaComparisonService();return(await reader.ReadSchemaAsync(new(Path,new("main","a"))),await reader.ReadSchemaAsync(new(Path,new("main","b"))));}
        public byte[] Hash(){using var f=File.OpenRead(Path);return SHA256.HashData(f);}
        public void Dispose()
        {
            // Only these two exact fixture-owned subdirectories; no recursive computed deletion.
            foreach(var name in new[]{"profiles","inputs"}) { var dir=System.IO.Path.Combine(Root,name); if(Directory.Exists(dir)){foreach(var file in Directory.GetFiles(dir))File.Delete(file);Directory.Delete(dir);} }
            foreach(var file in Directory.GetFiles(Root))File.Delete(file);Directory.Delete(Root);
        }
    }
}
