#requires -Version 7.0
param([switch]$PrepareNotices)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$noticeCache = Join-Path $repo '.tools/candidate-notices'
$sources = Get-Content (Join-Path $PSScriptRoot 'candidate-notices.json') -Raw | ConvertFrom-Json
if ($PrepareNotices) { New-Item $noticeCache -ItemType Directory -Force | Out-Null }
foreach ($source in $sources) {
    $target = Join-Path $noticeCache $source.name
    if (!(Test-Path -LiteralPath $target)) {
        if (!$PrepareNotices) { throw 'Prepare notice cache first: scripts/package-candidate.ps1 -PrepareNotices' }
        Invoke-WebRequest $source.url -OutFile $target
        if ($source.PSObject.Properties['encoding']) {
            if ($source.encoding -ne 'base64') { throw 'Unsupported notice encoding' }
            [IO.File]::WriteAllBytes($target, [Convert]::FromBase64String([IO.File]::ReadAllText($target)))
        }
    }
    if ((Get-FileHash -LiteralPath $target -Algorithm SHA256).Hash -ne $source.sha256) { throw "Notice SHA256 mismatch: $($source.name)" }
}
if ($PrepareNotices) { Write-Output 'Pinned third-party notice cache prepared; no package built.'; return }
$licenseReview = Get-Content (Join-Path $PSScriptRoot 'candidate-license-review.json') -Raw | ConvertFrom-Json
Push-Location $repo
try {
    $sourceCommit = git rev-parse HEAD
    if ($LASTEXITCODE) { throw 'Cannot record source commit' }
    [xml]$project = Get-Content (Join-Path $repo 'src/DataDiffExplorer.Desktop/DataDiffExplorer.Desktop.csproj') -Raw
    $version = [string]$project.Project.PropertyGroup.Version
    if ($version -notmatch '^\d+\.\d+\.\d+(-[0-9A-Za-z.-]+)?$') { throw 'Explicit application version required' }
    $root = Join-Path $repo ('.tools/candidates/' + [DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff'))
    $payload = Join-Path $root 'payload'
    New-Item $payload -ItemType Directory | Out-Null
    $sdk = Join-Path $repo '.tools/dotnet/dotnet.exe'
    $env:DOTNET_CLI_HOME = Join-Path $repo '.tools/dotnet-home'
    $env:NUGET_PACKAGES = Join-Path $repo '.tools/packages'
    $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
    $env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
    $env:AVALONIA_TELEMETRY_OPTOUT = '1'
    # Existing prepared SDK/packages only. No debug symbols/source paths in the candidate.
    & $sdk publish src/DataDiffExplorer.Desktop/DataDiffExplorer.Desktop.csproj -c Release -r win-x64 --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false -p:DebugType=None -p:DebugSymbols=false -o $payload
    if ($LASTEXITCODE) { throw 'Candidate publish failed' }
    # Native Skia/HarfBuzz packages ship optional PDBs even with DebugSymbols=false.
    # Remove only symbol files from this newly generated payload, never the NuGet cache.
    foreach ($symbol in Get-ChildItem $payload -File -Recurse -Filter *.pdb) {
        $symbolPath = [IO.Path]::GetFullPath($symbol.FullName)
        if (!$symbolPath.StartsWith($payload + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) { throw 'Symbol path escaped candidate payload' }
        Remove-Item -LiteralPath $symbolPath
    }
    Copy-Item -LiteralPath (Join-Path $repo 'LICENSE') -Destination (Join-Path $payload 'LICENSE')
    $notices = Join-Path $payload 'third-party'
    New-Item $notices -ItemType Directory | Out-Null
    $supplemental = Join-Path $notices 'supplemental'
    New-Item $supplemental -ItemType Directory | Out-Null
    foreach ($source in $sources) { Copy-Item -LiteralPath (Join-Path $noticeCache $source.name) -Destination $supplemental }
    $deps = Get-Content (Join-Path $payload 'DataDiffExplorer.Desktop.deps.json') -Raw | ConvertFrom-Json -AsHashtable
    $packages = @($deps.libraries.GetEnumerator() | Where-Object { $_.Value.type -eq 'package' } | ForEach-Object { $_.Key })
    $packages += 'Microsoft.NETCore.App.Runtime.win-x64/10.0.15'
    $packageIds = @($packages | Sort-Object -Unique)
    if (@(Compare-Object @($licenseReview.packages.package | Sort-Object) $packageIds).Count) { throw 'Dependency set changed; review third-party licenses before packaging' }
    foreach ($pin in $licenseReview.nativeBinaries) {
        $nativePath = Join-Path $payload $pin.path
        if (!(Test-Path -LiteralPath $nativePath) -or (Get-FileHash -LiteralPath $nativePath -Algorithm SHA256).Hash -ne $pin.sha256) { throw "Native binary changed; review notices: $($pin.path)" }
    }
    $inventory = foreach ($package in $packageIds) {
        $packageRoot = Join-Path $repo ('.tools/packages/' + $package.ToLowerInvariant())
        $reviewedPackage = @($licenseReview.packages | Where-Object package -eq $package)[0]
        $packageDigest = @(Get-ChildItem -LiteralPath $packageRoot -Filter '*.nupkg.sha512' -File)
        if ($packageDigest.Count -ne 1 -or (Get-Content -LiteralPath $packageDigest[0].FullName -Raw).Trim() -cne $reviewedPackage.nugetSha512) { throw "Package content changed; review notices: $package" }
        $archives = @(Get-ChildItem -LiteralPath $packageRoot -Filter '*.nupkg' -File)
        if ($archives.Count -ne 1) { throw "Prepared package archive missing: $package" }
        $stream = [IO.File]::OpenRead($archives[0].FullName); $sha = [Security.Cryptography.SHA512]::Create()
        try { $actualDigest = [Convert]::ToBase64String($sha.ComputeHash($stream)) }
        finally { $sha.Dispose(); $stream.Dispose() }
        if ($actualDigest -cne $reviewedPackage.nugetSha512) { throw "Package archive SHA512 mismatch: $package" }
        $packageDestination = Join-Path $notices $package
        New-Item $packageDestination -ItemType Directory -Force | Out-Null
        $files = @(Get-ChildItem $packageRoot -File -Recurse | Where-Object { $_.Name -match '(?i)license|notice|copying|copyright|\.nuspec$|\.nupkg\.sha512$' })
        foreach ($file in $files) {
            $relative = [IO.Path]::GetRelativePath($packageRoot, $file.FullName)
            $destination = Join-Path $packageDestination $relative
            New-Item (Split-Path $destination) -ItemType Directory -Force | Out-Null
            Copy-Item -LiteralPath $file.FullName -Destination $destination
        }
        [pscustomobject]@{ package = $package; suppliedNoticeFiles = @($files | Where-Object Name -NotMatch '\.nuspec$|\.nupkg\.sha512$' | ForEach-Object { [IO.Path]::GetRelativePath($packageRoot, $_.FullName).Replace('\','/') }); supplementalSource = if ($package -like 'Apache.Arrow*/*') { 'supplemental/Apache-Arrow-NOTICE.txt' } elseif ($package -like 'Avalonia.Angle.Windows.Natives/*') { 'supplemental/Angle-*' } elseif ($package -like 'Avalonia/*' -or $package -like 'Avalonia.*/*') { 'supplemental/Avalonia-*' } elseif ($package -like 'MicroCom.*/*') { 'supplemental/MicroCom-LICENSE.txt' } elseif ($package -like 'Tmds.*/*') { 'supplemental/Tmds-COPYING.txt' } else { $null } }
    }
    $inventory | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $notices 'packages.json') -Encoding utf8
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'candidate-notices.json') -Destination (Join-Path $notices 'supplemental-sources.json')
    Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'candidate-license-review.json') -Destination (Join-Path $notices 'review.json')
    Copy-Item -LiteralPath (Join-Path $repo 'docs/THIRD_PARTY_NOTICES.md') -Destination (Join-Path $payload 'THIRD_PARTY_NOTICES.md')
    Copy-Item -LiteralPath (Join-Path $repo 'docs/WINDOWS_DISTRIBUTION.md') -Destination (Join-Path $payload 'USER-GUIDE.txt')
    @"
DATA DIFF EXPLORER $version - WINDOWS X64 PORTABLE

Windows 11 x64 target. Extract the complete folder and launch DataDiffExplorer.Desktop.exe.
Self-contained .NET 10.0.15: no separately installed .NET runtime is required.
No installer, admin rights, registration, services, paid components or account required.
Preparation downloads are separate; execution uses bundled DuckDB/SQLite assets locally.

CSV/Parquet/SQLite/DuckDB schema and explicit-key inspection. Row diff: compatible flat DuckDB only.
JSON export: complete validated snapshot, at most 100000 differences / 256 MiB; never overwrite.
Bounded BLOB/Base64 and explicit UTC, local versioned DuckDB profiles with SHA256 evidence.
Category/changed-column filters and literal VARCHAR search (256 UTF-16 units); stable paging.
Export always includes the full snapshot, independently of review filters. Profiles contain metadata, not rows.
DECIMAL width <=28; temporal values 0001..9999; nested row diff and other formats remain unsupported.
Use only synthetic files for this candidate review. Keep inputs static and separate from output.
Open only trusted local files. Read-only mode does not sandbox malicious native file structures.

Project code: MIT; Copyright (c) 2026 Pablo Viqueira. See LICENSE. Third-party terms remain separate.
Third-party supplied notices and pinned supplemental licenses are in third-party/.
The pinned dependency/native notice review is in third-party/review.json; it is not legal advice or a link-level SBOM.
Each new candidate requires its own verification; publication authorization does not replace these checks.
See USER-GUIDE.txt for portable installation, manual update/rollback, offline use and limitations.
Release status and exact verification evidence are published with the download; version metadata alone is not an approval.
"@ | Set-Content (Join-Path $payload 'PACKAGE-README.txt') -Encoding utf8
    $manifest = @(Get-ChildItem $payload -File -Recurse | Sort-Object FullName | ForEach-Object { [pscustomobject]@{ path = [IO.Path]::GetRelativePath($payload, $_.FullName).Replace('\','/'); bytes = $_.Length; sha256 = (Get-FileHash -LiteralPath $_.FullName -Algorithm SHA256).Hash } })
    $manifest | ConvertTo-Json -Depth 4 | Set-Content (Join-Path $payload 'SHA256-MANIFEST.json') -Encoding utf8
    $zip = Join-Path $root "data-diff-explorer-$version-win-x64.zip"
    [IO.Compression.ZipFile]::CreateFromDirectory($payload, $zip, [IO.Compression.CompressionLevel]::Optimal, $false)
    $extracted = Join-Path $root 'extracted'
    [IO.Compression.ZipFile]::ExtractToDirectory($zip, $extracted)
    & (Join-Path $PSScriptRoot 'verify-package.ps1') -Directory $extracted -ExpectedManifestSha256 (Get-FileHash (Join-Path $payload 'SHA256-MANIFEST.json') -Algorithm SHA256).Hash
    $zipHash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash
    $report = [ordered]@{ version = $version; sourceCommit = $sourceCommit; projectLicense = 'MIT'; runtime = '10.0.15'; sdk = '10.0.404'; target = 'win-x64'; packageFiles = $manifest.Count + 1; uncompressedBytes = (Get-ChildItem $payload -File -Recurse | Measure-Object Length -Sum).Sum; zipBytes = (Get-Item $zip).Length; zipSha256 = $zipHash; manifestSha256 = (Get-FileHash (Join-Path $payload 'SHA256-MANIFEST.json')).Hash; roundTripVerified = $true; cleanMachineVerified = $false; redistributionApproved = $false; thirdPartyAuditComplete = $true; thirdPartyAuditScope = $licenseReview.scope }
    $report | ConvertTo-Json | Set-Content (Join-Path $root 'candidate.json') -Encoding utf8
    "$zipHash  $([IO.Path]::GetFileName($zip))" | Set-Content (Join-Path $root 'SHA256SUMS.txt') -Encoding utf8
    $report | ConvertTo-Json
    Write-Output "Candidate directory: $root"
} finally { Pop-Location }
