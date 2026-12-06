using System.Security.Cryptography;
using DataDiffExplorer.Core;
using DuckDB.NET.Data;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataDiffExplorer.Tests;

[TestClass]
public sealed class ReadOnlySafetyTests
{
    [TestMethod]
    public void ActualReaderConnectionRejectsWritesAndExternalFileCreation()
    {
        var directory = Directory.CreateTempSubdirectory("data-diff-negative-write-").FullName;
        var path = Path.Combine(directory, "synthetic.duckdb");
        try
        {
            using (var setup = new DuckDBConnection(new DuckDBConnectionStringBuilder { DataSource = path }.ConnectionString))
            {
                setup.Open(); using var cmd = setup.CreateCommand(); cmd.CommandText = "CREATE TABLE data(id BIGINT); INSERT INTO data VALUES(1);"; cmd.ExecuteNonQuery();
            }
            byte[] Hash() { using var file = File.OpenRead(path); return SHA256.HashData(file); }
            var before = Hash();
            using (var source = LocalDuckDbReader.OpenReadOnly(path))
            {
                using var verify = source.Connection.CreateCommand();
                verify.CommandText = "SELECT readonly FROM duckdb_databases() WHERE database_name=current_database()";
                Assert.AreEqual(true, verify.ExecuteScalar());
                foreach (var sql in new[] { "CREATE TABLE forbidden(id BIGINT)", "INSERT INTO data VALUES(2)", "UPDATE data SET id=2", "DELETE FROM data" })
                {
                    using var write = source.Connection.CreateCommand(); write.CommandText = sql;
                    var error = Assert.ThrowsExactly<DuckDBException>(() => write.ExecuteNonQuery());
                    StringAssert.Contains(error.Message.ToLowerInvariant(), "read-only");
                }
                using var external = source.Connection.CreateCommand();
                external.CommandText = $"COPY data TO '{Path.Combine(directory, "forbidden.csv").Replace("'", "''", StringComparison.Ordinal)}' (HEADER)";
                Assert.ThrowsExactly<DuckDBException>(() => external.ExecuteNonQuery());
            }
            CollectionAssert.AreEqual(before, Hash());
            Assert.HasCount(1, Directory.GetFiles(directory));
            using var exclusive = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
        }
        finally { File.Delete(path); Directory.Delete(directory); }
    }
}
