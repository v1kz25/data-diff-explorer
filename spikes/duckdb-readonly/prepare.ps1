$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$tools = Join-Path $repo '.tools'
$sdk = Join-Path $tools 'dotnet/dotnet.exe'
New-Item -ItemType Directory -Force $tools | Out-Null
$env:DOTNET_CLI_HOME = Join-Path $tools 'dotnet-home'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'
$env:DOTNET_GENERATE_ASPNET_CERTIFICATE = 'false'
$env:NUGET_PACKAGES = Join-Path $tools 'packages'
if (!(Test-Path $sdk)) {
    $archive = Join-Path $tools 'sdk.zip'
    Invoke-WebRequest 'https://builds.dotnet.microsoft.com/dotnet/Sdk/10.0.404/dotnet-sdk-10.0.404-win-x64.zip' -OutFile $archive
    $expected = '330ddd2665b43cd2e428216a0d8ea1ac7bb19b5434fdc530e62010dc3b52823a620bf95489d628e1ed6f5122401793ee4887cca4a019122361a1231497f632ee'
    if ((Get-FileHash $archive -Algorithm SHA512).Hash -ne $expected) { throw 'SDK SHA512 mismatch' }
    Expand-Archive $archive -DestinationPath (Join-Path $tools 'dotnet')
}
Push-Location $PSScriptRoot
try {
    & $sdk restore Spike.csproj --locked-mode --configfile NuGet.Config
    if ($LASTEXITCODE) { throw 'Restore failed' }
    & $sdk build Spike.csproj -c Release --no-restore
    if ($LASTEXITCODE) { throw 'Build failed' }
    & $sdk (Join-Path $PSScriptRoot 'bin/Release/net10.0/Spike.dll') prepare
    if ($LASTEXITCODE) { throw 'Extension preparation failed' }
} finally { Pop-Location }
