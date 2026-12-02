using System.Security.Cryptography;
using DataDiffExplorer.Core;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class SourceReaderTests
{
    private static string ExtensionPath => Path.Combine(AppContext.BaseDirectory, "../../../../..", ".tools", "reader-extensions", SqliteExtension.RelativePath);
    private static LocalSourceReader Reader() => new(ExtensionPath);
    private static CsvSettings TypedCsv => new(Columns: [new("id", "BIGINT"), new("txt", "VARCHAR"), new("n", "DOUBLE"), new("stamp", "TIMESTAMP")]);

    [TestMethod]
    [DataRow(DatasetFormat.DuckDb)]
    [DataRow(DatasetFormat.Sqlite)]
    [DataRow(DatasetFormat.Csv)]
    [DataRow(DatasetFormat.Parquet)]
    public async Task ReadsEachFormatAndPreservesHashesInventoryAndReadonlyFiles(DatasetFormat format)
    {
        using var fixture = new Fixture(); var source = fixture.Source(format); var before = fixture.Snapshot();
        var attributes = File.GetAttributes(source.Path); File.SetAttributes(source.Path, attributes | FileAttributes.ReadOnly);
        try
        {
            var reader = Reader(); var catalog = await reader.CatalogAsync(source); Assert.HasCount(1, catalog.Tables);
            var schema = await reader.DescribeAsync(source); Assert.HasCount(4, schema.Schema.Columns);
            Assert.AreEqual(format == DatasetFormat.Csv ? SchemaConfidence.ExplicitCsv : format == DatasetFormat.Sqlite ? SchemaConfidence.SqliteAffinity : SchemaConfidence.Native, schema.Confidence);
            var rows = await reader.SampleAsync(source); Assert.HasCount(2, rows);
            Assert.IsNull(rows[0]["txt"]); Assert.AreEqual("", rows[1]["txt"]);
            if (format != DatasetFormat.Sqlite) Assert.IsTrue(double.IsNaN((double)rows[0]["n"]!));
            Assert.IsTrue((await reader.CheckKeyAsync(schema, "id")).IsValid);
        }
        finally { File.SetAttributes(source.Path, attributes); }
        CollectionAssert.AreEqual(before, fixture.Snapshot());
        using var exclusive = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.None);
    }

    [TestMethod]
    public async Task CsvDefaultsToUnconfirmedTextAndRequiresExplicitKeyTypes()
    {
        using var fixture = new Fixture(); var source = fixture.Source(DatasetFormat.Csv) with { Csv = null };
        var schema = await Reader().DescribeAsync(source);
        Assert.AreEqual(SchemaConfidence.UnconfirmedCsvText, schema.Confidence); Assert.HasCount(1, schema.Warnings);
        Assert.IsTrue(schema.Schema.Columns.All(c => c.Type == "VARCHAR"));
        Assert.ThrowsExactly<ArgumentException>(() => Reader().CheckKeyAsync(schema, "id"));
        Assert.AreEqual("1", (await Reader().SampleAsync(source))[0]["id"]);
    }

    [TestMethod]
    public async Task CsvRejectsDuplicateHeadersWrongMappingAndInvalidTypes()
    {
        using var fixture = new Fixture(); var source = fixture.Source(DatasetFormat.Csv);
        await File.WriteAllTextAsync(source.Path, "id,ID\n1,2\n");
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => Reader().DescribeAsync(source with { Csv = null }));
        await File.WriteAllTextAsync(source.Path, "\"weird,field\",\"quo\"\"te\"\nhello,world\n");
        var raw = await Reader().DescribeAsync(source with { Csv = null });
        CollectionAssert.AreEqual(new[] { "weird,field", "quo\"te" }, raw.Schema.Columns.Select(c => c.Name).ToArray());
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => Reader().DescribeAsync(source));
        var bad = new CsvSettings(Columns: [new("weird,field", "BIGINT);DROP TABLE data;--"), new("quo\"te", "VARCHAR")]);
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => Reader().DescribeAsync(source with { Csv = bad }));
    }

    [TestMethod]
    public async Task NestedParquetIsDescribedButSampleIsExplicitlyRejected()
    {
        using var fixture = new Fixture(); var source = fixture.Source(DatasetFormat.Parquet) with { Path = fixture.NestedPath };
        Assert.IsTrue((await Reader().DescribeAsync(source)).Schema.Columns.Any(c => c.Type.StartsWith("STRUCT", StringComparison.Ordinal)));
        await Assert.ThrowsExactlyAsync<NotSupportedException>(() => Reader().SampleAsync(source));
    }

    [TestMethod]
    [DataRow(DatasetFormat.DuckDb)]
    [DataRow(DatasetFormat.Sqlite)]
    [DataRow(DatasetFormat.Csv)]
    [DataRow(DatasetFormat.Parquet)]
    public async Task CorruptAndExclusivelyLockedInputsFailWithoutChanges(DatasetFormat format)
    {
        using var fixture = new Fixture(); var source = fixture.Source(format);
        using (var locked = new FileStream(source.Path, FileMode.Open, FileAccess.Read, FileShare.None))
            await Assert.ThrowsAsync<IOException>(() => Reader().DescribeAsync(source));
        await File.WriteAllTextAsync(source.Path, "\"corrupt unclosed header"); var before = fixture.Snapshot();
        await Assert.ThrowsAsync<Exception>(() => Reader().DescribeAsync(source));
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    public async Task SqliteNeedsPinnedExtensionAndRejectsJournals()
    {
        using var fixture = new Fixture(); var source = fixture.Source(DatasetFormat.Sqlite);
        await Assert.ThrowsExactlyAsync<FileNotFoundException>(() => new LocalSourceReader(Path.Combine(fixture.DirectoryPath, "missing.duckdb_extension")).DescribeAsync(source));
        var wrong = Path.Combine(fixture.DirectoryPath, "wrong.duckdb_extension"); await File.WriteAllTextAsync(wrong, "synthetic");
        await Assert.ThrowsExactlyAsync<InvalidDataException>(() => new LocalSourceReader(wrong).DescribeAsync(source)); File.Delete(wrong);
        var journal = source.Path + "-wal"; await File.WriteAllTextAsync(journal, "synthetic WAL marker");
        try { await Assert.ThrowsExactlyAsync<IOException>(() => Reader().DescribeAsync(source)); Assert.IsTrue(File.Exists(journal)); }
        finally { File.Delete(journal); }
    }

    [TestMethod]
    public async Task RejectsUnknownTablesAndSampleBounds()
    {
        using var fixture = new Fixture(); var source = fixture.Source(DatasetFormat.DuckDb);
        await Assert.ThrowsExactlyAsync<ArgumentException>(() => Reader().DescribeAsync(source with { Table = new("main", "data';DROP TABLE data;--") }));
        Assert.ThrowsExactly<ArgumentOutOfRangeException>(() => Reader().SampleAsync(source, 26));
        await Assert.ThrowsAsync<OperationCanceledException>(() => Reader().DescribeAsync(source, new CancellationToken(true)));
    }

    [TestMethod]
    public async Task ExplicitCsvRejectsBadNumericValuesWithoutSkippingRows()
    {
        using var fixture = new Fixture(); var source = fixture.Source(DatasetFormat.Csv);
        await File.WriteAllTextAsync(source.Path, "id,txt,n,stamp\nnot-a-number,hello,1.0,\\N\n");
        var before = fixture.Snapshot();
        await Assert.ThrowsAsync<System.Data.Common.DbException>(() => Reader().SampleAsync(source));
        CollectionAssert.AreEqual(before, fixture.Snapshot());
    }

    [TestMethod]
    public async Task CsvDelimiterIsExplicitAndSampleDoesNotTruncateLargeCells()
    {
        using var fixture = new Fixture(); var source = fixture.Source(DatasetFormat.Csv);
        await File.WriteAllTextAsync(source.Path, "id;txt\n1;\"\"\n2;\\N\n3;\"\\N\"\n");
        source = source with { Csv = new CsvSettings(';', Columns: [new("id", "BIGINT"), new("txt", "VARCHAR")]) };
        var rows = await Reader().SampleAsync(source); Assert.AreEqual("", rows[0]["txt"]); Assert.IsNull(rows[1]["txt"]); Assert.AreEqual("\\N", rows[2]["txt"]);
        await File.WriteAllTextAsync(source.Path, "id;txt\n1;" + new string('x', 4097) + "\n");
        await Assert.ThrowsAsync<System.Data.Common.DbException>(() => Reader().SampleAsync(source));
    }

    private sealed class Fixture : IDisposable
    {
        public string DirectoryPath { get; } = Directory.CreateTempSubdirectory("data-diff-sources-").FullName;
        public string NestedPath => Path.Combine(DirectoryPath, "anidado.parquet");
        public Fixture()
        {
            var extension = SqliteExtension.Validate(ExtensionPath);
            using var db = new DuckDBConnection("DataSource=:memory:;autoinstall_known_extensions=false;autoload_known_extensions=false"); db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "LOAD " + Lit(extension) + "; CREATE TABLE data(id BIGINT,txt VARCHAR,n DOUBLE,stamp TIMESTAMP); INSERT INTO data VALUES(1,NULL,'NaN',TIMESTAMP '2026-01-01 10:00:00'),(2,'',1.25,NULL);"; cmd.ExecuteNonQuery();
            foreach (var format in Enum.GetValues<DatasetFormat>())
            {
                var path = Source(format).Path;
                cmd.CommandText = format switch
                {
                    DatasetFormat.DuckDb => $"ATTACH {Lit(path)} AS dest; CREATE TABLE dest.data AS SELECT * FROM data; DETACH dest;",
                    DatasetFormat.Sqlite => $"ATTACH {Lit(path)} AS dest (TYPE SQLITE); CREATE TABLE dest.data AS SELECT id,txt,CASE WHEN isnan(n) THEN NULL ELSE n END n,stamp::VARCHAR stamp FROM data; DETACH dest;",
                    DatasetFormat.Csv => $"COPY data TO {Lit(path)} (HEADER,NULL '\\N');",
                    _ => $"COPY data TO {Lit(path)} (FORMAT PARQUET);"
                }; cmd.ExecuteNonQuery();
            }
            cmd.CommandText = $"COPY (SELECT id,{{'label':txt,'items':[id,NULL]}} nested FROM data) TO {Lit(NestedPath)} (FORMAT PARQUET)"; cmd.ExecuteNonQuery();
        }
        public DatasetReference Source(DatasetFormat format) => new(Path.Combine(DirectoryPath, "síntesis ' tabla." + format.ToString().ToLowerInvariant()),
            format is DatasetFormat.Csv or DatasetFormat.Parquet ? new("file", "data") : new("main", "data")) { Format = format, Csv = format == DatasetFormat.Csv ? TypedCsv : null };
        public string[] Snapshot() => Directory.GetFiles(DirectoryPath).Order().Select(p => { using var f = File.OpenRead(p); return Path.GetFileName(p) + ":" + f.Length + ":" + Convert.ToHexString(SHA256.HashData(f)); }).ToArray();
        public void Dispose() { foreach (var file in Directory.GetFiles(DirectoryPath)) File.Delete(file); Directory.Delete(DirectoryPath); }
        private static string Lit(string value) => "'" + value.Replace("'", "''", StringComparison.Ordinal) + "'";
    }
}
