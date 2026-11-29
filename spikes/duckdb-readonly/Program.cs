using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using DuckDB.NET.Data;

// A deliberately closed synthetic experiment: accepts no source paths or arbitrary SQL.
if (args.Length is < 1 or > 2 || args[0] is not ("prepare" or "run"))
    throw new ArgumentException("Usage: Spike prepare | run [rows 300000..10000000]");
var rows = args.Length == 2 ? int.Parse(args[1], CultureInfo.InvariantCulture) : 1_000_000;
if (rows < 300_000 || rows > 10_000_000) throw new ArgumentOutOfRangeException(nameof(rows), "Use 300000..10000000 rows so the page assertion has enough differences.");
var root = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../.."));
var artifacts = Path.Combine(root, "artifacts");
var extensions = Path.Combine(artifacts, "extensions");
Directory.CreateDirectory(extensions);
if (args[0] == "prepare")
{
    using var prep = Open();
    Exec(prep, "INSTALL sqlite;");
    Console.WriteLine("Prepared sqlite in the isolated extension cache; ICU is built into this native package.");
    return;
}

var run = Path.Combine(artifacts, "runs", DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff"));
var inputs = Path.Combine(run, "inputs");
var work = Path.Combine(run, "work");
Directory.CreateDirectory(inputs);
Directory.CreateDirectory(work);
var evidence = new List<object>();
int checks = 0;
string Input(string name) => Path.Combine(inputs, name);
void Check(bool condition, string name)
{
    if (!condition) throw new InvalidOperationException("FAILED: " + name);
    checks++;
    Console.WriteLine("PASS " + name);
}
void Reject(Action action, string expected, string name)
{
    try { action(); }
    catch (Exception ex) when (ex.Message.Contains(expected, StringComparison.OrdinalIgnoreCase))
    {
        evidence.Add(new { test = name, error = ex.Message.Replace(inputs, "<inputs>") });
        Check(true, name);
        return;
    }
    throw new InvalidOperationException("Expected rejection: " + name);
}

// Preparation is intentionally writable, and completes before taking the source snapshot.
using (var gen = Open(temp: work))
{
    Exec(gen, "LOAD sqlite; LOAD icu; SET TimeZone='UTC';");
    const string values = "(1,'same',1.25,DATE '2026-01-01',TIMESTAMP '2026-01-01 10:00:00',TIMESTAMPTZ '2026-01-01 10:00:00+00')," +
        "(2,NULL,2.5,DATE '2026-01-02',TIMESTAMP '2026-01-02 10:00:00',TIMESTAMPTZ '2026-01-02 11:00:00+01')," +
        "(3,'removed',3.0,NULL,NULL,NULL),(5,'nan','NaN'::DOUBLE,NULL,NULL,NULL)," +
        "(6,'zone',6.0,DATE '2026-03-29',TIMESTAMP '2026-03-29 01:30:00',TIMESTAMPTZ '2026-03-29 01:30:00+00')";
    Exec(gen, "CREATE TABLE a(id BIGINT, txt VARCHAR, amount DOUBLE, day DATE, stamp TIMESTAMP, instant TIMESTAMPTZ); INSERT INTO a VALUES " + values);
    Exec(gen, "CREATE TABLE b AS SELECT * FROM a WHERE id<>3; UPDATE b SET txt='' WHERE id=2; " +
        "UPDATE b SET instant=TIMESTAMPTZ '2026-03-29 03:30:00+02' WHERE id=6; " +
        "INSERT INTO b VALUES(4,'added',4.0,NULL,NULL,NULL);");
    foreach (var side in new[] { "a", "b" })
    {
        // Reordered physical columns on the right; logical comparison is by name.
        var projection = side == "a" ? "*" : "instant,stamp,day,amount,txt,id";
        // Keep a different written offset in the CSV, exercising the actual CSV timestamp parser.
        var csvProjection = side == "a" ? "*" : "CASE WHEN id=6 THEN '2026-03-29 03:30:00+02' ELSE instant::VARCHAR END AS instant,stamp,day,amount,txt,id";
        Exec(gen, $"COPY (SELECT {csvProjection} FROM {side} ORDER BY id) TO {Lit(Input(side + ".csv"))} (HEADER, NULL '\\N');");
        Exec(gen, $"COPY (SELECT {projection}, {{'label': txt, 'items': [id, NULL::BIGINT]}} AS nested FROM {side} ORDER BY id) TO {Lit(Input(side + ".parquet"))} (FORMAT PARQUET);");
        Exec(gen, $"ATTACH {Lit(Input(side + ".duckdb"))} AS dest; CREATE TABLE dest.data AS SELECT {projection} FROM {side}; DETACH dest;");
        // SQLite has no native DATE/TIMESTAMPTZ or NaN. Preserve dates as ISO text; NaN becomes NULL explicitly.
        Exec(gen, $"ATTACH {Lit(Input(side + ".sqlite"))} AS dest (TYPE SQLITE); " +
            $"CREATE TABLE dest.data AS SELECT id,txt,CASE WHEN isnan(amount) THEN NULL ELSE amount END AS amount, " +
            $"day::VARCHAR AS day,stamp::VARCHAR AS stamp,instant::VARCHAR AS instant FROM {side}; DETACH dest;");
    }
    Exec(gen, $"COPY (SELECT i::BIGINT AS id, 'row-' || i AS payload, i::DOUBLE/10 AS amount FROM range(1,{rows + 1}) t(i)) TO {Lit(Input("large-a.parquet"))} (FORMAT PARQUET);");
    Exec(gen, $"COPY (SELECT i::BIGINT AS id, CASE WHEN i%10000=0 THEN 'changed' ELSE 'row-' || i END AS payload, i::DOUBLE/10 AS amount FROM range(2,{rows + 2}) t(i)) TO {Lit(Input("large-b.parquet"))} (FORMAT PARQUET);");
}

var before = Snapshot(inputs);
var events = new List<string>();
var workFiles = new System.Collections.Concurrent.ConcurrentDictionary<string, byte>(StringComparer.Ordinal);
using var workWatcher = new FileSystemWatcher(work) { IncludeSubdirectories = true, EnableRaisingEvents = true };
workWatcher.Created += (_, e) => workFiles.TryAdd(Path.GetRelativePath(work, e.FullPath), 0);
using var watcher = new FileSystemWatcher(inputs) { IncludeSubdirectories = true, EnableRaisingEvents = true };
watcher.Created += (_, e) => { lock (events) events.Add("created:" + Path.GetFileName(e.FullPath)); };
watcher.Changed += (_, e) => { lock (events) events.Add("changed:" + Path.GetFileName(e.FullPath)); };
watcher.Deleted += (_, e) => { lock (events) events.Add("deleted:" + Path.GetFileName(e.FullPath)); };
watcher.Renamed += (_, e) => { lock (events) events.Add("renamed:" + Path.GetFileName(e.FullPath)); };
bool watcherOverflow = false;
watcher.Error += (_, _) => watcherOverflow = true;
object? benchmark = null;
bool completed = false;
try
{
    // Negative availability probe: never install, autoload or use a user's cache in run mode.
    var emptyExtensions = Path.Combine(work, "empty-extensions");
    Directory.CreateDirectory(emptyExtensions);
    using (var empty = Open(temp: work, extensionPath: emptyExtensions))
    {
        Reject(() => Exec(empty, "LOAD sqlite"), "not found", "SQLite unavailable without prepared cache");
        Check(Convert.ToInt64(Scalar(empty, "SELECT count(*) FROM duckdb_extensions() WHERE extension_name IN ('icu','parquet') AND loaded AND installed")) == 2,
            "ICU and Parquet available with empty extension cache");
        evidence.Add(new { builtins = Query(empty, "SELECT extension_name, loaded, installed, extension_version FROM duckdb_extensions() WHERE extension_name IN ('parquet','icu','sqlite_scanner')") });
    }
    using (var db = Open(temp: work))
    {
        Exec(db, "LOAD sqlite; LOAD icu; SET TimeZone='UTC';");
        evidence.Add(new { settings = Query(db, "SELECT name,value FROM duckdb_settings() WHERE name IN ('memory_limit','threads','temp_directory','autoinstall_known_extensions','autoload_known_extensions','enable_external_access','extension_directory')"), version = Scalar(db, "SELECT version()") });
        evidence.Add(new { extensions = Query(db, "SELECT extension_name,loaded,installed,extension_version,install_mode,installed_from FROM duckdb_extensions() WHERE extension_name IN ('icu','parquet','sqlite_scanner')") });
        foreach (var side in new[] { "a", "b" })
        {
            const string csvTypes = "{'id':'BIGINT','txt':'VARCHAR','amount':'DOUBLE','day':'DATE','stamp':'TIMESTAMP','instant':'TIMESTAMPTZ'}";
            Exec(db, $"CREATE VIEW csv_{side} AS SELECT * FROM read_csv({Lit(Input(side + ".csv"))},header=true,auto_detect=false,columns={csvTypes},nullstr='\\N');");
            // For b CSV columns are physically reordered: give the types in file order.
            if (side == "b")
                Exec(db, $"CREATE OR REPLACE VIEW csv_b AS SELECT * FROM read_csv({Lit(Input("b.csv"))},header=true,auto_detect=false,columns={{'instant':'TIMESTAMPTZ','stamp':'TIMESTAMP','day':'DATE','amount':'DOUBLE','txt':'VARCHAR','id':'BIGINT'}},nullstr='\\N');");
            Exec(db, $"CREATE VIEW parquet_{side} AS SELECT * FROM read_parquet({Lit(Input(side + ".parquet"))});");
            Exec(db, $"ATTACH {Lit(Input(side + ".duckdb"))} AS duck_{side} (READ_ONLY); ATTACH {Lit(Input(side + ".sqlite"))} AS sqlite_{side} (TYPE SQLITE, READ_ONLY);");
        }
        foreach (var format in new[] { "csv", "parquet", "duck", "sqlite" })
        {
            var left = format is "duck" or "sqlite" ? format + "_a.data" : format + "_a";
            var right = format is "duck" or "sqlite" ? format + "_b.data" : format + "_b";
            var schema = Schema(db, left);
            evidence.Add(new { format, leftSchema = schema, rightSchema = Schema(db, right) });
            // Nested values are validated separately; reject them in the flat comparison contract.
            if (format == "parquet")
            {
                Reject(() => Diff(db, left, right), "nested", "Nested Parquet requires explicit policy");
                Exec(db, "CREATE VIEW flat_a AS SELECT * EXCLUDE(nested) FROM parquet_a; CREATE VIEW flat_b AS SELECT * EXCLUDE(nested) FROM parquet_b;");
                Check(Convert.ToInt64(Scalar(db, "SELECT count(*) FROM parquet_a WHERE nested.items[1]=id AND nested.items[2] IS NULL")) == 5, "Read Parquet STRUCT + LIST including NULL element");
                Check(Convert.ToInt64(Scalar(db, "SELECT count(*) FROM parquet_a a JOIN parquet_b b USING(id) WHERE a.nested IS DISTINCT FROM b.nested")) == 1, "Nested native equality observes changed struct");
                left = "flat_a"; right = "flat_b";
            }
            var result = Diff(db, left, right);
            Check(result == new Counts(1, 1, 1), format + " added=1 removed=1 modified=1, by explicit id");
            Check(Convert.ToInt64(Scalar(db, $"SELECT count(*) FROM {left} a JOIN {right} b USING(id) WHERE a.id=2 AND a.txt IS NULL AND b.txt=''")) == 1, format + " NULL differs from empty string");
            if (format != "sqlite")
                Check(Convert.ToBoolean(Scalar(db, $"SELECT isnan(amount) FROM {left} WHERE id=5")), format + " NaN preserved");
            Check(Convert.ToInt64(Scalar(db, $"SELECT count(*) FROM {left} a JOIN {right} b USING(id) WHERE id=6 AND a.instant IS NOT DISTINCT FROM b.instant")) == 1, format + " equivalent offset instants");
            if (format != "sqlite")
            {
                Check(Convert.ToBoolean(Scalar(db, $"SELECT day=DATE '2026-01-01' AND stamp=TIMESTAMP '2026-01-01 10:00:00' AND amount=1.25 FROM {left} WHERE id=1")), format + " date/timestamp/numeric values preserved");
            }
            else
            {
                Check(Convert.ToBoolean(Scalar(db, $"SELECT amount IS NULL FROM {left} WHERE id=5")), "SQLite fixture deliberately replaces unsupported NaN with NULL");
            }
        }
        foreach (var format in new[] { "duck", "sqlite" })
        {
            Reject(() => Exec(db, $"UPDATE {format}_a.data SET txt='forbidden' WHERE id=1"), "read-only", format + " attached UPDATE refused");
            Reject(() => Exec(db, $"CREATE TABLE {format}_a.forbidden(id INTEGER)"), "read-only", format + " attached DDL refused");
        }
        Exec(db, "CREATE TEMP TABLE duplicate AS SELECT * FROM csv_a UNION ALL SELECT * FROM csv_a WHERE id=1; " +
            "CREATE TEMP TABLE missing AS SELECT * REPLACE(NULL::BIGINT AS id) FROM csv_a; " +
            "CREATE TEMP TABLE absent AS SELECT * EXCLUDE(id) FROM csv_a; " +
            "CREATE TEMP TABLE incompatible AS SELECT * REPLACE(txt::BLOB AS txt) FROM csv_a; " +
            "CREATE TEMP TABLE numeric_type AS SELECT * REPLACE(id::DECIMAL(20,0) AS id) FROM csv_a; " +
            "CREATE TEMP TABLE empty_key AS SELECT * REPLACE('' AS id) FROM csv_a; " +
            "CREATE TEMP TABLE nan_key AS SELECT * REPLACE('NaN'::DOUBLE AS id) FROM csv_a; " +
            "CREATE TEMP TABLE added_column AS SELECT *,42 AS extra FROM csv_a;");
        Reject(() => Diff(db, "duplicate", "csv_b"), "duplicate", "Reject duplicate keys before join");
        Reject(() => Diff(db, "missing", "csv_b"), "null key", "Reject NULL keys before join");
        Reject(() => Diff(db, "absent", "csv_b"), "schema", "Reject absent key column");
        Reject(() => Diff(db, "incompatible", "csv_b"), "schema", "Reject incompatible BLOB/VARCHAR");
        Reject(() => Diff(db, "numeric_type", "csv_b"), "schema", "Reject implicit numeric key coercion");
        Reject(() => Diff(db, "empty_key", "empty_key"), "empty key", "Reject empty textual key");
        Reject(() => Diff(db, "nan_key", "nan_key"), "NaN key", "Reject NaN key");
        Reject(() => Diff(db, "added_column", "csv_b"), "schema", "Reject added or removed column until mapped");
        Check(Convert.ToBoolean(Scalar(db, "SELECT 'NaN'::DOUBLE = 'NaN'::DOUBLE")), "DuckDB NaN equals NaN policy");
        Check(Convert.ToBoolean(Scalar(db, "SELECT 9007199254740993::BIGINT <> 9007199254740992::BIGINT")), "BIGINT exact beyond double precision");
        Check(Convert.ToBoolean(Scalar(db, "SELECT 0.1::DECIMAL(18,2)+0.2::DECIMAL(18,2)=0.3::DECIMAL(18,2)")), "Exact decimal arithmetic");
        Check(Convert.ToBoolean(Scalar(db, "SELECT TIMESTAMP '2026-01-01 00:00:00.000001' <> TIMESTAMP '2026-01-01 00:00:00.000002'")), "Microsecond timestamp distinction");
        // Lock behavior within this process; this is not a cross-process writer test.
        using (var anotherReader = Open(Input("a.duckdb"), readOnly: true, temp: work))
            Check(Convert.ToInt64(Scalar(anotherReader, "SELECT count(*) FROM data")) == 5, "Concurrent same-process read-only DuckDB reader");

        Exec(db, $"CREATE VIEW large_a AS SELECT * FROM read_parquet({Lit(Input("large-a.parquet"))}); CREATE VIEW large_b AS SELECT * FROM read_parquet({Lit(Input("large-b.parquet"))});");
        // Measure comparison, including schema/key validation; not fixture generation or hashing.
        using var process = Process.GetCurrentProcess();
        long peakWorking = 0, peakPrivate = 0, peakManaged = 0, peakTemp = 0;
        void Sample()
        {
            process.Refresh();
            InterlockedMax(ref peakWorking, process.WorkingSet64);
            InterlockedMax(ref peakPrivate, process.PrivateMemorySize64);
            InterlockedMax(ref peakManaged, GC.GetTotalMemory(false));
            long tempBytes = 0;
            foreach (var file in Directory.EnumerateFiles(work, "*", SearchOption.AllDirectories))
            {
                try { tempBytes += new FileInfo(file).Length; }
                catch (FileNotFoundException) { /* Engine may remove a spill between enumeration and stat. */ }
            }
            InterlockedMax(ref peakTemp, tempBytes);
        }
        Sample();
        var baselineWorking = peakWorking;
        using var sampler = new Timer(_ => Sample(), null, 0, 20);
        var watch = Stopwatch.StartNew();
        var counts = Diff(db, "large_a", "large_b");
        watch.Stop(); Sample();
        Check(counts == new Counts(1, 1, rows / 10000), "Large pair exact counts");
        var pageWatch = Stopwatch.StartNew();
        // Keyset after the first changed key, with bounded result and stable unique ordering.
        var page = Query(db, "SELECT a.id FROM large_a a JOIN large_b b USING(id) WHERE a.id>10000 AND a.payload IS DISTINCT FROM b.payload ORDER BY a.id LIMIT 25");
        pageWatch.Stop();
        Check(page.Count == 25 && page[0][0] == "20000", "Bounded keyset page");
        benchmark = new { rowsPerSide = rows, counts, elapsedMs = watch.Elapsed.TotalMilliseconds,
            pageMs = pageWatch.Elapsed.TotalMilliseconds, pageRows = page.Count, baselineWorking,
            sampledPeakWorkingBytes = peakWorking, sampledPeakPrivateBytes = peakPrivate,
            sampledPeakManagedBytes = peakManaged, samplePeriodMs = 20,
            sampledPeakTempBytes = peakTemp,
            processLifetimePeakWorkingBytes = process.PeakWorkingSet64,
            files = before.Where(x => x.Key.StartsWith("large-", StringComparison.Ordinal)).ToDictionary() };
        evidence.Add(new { plan = Query(db, "EXPLAIN SELECT count(*) FROM large_a a FULL OUTER JOIN large_b b USING(id) WHERE a.id IS NULL OR b.id IS NULL OR a.payload IS DISTINCT FROM b.payload") });
    }
    using (var direct = Open(Input("a.duckdb"), readOnly: true, temp: work))
    {
        Check((string)Scalar(direct, "SELECT current_setting('access_mode')") == "read_only", "Direct DuckDB connection access_mode=read_only");
        Reject(() => Exec(direct, "DELETE FROM data"), "read-only", "Direct DuckDB DELETE refused");
    }
    // All database handles are disposed: exclusive read handle can be acquired.
    foreach (var file in before.Keys)
    {
        using var exclusive = new FileStream(Input(file), FileMode.Open, FileAccess.Read, FileShare.None);
        Check(exclusive.Length == before[file].Bytes, "Released file handle: " + file);
    }
    completed = true;
}
finally
{
    var after = Snapshot(inputs);
    var unchanged = JsonSerializer.Serialize(before) == JsonSerializer.Serialize(after);
    string[] inputEvents;
    lock (events) inputEvents = events.ToArray();
    var report = new { completed, passed = completed && unchanged && !watcherOverflow && inputEvents.Length == 0,
        checksBeforeIntegrity = checks, sourcesUnchanged = unchanged, watcherOverflow, inputEvents,
        workFilesObserved = workFiles.Keys.Order(StringComparer.Ordinal).ToArray(),
        before, after, benchmark, evidence, environment = new { os = Environment.OSVersion.ToString(),
            architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(),
            framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
            logicalProcessors = Environment.ProcessorCount, availableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes } };
    var json = JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true });
    // Public evidence must not include workspace/user-specific paths.
    json = json.Replace(JsonSerializer.Serialize(root)[1..^1], "<spike>", StringComparison.Ordinal);
    File.WriteAllText(Path.Combine(run, "results.json"), json);
    Console.WriteLine("Results: " + Path.Combine(run, "results.json"));
    Check(unchanged, "SHA256 and complete input inventory unchanged");
    Check(!watcherOverflow && inputEvents.Length == 0, "No observed source filesystem changes (watcher is not a syscall audit)");
}

DuckDBConnection Open(string? path = null, bool readOnly = false, string? temp = null, string? extensionPath = null)
{
    var builder = new DuckDBConnectionStringBuilder { DataSource = path ?? ":memory:" };
    builder["extension_directory"] = extensionPath ?? extensions;
    builder["autoinstall_known_extensions"] = "false";
    builder["autoload_known_extensions"] = "false";
    builder["allow_unsigned_extensions"] = "false";
    builder["allow_community_extensions"] = "false";
    builder["allow_persistent_secrets"] = "false";
    builder["threads"] = "2";
    builder["memory_limit"] = "256MB";
    if (temp != null) builder["temp_directory"] = temp;
    if (readOnly) builder["access_mode"] = "read_only";
    var db = new DuckDBConnection(builder.ConnectionString);
    db.Open();
    return db;
}
static string Lit(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";
static string Ident(string text) => "\"" + text.Replace("\"", "\"\"", StringComparison.Ordinal) + "\"";
static void Exec(DuckDBConnection db, string sql)
{
    using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.ExecuteNonQuery();
}
static object Scalar(DuckDBConnection db, string sql)
{
    using var cmd = db.CreateCommand(); cmd.CommandText = sql; return cmd.ExecuteScalar()!;
}
static List<string[]> Query(DuckDBConnection db, string sql)
{
    using var cmd = db.CreateCommand(); cmd.CommandText = sql; cmd.UseStreamingMode = true;
    using var reader = cmd.ExecuteReader();
    var result = new List<string[]>();
    while (reader.Read()) result.Add(Enumerable.Range(0, reader.FieldCount).Select(i => Convert.ToString(reader.GetValue(i), CultureInfo.InvariantCulture) ?? "NULL").ToArray());
    return result;
}
static Dictionary<string, string> Schema(DuckDBConnection db, string table) =>
    Query(db, "DESCRIBE SELECT * FROM " + table).ToDictionary(r => r[0], r => r[1], StringComparer.Ordinal);
static Counts Diff(DuckDBConnection db, string a, string b)
{
    // Table arguments come only from fixed names above, never user input.
    var left = Schema(db, a); var right = Schema(db, b);
    if (!left.ContainsKey("id") || left.Count != right.Count || left.Any(c => !right.TryGetValue(c.Key, out var t) || t != c.Value))
        throw new InvalidOperationException("schema mismatch; explicit mapping required");
    if (left.Values.Any(t => t.Contains("STRUCT", StringComparison.Ordinal) || t.Contains('[') || t.StartsWith("MAP", StringComparison.Ordinal)))
        throw new InvalidOperationException("nested values require an explicit comparison policy");
    foreach (var table in new[] { a, b })
    {
        if (Convert.ToInt64(Scalar(db, $"SELECT count(*) FROM {table} WHERE id IS NULL")) != 0)
            throw new InvalidOperationException("null key; choose a complete key");
        if (left["id"] == "VARCHAR" && Convert.ToInt64(Scalar(db, $"SELECT count(*) FROM {table} WHERE id=''")) != 0)
            throw new InvalidOperationException("empty key; choose a complete key");
        if (left["id"] is "DOUBLE" or "FLOAT" && Convert.ToInt64(Scalar(db, $"SELECT count(*) FROM {table} WHERE isnan(id)")) != 0)
            throw new InvalidOperationException("NaN key; choose a complete key");
        if (Convert.ToInt64(Scalar(db, $"SELECT count(*) FROM (SELECT id FROM {table} GROUP BY id HAVING count(*)>1)")) != 0)
            throw new InvalidOperationException("duplicate key; choose a unique key");
    }
    var changed = string.Join(" OR ", left.Keys.Where(k => k != "id").Select(k => $"a.{Ident(k)} IS DISTINCT FROM b.{Ident(k)}"));
    if (changed.Length == 0) changed = "false";
    using var cmd = db.CreateCommand(); cmd.UseStreamingMode = true;
    cmd.CommandText = $"SELECT count(*) FILTER(WHERE a.id IS NULL),count(*) FILTER(WHERE b.id IS NULL)," +
        $"count(*) FILTER(WHERE a.id IS NOT NULL AND b.id IS NOT NULL AND ({changed})) FROM {a} a FULL OUTER JOIN {b} b ON a.id=b.id";
    using var reader = cmd.ExecuteReader(); reader.Read();
    return new Counts(reader.GetInt64(0), reader.GetInt64(1), reader.GetInt64(2));
}
static SortedDictionary<string, SourceFile> Snapshot(string directory) => new(Directory.GetFiles(directory, "*", SearchOption.AllDirectories)
    .ToDictionary(p => Path.GetRelativePath(directory, p), p => Hash(p)), StringComparer.Ordinal);
static SourceFile Hash(string path)
{
    using var stream = File.OpenRead(path);
    return new SourceFile(stream.Length, Convert.ToHexString(SHA256.HashData(stream)));
}
static void InterlockedMax(ref long target, long value)
{
    long previous;
    do { previous = Interlocked.Read(ref target); if (previous >= value) return; }
    while (Interlocked.CompareExchange(ref target, value, previous) != previous);
}
record Counts(long Added, long Removed, long Modified);
record SourceFile(long Bytes, string Sha256);
