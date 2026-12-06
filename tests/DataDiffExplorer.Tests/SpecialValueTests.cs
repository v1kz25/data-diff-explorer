using System.Security.Cryptography;
using System.Text.Json;
using DataDiffExplorer.Core;
using DataDiffExplorer.Desktop;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class SpecialValueTests
{
    private const string GoldenSql = """
        CREATE TABLE a(id BIGINT,n DOUBLE,zero DOUBLE,amount DECIMAL(28,4),raw BLOB,t TIMESTAMP,z TIMESTAMPTZ);
        INSERT INTO a VALUES
        (1,'NaN',0,0.1,'\x00\xFF',TIMESTAMP '2026-03-29 01:30:00.000001',TIMESTAMPTZ '2026-03-29 01:30:00+00'),
        (2,NULL,0,999999999999999999999999.9999,NULL,TIMESTAMP '2026-03-29 01:30:00.000001',TIMESTAMPTZ '2026-03-29 01:30:00+00'),
        (3,'Infinity',0,-0.0001,''::BLOB,TIMESTAMP '2026-03-29 01:30:00.000001',TIMESTAMPTZ '2026-03-29 01:30:00+00');
        CREATE TABLE b AS SELECT * FROM a;
        UPDATE b SET zero='-0.0',z=TIMESTAMPTZ '2026-03-29 02:30:00+01' WHERE id=1;
        UPDATE b SET n='NaN',amount=-999999999999999999999999.9999,raw=''::BLOB WHERE id=2;
        UPDATE b SET n='-Infinity',raw='\x00'::BLOB WHERE id=3;
        """;

    [TestMethod]
    public async Task SpecialValuesMatchHandCheckedGoldenAndDetachBinaryFromNativeMemory()
    {
        using var fixture = new Fixture(GoldenSql); var before = fixture.Snapshot();
        await using var result = await fixture.Result();
        Assert.AreEqual(new DiffSummary(0, 0, 2), result.Summary); // NaN, signed zero, equal instants: row 1 is unchanged.
        var first = (await result.ReadPageAsync(size: 1)).Rows.Single();
        Assert.AreEqual(2L, first.Key); Assert.IsNull(first.Before!["raw"]);
        var empty = (byte[])first.After!["raw"]!; Assert.HasCount(0, empty);
        Assert.AreEqual(TimeSpan.Zero, ((DateTimeOffset)first.After["z"]!).Offset);
        StringAssert.Contains(DifferenceRow.Format(first.After["z"]), "+00:00");
        var second = (await result.ReadPageAsync(new(result.Id, 1), 1)).Rows.Single();
        var bytes = (byte[])second.After!["raw"]!; CollectionAssert.AreEqual(new byte[] { 0 }, bytes);
        Assert.AreEqual("BLOB base64: AA==", DifferenceRow.Format(bytes));
        var output = Path.Combine(fixture.Output, "special.json"); await LocalReportExporter.ExportAsync(result, output);
        using var actual = JsonDocument.Parse(await File.ReadAllTextAsync(output));
        using var expected = JsonDocument.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "Fixtures", "special-values-v1.golden.json")));
        Assert.IsTrue(JsonElement.DeepEquals(expected.RootElement, actual.RootElement.GetProperty("rows")));
        await result.DisposeAsync(); // Returned BLOBs remain valid after advancing/closing the native reader/session.
        CollectionAssert.AreEqual(new byte[] { 0 }, bytes); Assert.HasCount(0, empty);
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    [DataRow("FLOAT")]
    [DataRow("DOUBLE")]
    public async Task FloatingPolicyDistinguishesNullNanAndInfinitiesWithoutBitEquality(string type)
    {
        using var fixture = new Fixture($"CREATE TABLE a(id BIGINT,n {type}); INSERT INTO a VALUES(1,'NaN'),(2,'Infinity'),(3,'-Infinity'),(4,'0'),(5,NULL); CREATE TABLE b AS SELECT * FROM a; UPDATE b SET n='-0.0' WHERE id=4; UPDATE b SET n='NaN' WHERE id=5;");
        await using var result = await fixture.Result();
        Assert.AreEqual(new DiffSummary(0, 0, 1), result.Summary);
        Assert.AreEqual(5L, (await result.ReadPageAsync()).Rows.Single().Key);
    }

    [TestMethod]
    [DataRow("DECIMAL(29,0)")]
    [DataRow("DECIMAL(38,38)")]
    public async Task RejectsWideDecimalsBeforeReportingEvenIdenticalTables(string type)
    {
        using var fixture = new Fixture($"CREATE TABLE a(id BIGINT,n {type}); INSERT INTO a VALUES(1,0); CREATE TABLE b AS SELECT * FROM a;");
        var schemas = await fixture.Schemas(); var before = fixture.Snapshot();
        Assert.ThrowsExactly<ArgumentException>(() => new SchemaComparisonService().ValidateKeysAsync(schemas.A, schemas.B, new("n", "n")));
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => fixture.Result());
        await Assert.ThrowsExactlyAsync<NotSupportedException>(() => new LocalSourceReader().SampleAsync(schemas.A.Source));
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    [DataRow("DATE", "'infinity'")]
    [DataRow("DATE", "DATE '10000-01-01'")]
    [DataRow("TIMESTAMP", "TIMESTAMP '-0001-01-01 00:00:00'")]
    [DataRow("TIMESTAMPTZ", "'infinity'")]
    [DataRow("TIMESTAMP_NS", "TIMESTAMP_NS '2026-01-01 00:00:00.000000001'")]
    public async Task RejectsUnrepresentableTemporalValuesBeforeReturningFalseZeroDiff(string type, string value)
    {
        using var fixture = new Fixture($"CREATE TABLE a(id BIGINT,t {type}); INSERT INTO a VALUES(1,{value}); CREATE TABLE b AS SELECT * FROM a;");
        var before = fixture.Snapshot(); await Assert.ThrowsExactlyAsync<ArgumentException>(() => fixture.Result());
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    public async Task BinaryLengthBoundaryAndKeyRejectionAreExplicit()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,raw BLOB); INSERT INTO a VALUES(1,encode(repeat('a',4096))); CREATE TABLE b AS SELECT * FROM a; UPDATE b SET raw=encode(repeat('b',4096));");
        var before = fixture.Snapshot();
        await using (var result = await fixture.Result())
            Assert.HasCount(4096, (byte[])(await result.ReadPageAsync()).Rows.Single().Before!["raw"]!);
        CollectionAssert.AreEqual(before, fixture.Snapshot());
        var schemas = await fixture.Schemas();
        Assert.ThrowsExactly<ArgumentException>(() => new SchemaComparisonService().ValidateKeysAsync(schemas.A, schemas.B, new("raw", "raw")));
        fixture.Execute("UPDATE a SET raw=encode(repeat('a',4097)); UPDATE b SET raw=encode(repeat('b',4097));");
        before = fixture.Snapshot(); await Assert.ThrowsExactlyAsync<ArgumentException>(() => fixture.Result());
        await Assert.ThrowsAsync<System.Data.Common.DbException>(() => new LocalSourceReader().SampleAsync(schemas.A.Source));
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    [DataRow(DatasetFormat.DuckDb)]
    [DataRow(DatasetFormat.Parquet)]
    [DataRow(DatasetFormat.Csv)]
    public async Task NativeAndExplicitTextReadersPreserveSpecialValues(DatasetFormat format)
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,txt VARCHAR,n DOUBLE,amount DECIMAL(18,2),t TIMESTAMP,z TIMESTAMPTZ); INSERT INTO a VALUES(1,NULL,'NaN',0.10,TIMESTAMP '2026-03-29 01:30:00.000001',TIMESTAMPTZ '2026-03-29 02:30:00+01'),(2,'','Infinity',-0.10,NULL,NULL),(3,'x','-Infinity',0,NULL,NULL);");
        var source = fixture.Source(format); var before = fixture.Snapshot(); var reader = new LocalSourceReader();
        var schema = await reader.DescribeAsync(source); var rows = (await reader.SampleAsync(source)).OrderBy(r => Convert.ToInt64(r["id"])).ToArray();
        Assert.IsNull(rows[0]["txt"]); Assert.AreEqual("", rows[1]["txt"]); Assert.IsTrue(double.IsNaN((double)rows[0]["n"]!));
        Assert.AreEqual(double.PositiveInfinity, rows[1]["n"]); Assert.AreEqual(double.NegativeInfinity, rows[2]["n"]);
        Assert.AreEqual(0.10m, rows[0]["amount"]); Assert.AreEqual(new DateTimeOffset(2026,3,29,1,30,0,TimeSpan.Zero), rows[0]["z"]);
        if (format == DatasetFormat.Parquet) StringAssert.Contains(string.Join(" ", schema.Warnings), "nanosegundos");
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    [DataRow(DatasetFormat.DuckDb)]
    [DataRow(DatasetFormat.Parquet)]
    public async Task SamplesCopyBinaryBytesIncludingNullAndEmpty(DatasetFormat format)
    {
        using var fixture = new Fixture(@"CREATE TABLE a(id BIGINT,raw BLOB); INSERT INTO a VALUES(1,'\x00\xFF'),(2,''::BLOB),(3,NULL);");
        var source = fixture.Source(format); var before = fixture.Snapshot(); var rows = (await new LocalSourceReader().SampleAsync(source)).OrderBy(r => Convert.ToInt64(r["id"])).ToArray();
        CollectionAssert.AreEqual(new byte[] { 0,255 }, (byte[])rows[0]["raw"]!); Assert.HasCount(0, (byte[])rows[1]["raw"]!); Assert.IsNull(rows[2]["raw"]);
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    public async Task SqliteKeepsBinaryAndInfinityButWarnsAboutAffinityAndNanLossInPreparation()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT);");
        var extension = SqliteExtension.Validate(Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../../../..", ".tools/reader-extensions", SqliteExtension.RelativePath)));
        var sqlite = Path.Combine(fixture.Root, "input.sqlite");
        fixture.Execute($"LOAD '{extension.Replace("'","''",StringComparison.Ordinal)}'; ATTACH '{sqlite.Replace("'","''",StringComparison.Ordinal)}' AS dest(TYPE SQLITE);" + """
            CREATE TABLE dest.data(id INTEGER,n REAL,raw BLOB,amount DECIMAL(18,2),stamp TEXT);
            INSERT INTO dest.data VALUES(1,'NaN'::DOUBLE,'\x00\xFF'::BLOB,0.10,'2026-03-29T02:30:00+01:00'),
                (2,'Infinity'::DOUBLE,''::BLOB,0.20,NULL),(3,'-Infinity'::DOUBLE,NULL,0.30,NULL);
            DETACH dest;
            """);
        var source = new DatasetReference(sqlite,new("main","data")) { Format=DatasetFormat.Sqlite };
        var before = fixture.Snapshot(); var reader = new LocalSourceReader(extension);
        var schema = await reader.DescribeAsync(source); Assert.AreEqual(SchemaConfidence.SqliteAffinity,schema.Confidence);
        StringAssert.Contains(string.Join(" ",schema.Warnings),"perder exactitud");
        var rows = (await reader.SampleAsync(source)).OrderBy(r=>Convert.ToInt64(r["id"])).ToArray();
        Assert.IsNull(rows[0]["n"]); // The SQLite binding normalizes NaN while PREPARING this fixture; the application only reads it.
        Assert.AreEqual(double.PositiveInfinity,rows[1]["n"]); Assert.AreEqual(double.NegativeInfinity,rows[2]["n"]);
        CollectionAssert.AreEqual(new byte[]{0,255},(byte[])rows[0]["raw"]!);
        Assert.HasCount(0,(byte[])rows[1]["raw"]!); Assert.IsNull(rows[2]["raw"]);
        Assert.AreEqual("2026-03-29T02:30:00+01:00",rows[0]["stamp"]); Assert.AreEqual("VARCHAR",schema.Schema.Columns.Single(c=>c.Name=="amount").Type);
        Assert.AreEqual("0.10",rows[0]["amount"]); // Scanner preparation maps DuckDB DECIMAL to SQLite VARCHAR, not a native decimal.
        CollectionAssert.AreEqual(before,fixture.Snapshot());
    }

    [TestMethod]
    public async Task NestedParquetCannotProduceAnApparentlyReliableDiffOrSample()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,nested STRUCT(label VARCHAR,items BIGINT[])); INSERT INTO a VALUES(1,{'label':NULL,'items':[1,NULL]}),(2,NULL);");
        var source=fixture.Source(DatasetFormat.Parquet); var before=fixture.Snapshot(); var reader=new LocalSourceReader();
        var schema=await reader.DescribeAsync(source);
        StringAssert.Contains(schema.Schema.Columns.Single(c=>c.Name=="nested").Type,"STRUCT");
        await Assert.ThrowsExactlyAsync<NotSupportedException>(()=>reader.SampleAsync(source));
        await Assert.ThrowsExactlyAsync<NotSupportedException>(()=>RowDiffSession.CreateAsync(schema.Schema,schema.Schema,new("id","id")));
        CollectionAssert.AreEqual(before,fixture.Snapshot());
    }

    [TestMethod]
    public async Task FiniteTemporalBoundariesAndDecimal28KeysRoundTripWithoutLoss()
    {
        using var fixture = new Fixture("""
            CREATE TABLE a(id DECIMAL(28,4),d DATE,t TIMESTAMP,z TIMESTAMPTZ,n VARCHAR);
            INSERT INTO a VALUES(999999999999999999999999.9999,DATE '0001-01-01',TIMESTAMP '9999-12-31 23:59:59.999999',TIMESTAMPTZ '0001-01-01 00:00:00+00','before');
            CREATE TABLE b AS SELECT * FROM a; UPDATE b SET n='after';
            """);
        await using var result=await fixture.Result(); var row=(await result.ReadPageAsync()).Rows.Single();
        Assert.AreEqual(999999999999999999999999.9999m,row.Key);
        Assert.AreEqual(new DateOnly(1,1,1),row.Before!["d"]);
        Assert.AreEqual(new DateTime(9999,12,31,23,59,59).AddTicks(9999990),row.Before["t"]);
        Assert.AreEqual(new DateTimeOffset(1,1,1,0,0,0,TimeSpan.Zero),row.Before["z"]);
    }
    [TestMethod]
    public async Task ParquetNanosecondsAndCsvBinaryNeedAnExplicitFutureContract()
    {
        using var fixture = new Fixture("CREATE TABLE a(id BIGINT,t TIMESTAMP_NS); INSERT INTO a VALUES(1,TIMESTAMP_NS '2026-01-01 00:00:00.000000001');");
        var source=fixture.Source(DatasetFormat.Parquet); var reader=new LocalSourceReader();
        var schema=await reader.DescribeAsync(source); Assert.AreEqual("TIMESTAMP_NS",schema.Schema.Columns.Single(c=>c.Name=="t").Type);
        var before=fixture.Snapshot(); await Assert.ThrowsExactlyAsync<NotSupportedException>(()=>reader.SampleAsync(source));
        CollectionAssert.AreEqual(before,fixture.Snapshot());
        var csv=Path.Combine(fixture.Root,"unsupported.csv"); await File.WriteAllTextAsync(csv,"id,raw\n1,AA==\n");
        var binaryCsv=new DatasetReference(csv,new("file","data")) { Format=DatasetFormat.Csv,Csv=new(Columns:[new("id","BIGINT"),new("raw","BLOB")]) };
        before=fixture.Snapshot(); await Assert.ThrowsExactlyAsync<ArgumentException>(()=>reader.DescribeAsync(binaryCsv));
        CollectionAssert.AreEqual(before,fixture.Snapshot());
    }
    private sealed class Fixture : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("data-diff-special-").FullName;
        public string Database => Path.Combine(Root, "input.duckdb");
        public string Output => Directory.CreateDirectory(Path.Combine(Root, "reports")).FullName;
        public Fixture(string sql) => Execute(sql);
        public void Execute(string sql)
        {
            using var db = new DuckDBConnection(new DuckDBConnectionStringBuilder { DataSource = Database }.ConnectionString); db.Open();
            using var cmd = db.CreateCommand(); cmd.CommandText = "SET TimeZone='UTC';" + sql; cmd.ExecuteNonQuery();
        }
        public async Task<(DatasetSchema A, DatasetSchema B)> Schemas()
        {
            var reader = new SchemaComparisonService(); return (await reader.ReadSchemaAsync(new(Database,new("main","a"))), await reader.ReadSchemaAsync(new(Database,new("main","b"))));
        }
        public async Task<RowDiffSession> Result() { var (a,b) = await Schemas(); return await RowDiffSession.CreateAsync(a,b,new("id","id")); }
        public DatasetReference Source(DatasetFormat format)
        {
            if (format == DatasetFormat.DuckDb) return new(Database,new("main","a"));
            var file = Path.Combine(Root, format == DatasetFormat.Csv ? "input.csv" : "input.parquet");
            Execute($"COPY a TO '{file.Replace("'","''",StringComparison.Ordinal)}' (" + (format == DatasetFormat.Csv ? "HEADER,NULL '\\N'" : "FORMAT PARQUET") + ");");
            return new(file,new("file","data")) { Format=format, Csv=format == DatasetFormat.Csv ? new(Columns:[new("id","BIGINT"),new("txt","VARCHAR"),new("n","DOUBLE"),new("amount","DECIMAL(18,2)"),new("t","TIMESTAMP"),new("z","TIMESTAMPTZ")]) : null };
        }
        public string[] Snapshot() => Directory.GetFiles(Root).Order().Select(p => Path.GetFileName(p)+":"+Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(p)))).ToArray();
        public void Dispose()
        {
            foreach(var file in Directory.GetFiles(Root)) File.Delete(file);
            if(Directory.Exists(Path.Combine(Root,"reports"))) { foreach(var file in Directory.GetFiles(Path.Combine(Root,"reports"))) File.Delete(file); Directory.Delete(Path.Combine(Root,"reports")); }
            Directory.Delete(Root);
        }
    }
}
