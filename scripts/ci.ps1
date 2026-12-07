$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Push-Location $repo
try {
    # Network/tool preparation is deliberately separate from regression execution.
    & ./scripts/dev.ps1 prepare
    $sdk = Join-Path $repo '.tools/dotnet/dotnet.exe'
    & $sdk --info
    if ($LASTEXITCODE) { throw 'SDK inspection failed' }
    & $sdk build DataDiffExplorer.slnx -c Release --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false
    if ($LASTEXITCODE) { throw 'Compiler/SDK analyzer validation failed' }
    $results = Join-Path $repo '.tools/ci-results'
    & $sdk test tests/DataDiffExplorer.Tests/DataDiffExplorer.Tests.csproj -c Release --no-build --no-restore -m:1 -nodeReuse:false --results-directory $results --logger 'trx;LogFileName=regression.trx'
    if ($LASTEXITCODE) { throw 'Regression tests failed' }
    [xml]$report = Get-Content (Join-Path $results 'regression.trx') -Raw
    $counters = $report.TestRun.ResultSummary.Counters
    if ([int]$counters.total -lt 1 -or [int]$counters.failed -ne 0 -or [int]$counters.notExecuted -ne 0) { throw 'Expected executed and passing regression tests, without skips' }
    $summary = @("## Windows regression", "", "Passed: $($counters.passed) / $($counters.total). No skipped tests.", "", 'Compiler and .NET 10 SDK analyzers: warnings are errors.', "")
    foreach ($test in $report.TestRun.Results.UnitTestResult) {
        $stdout = $test.SelectSingleNode("./*[local-name()='Output']/*[local-name()='StdOut']")
        if ($null -eq $stdout) { continue }
        foreach ($line in ($stdout.InnerText -split "`n")) {
            if ($line.Trim().StartsWith('{"rowsPerTable":', [StringComparison]::Ordinal)) {
                # This known test emits only synthetic measurements, never a source path or row contents.
                $measurement = $line | ConvertFrom-Json
                $summary += @('### Synthetic viewmodel profile', '', "Rows per table: $($measurement.rowsPerTable); retained: $($measurement.retainedRows).", "Creation/first page: $($measurement.creationMs) ms; twenty pages: $($measurement.twentyPagesOfFiftyMs) ms.", "Sampled resident/private/managed bytes: $($measurement.sampledResidentBytes) / $($measurement.sampledPrivateBytes) / $($measurement.sampledManagedBytes).", '20 ms sampling, testhost process; excludes Avalonia rendering. No extrapolation.', '')
            }
        }
    }
    & ./scripts/test-package-verifier.ps1
    $summary += 'Package verifier: eight synthetic integrity/path/junction cases passed; no skips.'
    & ./scripts/dev.ps1 publish
    $published = Join-Path $repo '.tools/publish/win-x64'
    foreach ($name in @('DataDiffExplorer.Desktop.exe', 'DataDiffExplorer.Desktop.dll', 'coreclr.dll', 'extensions/v1.5.6/windows_amd64/sqlite_scanner.duckdb_extension')) {
        if (!(Test-Path -LiteralPath (Join-Path $published $name) -PathType Leaf)) { throw "Missing local publish asset: $name" }
    }
    $summary += 'Self-contained win-x64 output verified locally on the runner; no artifact upload or release.'
    $summary | Set-Content (Join-Path $results 'summary.md') -Encoding utf8
    if ($env:GITHUB_STEP_SUMMARY) { $summary | Add-Content -LiteralPath $env:GITHUB_STEP_SUMMARY -Encoding utf8 }
    $summary | Write-Output
} finally { Pop-Location }
