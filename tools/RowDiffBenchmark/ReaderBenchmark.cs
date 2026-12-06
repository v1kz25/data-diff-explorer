using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DataDiffExplorer.Core;
using DuckDB.NET.Data;

internal static class ReaderBenchmark
{
    public static async Task RunAsync(string[] args)
    {
        if(args.Length!=2 || !int.TryParse(args[0],out var rows) || rows is <10000 or >1000000)
            throw new ArgumentException("Use readers <10000..1000000> <prepared-local-sqlite-extension-path>.");
        var extension=SqliteExtension.Validate(args[1]);
        var run=Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,"../../..","artifacts","readers-"+DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff")));
        var inputs=Path.Combine(run,"inputs"); Directory.CreateDirectory(inputs);
        DatasetReference Source(DatasetFormat format,string side)=>new(Path.Combine(inputs,side+"."+format.ToString().ToLowerInvariant()),
            format is DatasetFormat.Csv or DatasetFormat.Parquet ? new("file","data") : new("main","data"))
            {Format=format,Csv=format==DatasetFormat.Csv ? new(Columns:[new("id","BIGINT"),new("txt","VARCHAR"),new("n","DOUBLE")]) : null};
        // Preparation writes exclusively these new synthetic files. All timed reader operations below are separate and read-only.
        using(var db=new DuckDBConnection("DataSource=:memory:;autoinstall_known_extensions=false;autoload_known_extensions=false"))
        {
            db.Open(); using var cmd=db.CreateCommand(); cmd.CommandText="LOAD "+Lit(extension); cmd.ExecuteNonQuery();
            foreach(var side in new[]{"a","b"})
            {
                cmd.CommandText=$"CREATE OR REPLACE TABLE data AS SELECT i::BIGINT id,'{side}-'||i txt,i::DOUBLE/10 n FROM range({rows}) t(i)"; cmd.ExecuteNonQuery();
                foreach(var format in Enum.GetValues<DatasetFormat>())
                {
                    var path=Lit(Source(format,side).Path);
                    cmd.CommandText=format switch
                    {
                        DatasetFormat.DuckDb=>$"ATTACH {path} AS dest; CREATE TABLE dest.data AS SELECT * FROM data; DETACH dest;",
                        DatasetFormat.Sqlite=>$"ATTACH {path} AS dest(TYPE SQLITE); CREATE TABLE dest.data AS SELECT * FROM data; DETACH dest;",
                        DatasetFormat.Csv=>$"COPY data TO {path}(HEADER,NULL '\\N');",
                        _=>$"COPY data TO {path}(FORMAT PARQUET);"
                    }; cmd.ExecuteNonQuery();
                }
            }
        }
        var before=Snapshot(inputs); var measurements=new List<object>(); var reader=new LocalSourceReader(extension);
        foreach(var format in Enum.GetValues<DatasetFormat>())
        {
            using var process=Process.GetCurrentProcess(); long resident=0,privateBytes=0,managed=0;
            void Sample(){process.Refresh();resident=Math.Max(resident,process.WorkingSet64);privateBytes=Math.Max(privateBytes,process.PrivateMemorySize64);managed=Math.Max(managed,GC.GetTotalMemory(false));}
            Sample(); var baseline=resident; using var timer=new Timer(_=> {lock(process)Sample();},null,0,20);
            var watch=Stopwatch.StartNew(); double catalogMs=0,schemaMs=0,sampleMs=0,keyMs=0;
            foreach(var side in new[]{"a","b"})
            {
                var source=Source(format,side); File.SetAttributes(source.Path,File.GetAttributes(source.Path)|FileAttributes.ReadOnly);
                watch.Restart(); var catalog=await reader.CatalogAsync(source); catalogMs+=watch.Elapsed.TotalMilliseconds;
                watch.Restart(); var schema=await reader.DescribeAsync(source); schemaMs+=watch.Elapsed.TotalMilliseconds;
                watch.Restart(); var sample=await reader.SampleAsync(source,25); sampleMs+=watch.Elapsed.TotalMilliseconds;
                watch.Restart(); var key=await reader.CheckKeyAsync(schema,"id"); keyMs+=watch.Elapsed.TotalMilliseconds;
                if(catalog.Tables.Count!=1 || schema.Schema.Columns.Count!=3 || sample.Count!=25 || key.Rows!=rows || !key.IsValid)throw new InvalidOperationException("Reader benchmark reference mismatch");
            }
            lock(process)Sample(); await timer.DisposeAsync();
            measurements.Add(new{format=format.ToString(),files=2,rowsPerFile=rows,inputBytes=new[]{"a","b"}.Sum(side=>new FileInfo(Source(format,side).Path).Length),catalogMs,schemaMs,sampleMs,keyMs,sampleRowsPerFile=25,baselineResidentBytes=baseline,sampledResidentBytes=resident,sampledPrivateBytes=privateBytes,sampledManagedBytes=managed,samplePeriodMs=20});
        }
        var after=Snapshot(inputs); if(!before.SequenceEqual(after))throw new InvalidOperationException("Input inventory/hash changed");
        var report=new{date=DateTime.UtcNow,measurements,inputUnchanged=true,extraInputFiles=Directory.GetFiles(inputs).Length-8,
            runtime=System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,os=Environment.OSVersion.ToString(),logicalProcessors=Environment.ProcessorCount,
            availableMemoryBytes=GC.GetGCMemoryInfo().TotalAvailableMemoryBytes,
            limitation="One process/run per size, sequential formats; two-operation sums; preparation excluded, OS cache uncontrolled; process memory includes prior formats/preparation, 20ms sampling may miss peaks; schema/key/sample only, no row diff for CSV/Parquet/SQLite"};
        var json=JsonSerializer.Serialize(report,new JsonSerializerOptions{WriteIndented=true}); File.WriteAllText(Path.Combine(run,"results.json"),json);
        Console.WriteLine(json); Console.WriteLine("Results: "+Path.Combine(run,"results.json"));
    }
    private static string Lit(string value)=>"'"+value.Replace("'","''",StringComparison.Ordinal)+"'";
    private static string[] Snapshot(string directory)=>Directory.GetFiles(directory).Order().Select(p=>{using var f=File.OpenRead(p);return Path.GetFileName(p)+":"+f.Length+":"+Convert.ToHexString(SHA256.HashData(f));}).ToArray();
}
