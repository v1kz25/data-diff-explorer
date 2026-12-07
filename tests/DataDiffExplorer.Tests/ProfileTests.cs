using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class ProfileTests
{
    [TestMethod]
    public async Task RelativeRoundTripKeepsOnlyConfigurationAndReexecutesReadonlyInputs()
    {
        using var fixture=new Fixture(); var before=fixture.InputHashes();
        foreach(var path in fixture.Inputs)File.SetAttributes(path,File.GetAttributes(path)|FileAttributes.ReadOnly);
        var saved=await fixture.Save("profile.json");
        StringAssert.Contains(saved.Profile.Engine,"v1.5.6/");
        using var json=JsonDocument.Parse(await File.ReadAllTextAsync(saved.Location));
        CollectionAssert.AreEquivalent(new[]{"version","policy","engine","left","right"},json.RootElement.EnumerateObject().Select(p=>p.Name).ToArray());
        var text=await File.ReadAllTextAsync(saved.Location);
        Assert.IsFalse(text.Contains(Fixture.Sentinel,StringComparison.Ordinal)); Assert.IsFalse(text.Contains("SELECT ",StringComparison.Ordinal));
        Assert.IsTrue(json.RootElement.GetProperty("left").GetProperty("relative").GetBoolean());
        Assert.IsFalse(Path.IsPathFullyQualified(json.RootElement.GetProperty("left").GetProperty("path").GetString()!));
        var loaded=await ComparisonProfiles.LoadAsync(saved.Location);
        Assert.AreEqual(fixture.A,loaded.LeftPath); Assert.AreEqual(fixture.B,loaded.RightPath);
        await using(var prepared=await ComparisonProfiles.PrepareAsync(loaded))
        {
            Assert.IsFalse(prepared.LeftChanged); Assert.IsFalse(prepared.RightChanged);
            Assert.ThrowsExactly<UnauthorizedAccessException>(()=> {using var writer=new FileStream(fixture.A,FileMode.Open,FileAccess.Write,FileShare.ReadWrite);});
            await using var result=await RowDiffSession.CreateAsync(prepared.Left,prepared.Right,prepared.Keys);
            Assert.AreEqual(new DiffSummary(1,1,1),result.Summary);
        }
        CollectionAssert.AreEqual(before,fixture.InputHashes());
        Assert.HasCount(1,Directory.GetFiles(fixture.Profiles));
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public async Task RelativeProfilesRelocateWhileAbsoluteProfilesKeepTheirExplicitPaths(bool relative)
    {
        using var original=new Fixture(); using var copy=new Fixture();
        var saved=await original.Save("portable.json",relative);
        File.Copy(original.A,copy.A,overwrite:true); File.Copy(original.B,copy.B,overwrite:true);
        var moved=Path.Combine(copy.Profiles,"moved.json"); File.Copy(saved.Location,moved);
        var loaded=await ComparisonProfiles.LoadAsync(moved);
        Assert.AreEqual(relative ? copy.A : original.A,loaded.LeftPath);
        await using var prepared=await ComparisonProfiles.PrepareAsync(loaded);
        Assert.IsFalse(prepared.LeftChanged); Assert.IsFalse(prepared.RightChanged);
        await using var result=await RowDiffSession.CreateAsync(prepared.Left,prepared.Right,prepared.Keys);
        Assert.AreEqual(new DiffSummary(1,1,1),result.Summary);
    }

    [TestMethod]
    public async Task LoadingDoesNotOpenSourcesAndMissingSourceNeverGetsCreated()
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("profile.json");
        using(var exclusive=new FileStream(fixture.A,FileMode.Open,FileAccess.Read,FileShare.None))
            Assert.AreEqual(fixture.A,(await ComparisonProfiles.LoadAsync(saved.Location)).LeftPath);
        File.Delete(fixture.B);
        var loaded=await ComparisonProfiles.LoadAsync(saved.Location);
        await Assert.ThrowsAsync<IOException>(()=>ComparisonProfiles.PrepareAsync(loaded));
        Assert.IsFalse(File.Exists(fixture.B)); Assert.HasCount(1,Directory.GetFiles(fixture.Profiles));
    }

    [TestMethod]
    public async Task ChangedContentRequiresChoiceAndNeverRewritesBaselineEvidence()
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("profile.json"); var metadata=await File.ReadAllBytesAsync(saved.Location);
        fixture.Execute(fixture.B,"UPDATE data SET txt='changed-again' WHERE id=2");
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>ComparisonProfiles.PrepareAsync(saved));
        await using(var prepared=await ComparisonProfiles.PrepareAsync(saved,acceptChangedFiles:true))
        {
            Assert.IsFalse(prepared.LeftChanged); Assert.IsTrue(prepared.RightChanged);
            Assert.ThrowsExactly<IOException>(()=> {using var writer=new FileStream(fixture.B,FileMode.Open,FileAccess.Write,FileShare.ReadWrite);});
            Assert.AreNotEqual(saved.Profile.Right.Evidence.Sha256,prepared.RightEvidence.Sha256);
            await using var result=await RowDiffSession.CreateAsync(prepared.Left,prepared.Right,prepared.Keys);
            Assert.AreEqual("changed-again",(await result.ReadPageAsync()).Rows.Single(r=>Equals(r.Key,2L)).After!["txt"]);
        }
        CollectionAssert.AreEqual(metadata,await File.ReadAllBytesAsync(saved.Location));
    }

    [TestMethod]
    [DataRow(false)]
    [DataRow(true)]
    public async Task AcceptingChangedFilesDoesNotBypassSchemaOrKeyValidation(bool changeSchema)
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("profile.json");
        fixture.Execute(fixture.B,changeSchema ? "ALTER TABLE data ADD COLUMN extra BIGINT" : "UPDATE data SET id=1 WHERE id=2");
        if(changeSchema)await Assert.ThrowsExactlyAsync<ArgumentException>(()=>ComparisonProfiles.PrepareAsync(saved,true));
        else await Assert.ThrowsExactlyAsync<AmbiguousKeyException>(()=>ComparisonProfiles.PrepareAsync(saved,true));
        using var exclusive=new FileStream(fixture.B,FileMode.Open,FileAccess.Read,FileShare.None); // Rejection released its leases.
    }

    [TestMethod]
    [DataRow(0)]
    [DataRow(2)]
    public async Task UnknownVersionsAreRejectedWithoutInventingOrWritingAMigration(int version)
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("base.json"); var node=JsonNode.Parse(await File.ReadAllTextAsync(saved.Location))!;
        node["version"]=version; var path=Path.Combine(fixture.Profiles,"foreign.json"); await File.WriteAllTextAsync(path,node.ToJsonString());
        var before=await File.ReadAllBytesAsync(path);
        await Assert.ThrowsExactlyAsync<NotSupportedException>(()=>ComparisonProfiles.LoadAsync(path));
        CollectionAssert.AreEqual(before,await File.ReadAllBytesAsync(path));
    }

    [TestMethod]
    public async Task SemanticOrEngineChangesCannotBeAcceptedAsChangedData()
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("base.json"); var node=JsonNode.Parse(await File.ReadAllTextAsync(saved.Location))!;
        node["policy"]="foreign-policy"; var path=Path.Combine(fixture.Profiles,"foreign.json"); await File.WriteAllTextAsync(path,node.ToJsonString());
        await Assert.ThrowsExactlyAsync<NotSupportedException>(()=>ComparisonProfiles.LoadAsync(path));
        node["policy"]=ComparisonProfiles.Policy; node["engine"]="foreign-engine"; await File.WriteAllTextAsync(path,node.ToJsonString());
        var loaded=await ComparisonProfiles.LoadAsync(path); // Configuration can be inspected without opening sources.
        await Assert.ThrowsExactlyAsync<NotSupportedException>(()=>ComparisonProfiles.PrepareAsync(loaded,true));
    }

    [TestMethod]
    [DataRow(@"\\example.invalid\share\input.duckdb")]
    [DataRow("https://example.invalid/input.duckdb")]
    [DataRow(@"\\.\PhysicalDrive0")]
    public async Task RemoteOrDevicePathsAreRejectedFromMetadataBeforeOpeningAnything(string sourcePath)
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("base.json"); var node=JsonNode.Parse(await File.ReadAllTextAsync(saved.Location))!;
        node["left"]!["path"]=sourcePath; node["left"]!["relative"]=false;
        var path=Path.Combine(fixture.Profiles,"unsafe.json"); await File.WriteAllTextAsync(path,node.ToJsonString());
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>ComparisonProfiles.LoadAsync(path));
    }

    [TestMethod]
    public async Task AmbiguousDuplicateUnknownAndOversizedJsonAreRejected()
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("base.json"); var text=await File.ReadAllTextAsync(saved.Location);
        var path=Path.Combine(fixture.Profiles,"invalid.json");
        await File.WriteAllTextAsync(path,text.Replace("\"version\": 1","\"version\": 1, \"version\": 1",StringComparison.Ordinal));
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>ComparisonProfiles.LoadAsync(path));
        var node=JsonNode.Parse(text)!; node["credentials"]="SYNTHETIC_UNNECESSARY_FIELD"; await File.WriteAllTextAsync(path,node.ToJsonString());
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>ComparisonProfiles.LoadAsync(path));
        await File.WriteAllBytesAsync(path,new byte[ComparisonProfiles.MaxBytes+1]);
        await Assert.ThrowsExactlyAsync<NotSupportedException>(()=>ComparisonProfiles.LoadAsync(path));
    }

    [TestMethod]
    public async Task NoOverwriteCancellationAndSameFileTablesPreserveInputsAndProfile()
    {
        using var fixture=new Fixture(); var saved=await fixture.Save("profile.json"); var before=await File.ReadAllBytesAsync(saved.Location);
        await Assert.ThrowsExactlyAsync<ArgumentException>(()=>fixture.Save("profile.json"));
        using var cancel=new CancellationTokenSource(); cancel.Cancel();
        var schemas=await fixture.Schemas(); var destination=Path.Combine(fixture.Profiles,"cancel.json");
        await Assert.ThrowsAsync<OperationCanceledException>(()=>ComparisonProfiles.SaveAsync(schemas.A,schemas.B,new("id","id"),destination,token:cancel.Token));
        await Assert.ThrowsAsync<OperationCanceledException>(()=>ComparisonProfiles.LoadAsync(saved.Location,cancel.Token));
        Assert.IsFalse(File.Exists(destination)); CollectionAssert.AreEqual(before,await File.ReadAllBytesAsync(saved.Location));
        fixture.Execute(fixture.A,"CREATE TABLE other AS SELECT * FROM data; UPDATE other SET txt='other' WHERE id=2;");
        var a=await new SchemaComparisonService().ReadSchemaAsync(new(fixture.A,new("main","data")));
        var b=await new SchemaComparisonService().ReadSchemaAsync(new(fixture.A,new("main","other")));
        var same=await ComparisonProfiles.SaveAsync(a,b,new("id","id"),Path.Combine(fixture.Profiles,"same.json"));
        await using var prepared=await ComparisonProfiles.PrepareAsync(same);
        await using var result=await RowDiffSession.CreateAsync(prepared.Left,prepared.Right,prepared.Keys);
        Assert.AreEqual(new DiffSummary(0,0,1),result.Summary);
    }

    [TestMethod]
    public async Task ViewmodelLoadIsExplicitAndRunRestoresSourcesAndShowsChangedEvidence()
    {
        using var fixture=new Fixture(); var model=new MainWindowViewModel(new LocalSourceReader());
        try
        {
            foreach(var pair in new[]{(Side:model.Left,Path:fixture.A),(Side:model.Right,Path:fixture.B)})
            { pair.Side.PathText=pair.Path; await pair.Side.LoadAsync(); await pair.Side.SelectTableAsync(new("main","data")); pair.Side.SelectedKey=pair.Side.Columns.Single(c=>c.Name=="id"); }
            await model.ValidateAsync(); model.Profiles.PathText=Path.Combine(fixture.Profiles,"ui.json");
            Assert.IsTrue(model.Profiles.CanSave); await model.Profiles.SaveAsync(); Assert.IsTrue(model.Profiles.CanRun);
            model.Left.PathText=""; model.Right.PathText="";
            await model.Profiles.LoadAsync(); Assert.IsNull(model.Left.CurrentSchema); Assert.IsNull(model.Right.CurrentSchema);
            await model.Profiles.RunAsync(); Assert.AreEqual(new DiffSummary(1,1,1),model.Review.Summary);
            Assert.AreEqual(fixture.A,model.Left.PathText); Assert.AreEqual("id",model.Left.SelectedKey!.Name);
            StringAssert.Contains(model.Review.ExecutionContext,"SHA256 y tamaños coinciden");
            fixture.Execute(fixture.B,"UPDATE data SET txt='ui-change' WHERE id=2");
            await model.Profiles.RunAsync(); Assert.IsNull(model.Review.Summary); StringAssert.Contains(model.Profiles.Status,"hash/tamaño");
            model.Profiles.AcceptChangedFiles=true; await model.Profiles.RunAsync();
            Assert.AreEqual(new DiffSummary(1,1,1),model.Review.Summary); Assert.IsFalse(model.Profiles.AcceptChangedFiles);
            StringAssert.Contains(model.Review.ExecutionContext,"aceptados explícitamente");
            model.Left.PathText=""; Assert.IsNull(model.Review.Summary); Assert.AreEqual("",model.Review.ExecutionContext);
        }
        finally { Assert.IsTrue(await model.TryCloseAsync()); }
    }

    private sealed class Fixture : IDisposable
    {
        public const string Sentinel="ROW_CONTENT_MUST_NOT_BE_IN_PROFILE_7846";
        public string Root { get; }=Directory.CreateTempSubdirectory("data-diff-profile-").FullName;
        public string A=>Path.Combine(Root,"a ' síntesis.duckdb");
        public string B=>Path.Combine(Root,"b ' síntesis.duckdb");
        public string Profiles=>Directory.CreateDirectory(Path.Combine(Root,"profiles")).FullName;
        public string[] Inputs=>[A,B];
        public Fixture()
        {
            Execute(A,$"CREATE TABLE data(id BIGINT,txt VARCHAR); INSERT INTO data VALUES(1,'same'),(2,'{Sentinel}'),(3,'removed');");
            Execute(B,"CREATE TABLE data(id BIGINT,txt VARCHAR); INSERT INTO data VALUES(1,'same'),(2,'changed'),(4,'added');");
        }
        public void Execute(string path,string sql)
        {
            using var db=new DuckDBConnection(new DuckDBConnectionStringBuilder{DataSource=path}.ConnectionString); db.Open();
            using var cmd=db.CreateCommand(); cmd.CommandText=sql; cmd.ExecuteNonQuery();
        }
        public async Task<(DatasetSchema A,DatasetSchema B)> Schemas()
        { var reader=new SchemaComparisonService(); return(await reader.ReadSchemaAsync(new(A,new("main","data"))),await reader.ReadSchemaAsync(new(B,new("main","data")))); }
        public async Task<LoadedComparisonProfile> Save(string name,bool relative=true)
        { var (a,b)=await Schemas(); return await ComparisonProfiles.SaveAsync(a,b,new("id","id"),Path.Combine(Profiles,name),relative); }
        public string[] InputHashes()=>Inputs.Where(File.Exists).Select(p=> {using var file=File.OpenRead(p);return Convert.ToHexString(SHA256.HashData(file));}).ToArray();
        public void Dispose()
        {
            foreach(var file in Directory.GetFiles(Root)) {File.SetAttributes(file,FileAttributes.Normal);File.Delete(file);}
            if(Directory.Exists(Path.Combine(Root,"profiles"))) {foreach(var file in Directory.GetFiles(Profiles))File.Delete(file);Directory.Delete(Profiles);}
            Directory.Delete(Root);
        }
    }
}
