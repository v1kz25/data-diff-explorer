param([ValidateSet('prepare','test','run','publish')][string]$Task = 'test')
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$tools = Join-Path $repo '.tools'
$sdk = Join-Path $tools 'dotnet/dotnet.exe'
$env:DOTNET_CLI_HOME = Join-Path $tools 'dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:TESTINGPLATFORM_TELEMETRY_OPTOUT = '1'
$env:NUGET_PACKAGES = Join-Path $tools 'packages'
if (!(Test-Path $sdk)) {
    if ($Task -ne 'prepare') { throw 'Run scripts/dev.ps1 prepare first.' }
    New-Item -ItemType Directory -Force $tools | Out-Null
    $archive = Join-Path $tools 'sdk.zip'
    Invoke-WebRequest 'https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip' -OutFile $archive
    $expected = '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
    if ((Get-FileHash $archive -Algorithm SHA512).Hash -ne $expected) { throw 'SDK SHA512 mismatch' }
    Expand-Archive $archive -DestinationPath (Join-Path $tools 'dotnet')
}
Push-Location $repo
try {
    switch ($Task) {
        prepare {
            & $sdk restore DataDiffExplorer.slnx --locked-mode --configfile NuGet.Config --disable-parallel -m:1 -nodeReuse:false
            if ($LASTEXITCODE) { throw 'Restore failed' }
            & $sdk build tools/ReaderSetup/ReaderSetup.csproj -c Release --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false
            if ($LASTEXITCODE) { throw 'Reader setup build failed' }
            & $sdk tools/ReaderSetup/bin/Release/net10.0/ReaderSetup.dll prepare
        }
        test {
            & $sdk build DataDiffExplorer.slnx -c Release --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false
            if ($LASTEXITCODE) { throw 'Build failed' }
            & $sdk test tests/DataDiffExplorer.Tests/DataDiffExplorer.Tests.csproj -c Release --no-build --no-restore -m:1 -nodeReuse:false
        }
        run { & $sdk src/DataDiffExplorer.Desktop/bin/Release/net10.0/DataDiffExplorer.Desktop.dll }
        publish {
            & $sdk publish src/DataDiffExplorer.Desktop/DataDiffExplorer.Desktop.csproj -c Release -r win-x64 --self-contained true --no-restore -m:1 -p:UseSharedCompilation=false -nodeReuse:false -o .tools/publish/win-x64
        }
    }
    if ($LASTEXITCODE) { throw "Task '$Task' failed ($LASTEXITCODE)." }
} finally { Pop-Location }
