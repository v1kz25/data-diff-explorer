using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using DataDiffExplorer.Core;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class LocalSafetyAuditTests
{
    private static string Extension=>Path.Combine(AppContext.BaseDirectory,"../../../../..",".tools","reader-extensions",SqliteExtension.RelativePath);

    [TestMethod]
    [DataRow("//example.invalid/share/missing.duckdb")]
    [DataRow(@"\\?\C:\missing.duckdb")]
    [DataRow(@"\\.\PhysicalDrive0")]
    [DataRow(@"C:\missing.duckdb:stream")]
    public void CanonicalRemoteDeviceAndAlternateStreamPathsAreRejected(string path)
        =>Assert.ThrowsExactly<ArgumentException>(()=>LocalDuckDbReader.ValidatePath(path));

    [TestMethod]
    public void MissingDirectoryProducesMissingDirectoryErrorWithoutCreatingAnything()
    {
        var root=Directory.CreateTempSubdirectory("data-diff-missing-parent-").FullName;
        try { var path=Path.Combine(root,"missing","data.duckdb"); Assert.ThrowsExactly<DirectoryNotFoundException>(()=>LocalDuckDbReader.ValidatePath(path)); Assert.HasCount(0,Directory.GetFileSystemEntries(root)); }
        finally {Directory.Delete(root);}
    }

    [TestMethod]
    public async Task JunctionIsRejectedForInputAndOutputWithoutChangingItsTarget()
    {
        var root=Directory.CreateTempSubdirectory("data-diff-junction-").FullName;
        var target=Directory.CreateDirectory(Path.Combine(root,"target")).FullName; var link=Path.Combine(root,"link");
        var file=Path.Combine(target,"sentinel.duckdb"); await File.WriteAllTextAsync(file,"synthetic sentinel"); var before=await File.ReadAllBytesAsync(file);
        try
        {
            var start=new ProcessStartInfo("cmd.exe") {UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true};
            // Fixed shell operation, quoted fixture-owned paths, no deletion or privilege/configuration change.
            start.Arguments=$"/c mklink /J \"{link}\" \"{target}\"";
            using var p=Process.Start(start) ?? throw new IOException("Could not prepare fixture junction");
            await p.WaitForExitAsync(); if(p.ExitCode!=0)throw new IOException("NTFS junction fixture unavailable; no skipped safety assertion");
            Assert.IsNotNull(new DirectoryInfo(link).LinkTarget);
            using(var locked=new FileStream(file,FileMode.Open,FileAccess.Read,FileShare.None))
                Assert.ThrowsExactly<ArgumentException>(()=>LocalDuckDbReader.ValidatePath(Path.Combine(link,"sentinel.duckdb")));
            Assert.ThrowsExactly<ArgumentException>(()=>LocalJsonPath.NewFile(Path.Combine(link,"output.json")));
            CollectionAssert.AreEqual(before,await File.ReadAllBytesAsync(file)); Assert.HasCount(1,Directory.GetFiles(target));
        }
        finally
        {
            if(Directory.Exists(link)) {if(new DirectoryInfo(link).LinkTarget==null)throw new IOException("Fixture link was replaced; refuse cleanup"); Directory.Delete(link);}
            File.Delete(file); Directory.Delete(target); Directory.Delete(root);
        }
    }

    [TestMethod]
    [DataRow(DatasetFormat.DuckDb)]
    [DataRow(DatasetFormat.Sqlite)]
    public void ActualFormatSessionRejectsWritesExternalCopyAndConfigurationChanges(DatasetFormat format)
    {
        using var f=new Fixture(); var source=f.Source(format); var before=f.Hashes();
        using(var session=new SourceReadSession(source,Extension))
        {
            using var check=session.Connection.CreateCommand(); check.CommandText="SELECT readonly FROM duckdb_databases() WHERE database_name='input'"; Assert.AreEqual(true,check.ExecuteScalar());
            check.CommandText="SELECT current_setting('lock_configuration')"; Assert.AreEqual(true,check.ExecuteScalar());
            foreach(var sql in new[]{"INSERT INTO input.data VALUES(2,'write')","CREATE TABLE input.forbidden(id BIGINT)","SET memory_limit='1TB'",$"COPY input.data TO '{Path.Combine(f.Root,"forbidden.csv").Replace("'","''",StringComparison.Ordinal)}' (HEADER)"})
            {using var command=session.Connection.CreateCommand();command.CommandText=sql;Assert.ThrowsExactly<DuckDBException>(()=>command.ExecuteNonQuery());}
            Assert.ThrowsExactly<IOException>(()=>{using var writer=new FileStream(source.Path,FileMode.Open,FileAccess.Write,FileShare.ReadWrite);});
        }
        CollectionAssert.AreEqual(before,f.Hashes()); Assert.IsFalse(File.Exists(Path.Combine(f.Root,"forbidden.csv"))); Assert.HasCount(2,Directory.GetFiles(f.Root));
    }

    [TestMethod]
    public async Task CsvFormulaCandidatesStayLiteralAndNullMarkersStayDistinct()
    {
        using var f=new Fixture(); var path=Path.Combine(f.Root,"formula.csv");
        await File.WriteAllTextAsync(path,"id,txt\n1,=1+1\n2,+SUM(A1:A2)\n3,-1+2\n4,@SUM(1)\n5,\\N\n6,\"\"\n7,\"\\N\"\n",new UTF8Encoding(false));
        var source=new DatasetReference(path,new("file","data")){Format=DatasetFormat.Csv,Csv=new(Columns:[new("id","BIGINT"),new("txt","VARCHAR")])};
        var before=f.Hashes(); var reader=new LocalSourceReader(Extension); var schema=await reader.DescribeAsync(source); var rows=await reader.SampleAsync(source);
        CollectionAssert.AreEqual(new[]{"=1+1","+SUM(A1:A2)","-1+2","@SUM(1)"},rows.Take(4).Select(r=>(string)r["txt"]!).ToArray());
        Assert.IsNull(rows[4]["txt"]); Assert.AreEqual("",rows[5]["txt"]); Assert.AreEqual("\\N",rows[6]["txt"]);
        Assert.IsTrue((await reader.CheckKeyAsync(schema,"id")).IsValid); CollectionAssert.AreEqual(before,f.Hashes());
    }

    [TestMethod]
    public async Task ViewsAreNotExecutedAndFormulaTextRemainsInertData()
    {
        using var f=new Fixture(); var csv=Path.Combine(f.Root,"outside.csv"); await File.WriteAllTextAsync(csv,"secret\nSYNTHETIC_SENTINEL\n",new UTF8Encoding(false));
        using(var db=new DuckDBConnection(new DuckDBConnectionStringBuilder{DataSource=f.Source(DatasetFormat.DuckDb).Path}.ConnectionString))
        {db.Open();using var c=db.CreateCommand();c.CommandText=$"CREATE VIEW forbidden_view AS SELECT * FROM read_csv('{csv.Replace("'","''",StringComparison.Ordinal)}',header=true)";c.ExecuteNonQuery();}
        var before=f.Hashes(); var reader=new LocalSourceReader(Extension);
        using(var locked=new FileStream(csv,FileMode.Open,FileAccess.Read,FileShare.None))
        {
            Assert.HasCount(1,(await reader.CatalogAsync(f.Source(DatasetFormat.DuckDb))).Tables);
            await Assert.ThrowsExactlyAsync<ArgumentException>(()=>reader.DescribeAsync(f.Source(DatasetFormat.DuckDb) with{Table=new("main","forbidden_view")}));
        }
        var sample=await reader.SampleAsync(f.Source(DatasetFormat.DuckDb)); Assert.AreEqual("=1+1",sample.Single()["txt"]);
        CollectionAssert.AreEqual(before,f.Hashes());
    }

    private sealed class Fixture : IDisposable
    {
        public string Root {get;}=Directory.CreateTempSubdirectory("data-diff-safety-").FullName;
        public DatasetReference Source(DatasetFormat format)=>new(Path.Combine(Root,format==DatasetFormat.Sqlite ? "a.sqlite" : "a.duckdb"),new("main","data")){Format=format};
        public Fixture()
        {
            using var db=new DuckDBConnection("DataSource=:memory:;autoinstall_known_extensions=false;autoload_known_extensions=false");db.Open();using var c=db.CreateCommand();
            c.CommandText="LOAD '"+SqliteExtension.Validate(Extension).Replace("'","''",StringComparison.Ordinal)+"'; CREATE TABLE data(id BIGINT,txt VARCHAR); INSERT INTO data VALUES(1,'=1+1');";c.ExecuteNonQuery();
            foreach(var format in new[]{DatasetFormat.DuckDb,DatasetFormat.Sqlite}){c.CommandText="ATTACH '"+Source(format).Path.Replace("'","''",StringComparison.Ordinal)+"' AS dest"+(format==DatasetFormat.Sqlite ? "(TYPE SQLITE)" : "")+"; CREATE TABLE dest.data AS SELECT * FROM data; DETACH dest;";c.ExecuteNonQuery();}
        }
        public string[] Hashes()=>Directory.GetFiles(Root).Order().Select(p=>{using var f=File.OpenRead(p);return Path.GetFileName(p)+":"+Convert.ToHexString(SHA256.HashData(f));}).ToArray();
        public void Dispose(){foreach(var f in Directory.GetFiles(Root))File.Delete(f);Directory.Delete(Root);}
    }
}
