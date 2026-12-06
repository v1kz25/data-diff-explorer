using System.Collections.Concurrent;
using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using DataDiffExplorer.Core;
using DuckDB.NET.Data;

if(args.Length>0 && args[0]=="readers") { await ReaderBenchmark.RunAsync(args.Skip(1).ToArray()); return; }
var rows = args.Length == 0 ? 1_000_000 : int.Parse(args[0], System.Globalization.CultureInfo.InvariantCulture);
if (args.Length > 1 || rows is < 10000 or > 2000000) throw new ArgumentException("Use 10000..2000000 synthetic rows per side.");
var run = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "../../..", "artifacts", DateTime.UtcNow.ToString("yyyyMMddTHHmmssfff")));
var inputs = Path.Combine(run, "inputs"); Directory.CreateDirectory(inputs);
foreach (var side in new[] { "a", "b" })
{
    var builder = new DuckDBConnectionStringBuilder { DataSource = Path.Combine(inputs, side + ".duckdb") };
    using var db = new DuckDBConnection(builder.ConnectionString); db.Open(); using var cmd = db.CreateCommand();
    var start = side == "a" ? 1 : 2; var end = start + rows;
    cmd.CommandText = $"CREATE TABLE data AS SELECT i::BIGINT id,'{side}-'||i txt,i::DOUBLE/10 n FROM range({start},{end}) t(i)";
    cmd.ExecuteNonQuery();
}
var before = Snapshot(inputs);
var events = new ConcurrentQueue<string>();
using var watcher = new FileSystemWatcher(inputs) { EnableRaisingEvents = true };
watcher.Changed += (_, e) => events.Enqueue("changed:" + e.Name); watcher.Created += (_, e) => events.Enqueue("created:" + e.Name);
watcher.Deleted += (_, e) => events.Enqueue("deleted:" + e.Name); watcher.Renamed += (_, e) => events.Enqueue("renamed:" + e.Name);
watcher.Error += (_, _) => events.Enqueue("watcher error");
var service = new SchemaComparisonService();
var left = await service.ReadSchemaAsync(new(Path.Combine(inputs, "a.duckdb"), new("main", "data")));
var right = await service.ReadSchemaAsync(new(Path.Combine(inputs, "b.duckdb"), new("main", "data")));
var priorWork = Directory.GetDirectories(Path.GetTempPath(), "data-diff-session-*").ToHashSet(StringComparer.Ordinal);
using var process = Process.GetCurrentProcess();
long peakResident = 0, peakPrivate = 0, peakManaged = 0, peakWork = 0;
void Sample()
{
    process.Refresh(); Max(ref peakResident, process.WorkingSet64); Max(ref peakPrivate, process.PrivateMemorySize64); Max(ref peakManaged, GC.GetTotalMemory(false));
    long bytes = 0;
    foreach (var directory in Directory.GetDirectories(Path.GetTempPath(), "data-diff-session-*").Where(p => !priorWork.Contains(p)))
    {
        try { foreach (var file in Directory.EnumerateFiles(directory, "*", SearchOption.AllDirectories)) { try { bytes += new FileInfo(file).Length; } catch (FileNotFoundException) { } } }
        catch (DirectoryNotFoundException) { }
    }
    Max(ref peakWork, bytes);
}
Sample(); var baselineResident = peakResident;
var timer = new Timer(_ => Sample(), null, 0, 20);
var watch = Stopwatch.StartNew();
var session = await RowDiffSession.CreateAsync(left, right, new("id", "id"));
watch.Stop(); var comparisonMs = watch.Elapsed.TotalMilliseconds;
var work = session.WorkingDirectory;
var paging = Stopwatch.StartNew(); int returnedRows = 0; long lastPosition = 0; DiffCursor? cursor = null;
for (int i = 0; i < 10; i++)
{
    var page = await session.ReadPageAsync(cursor, RowDiffSession.MaxPageSize);
    if (page.Rows.Count != 100 || page.Rows[0].Position != lastPosition + 1) throw new InvalidOperationException("Page reference mismatch");
    returnedRows += page.Rows.Count; lastPosition = page.Rows[^1].Position; cursor = page.Next;
}
var last = await session.ReadPageAsync(new(session.Id, session.Summary.Total - 50), 100);
if (last.Rows.Count != 50 || last.Next != null || last.Rows[^1].Position != session.Summary.Total) throw new InvalidOperationException("Final page mismatch");
paging.Stop(); Sample(); await timer.DisposeAsync();
var summary = session.Summary; await session.DisposeAsync();
var after = Snapshot(inputs);
var unchanged = JsonSerializer.Serialize(before) == JsonSerializer.Serialize(after);
if (summary != new DiffSummary(1, 1, rows - 1) || !unchanged || events.Count != 0 || Directory.Exists(work))
    throw new InvalidOperationException("Benchmark assertions failed");
// Numerical safety bound for this fixture/process only; not a universal product memory guarantee.
if (peakManaged > 128L * 1024 * 1024 || peakResident > 768L * 1024 * 1024) throw new InvalidOperationException("Measured fixture exceeded its process memory thresholds");
var report = new { runUtc = DateTime.UtcNow, rowsPerSide = rows, summary, comparisonMs, firstTenAndFinalPageMs = paging.Elapsed.TotalMilliseconds,
    pageSize = 100, returnedFirstPages = returnedRows, returnedFinalPage = last.Rows.Count, baselineResident,
    sampledPeakResidentBytes = peakResident, sampledPeakPrivateBytes = peakPrivate, sampledPeakManagedBytes = peakManaged,
    sampledPeakWorkBytes = peakWork, samplePeriodMs = 20, lifetimePeakWorkingBytes = process.PeakWorkingSet64,
    managedThresholdBytes = 128L * 1024 * 1024, residentThresholdBytes = 768L * 1024 * 1024,
    sourcesUnchanged = unchanged, inputEvents = events.ToArray(), workRemoved = !Directory.Exists(work), before, after,
    environment = new { os = Environment.OSVersion.ToString(), framework = System.Runtime.InteropServices.RuntimeInformation.FrameworkDescription,
        architecture = System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture.ToString(), logicalProcessors = Environment.ProcessorCount,
        availableMemoryBytes = GC.GetGCMemoryInfo().TotalAvailableMemoryBytes } };
File.WriteAllText(Path.Combine(run, "results.json"), JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine(JsonSerializer.Serialize(report, new JsonSerializerOptions { WriteIndented = true }));
Console.WriteLine("Results: " + Path.Combine(run, "results.json"));
static SortedDictionary<string, object> Snapshot(string directory) => new(Directory.GetFiles(directory).ToDictionary(p => Path.GetFileName(p),
    p => { using var stream = File.OpenRead(p); return (object)new { bytes = stream.Length, sha256 = Convert.ToHexString(SHA256.HashData(stream)) }; }));
static void Max(ref long target, long value)
{
    long prior;
    do { prior = Interlocked.Read(ref target); if (prior >= value) return; } while (Interlocked.CompareExchange(ref target, value, prior) != prior);
}
