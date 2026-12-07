#requires -Version 7.0
param([int[]]$Rows=@(10000,1000000),[ValidateRange(1,5)][int]$Repeats=3)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(@($Rows | Where-Object {$_ -lt 10000 -or $_ -gt 2000000}).Count){throw 'Use 10000..2000000 rows per side'}
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$run=Join-Path $repo ('.tools/version-benchmarks/'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff'))
New-Item $run -ItemType Directory | Out-Null
$sdk=Join-Path $repo '.tools/dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME=Join-Path $repo '.tools/dotnet-home'
$env:NUGET_PACKAGES=Join-Path $repo '.tools/packages'
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE='false'
Push-Location $repo
try {
    $baselineCommit=git rev-parse 'v0.1.0^{commit}'
    if($LASTEXITCODE){throw 'Baseline tag missing; fetch existing tags first'}
    $currentCommit=git rev-parse HEAD
    if($LASTEXITCODE){throw 'Cannot record current commit'}
    $archive=Join-Path $run 'baseline.zip'
    & git archive --format=zip "--output=$archive" $baselineCommit Directory.Build.props global.json NuGet.Config src/DataDiffExplorer.Core tools/RowDiffBenchmark
    if($LASTEXITCODE){throw 'Cannot archive baseline sources'}
    $baseline=Join-Path $run 'baseline'
    Expand-Archive -LiteralPath $archive -DestinationPath $baseline
    $emptyFeed=Join-Path $run 'empty-offline-feed'; New-Item $emptyFeed -ItemType Directory | Out-Null
    # Existing package cache only; the explicitly empty local feed prevents tool preparation/network here.
    & $sdk restore (Join-Path $baseline 'tools/RowDiffBenchmark/RowDiffBenchmark.csproj') --locked-mode --source $emptyFeed --disable-parallel -m:1 -nodeReuse:false
    if($LASTEXITCODE){throw 'Baseline packages unavailable offline; prepare cache before execution'}
    foreach($project in @((Join-Path $baseline 'tools/RowDiffBenchmark/RowDiffBenchmark.csproj'),(Join-Path $repo 'tools/RowDiffBenchmark/RowDiffBenchmark.csproj'))) {
        & $sdk build $project -c Release --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false
        if($LASTEXITCODE){throw 'Benchmark build failed'}
    }
    $results=@()
    foreach($size in $Rows) {
        foreach($repeat in 1..$Repeats) {
            # Alternate the order to expose, not eliminate, cache/order effects.
            $versions=if($repeat%2){@('v0.1.0','current')}else{@('current','v0.1.0')}
            foreach($version in $versions) {
                $checkout=if($version -eq 'v0.1.0'){$baseline}else{$repo}
                $log=Join-Path $run "$version-$size-$repeat.log"
                & $sdk (Join-Path $checkout 'tools/RowDiffBenchmark/bin/Release/net10.0/RowDiffBenchmark.dll') $size > $log
                if($LASTEXITCODE){throw "Benchmark failed: $version $size $repeat"}
                $resultLine=@(Get-Content -LiteralPath $log | Where-Object {$_.StartsWith('Results: ')})
                if($resultLine.Count -ne 1){throw 'Result location missing'}
                $report=Get-Content -LiteralPath $resultLine[0].Substring(9) -Raw | ConvertFrom-Json
                $results+=[ordered]@{version=$version;repeat=$repeat;sourceCommit=if($version -eq 'v0.1.0'){$baselineCommit}else{$currentCommit};measurement=$report}
                Write-Output "$version $size rows, repeat $repeat : $($report.comparisonMs) ms; $($report.sampledPeakResidentBytes) resident bytes"
            }
        }
    }
    $results | ConvertTo-Json -Depth 12 | Set-Content (Join-Path $run 'results.json') -Encoding utf8
    Write-Output "Measurements: $(Join-Path $run 'results.json')"
} finally {Pop-Location}
