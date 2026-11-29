param([ValidateRange(300000,10000000)][int]$Rows = 1000000)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path (Join-Path $PSScriptRoot '../..')).Path
$sdk = Join-Path $repo '.tools/dotnet/dotnet.exe'
$binary = Join-Path $PSScriptRoot 'bin/Release/net10.0/Spike.dll'
if (!(Test-Path $sdk) -or !(Test-Path $binary)) { throw 'Run prepare.ps1 first (network required only during preparation).' }
& $sdk $binary run $Rows
if ($LASTEXITCODE) { throw 'Spike validation failed; inspect the latest artifacts/runs/*/results.json if present.' }
