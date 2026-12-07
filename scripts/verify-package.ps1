#requires -Version 5.1
param(
    [Parameter(Mandatory=$true)][string]$Directory,
    [Parameter(Mandatory=$true)][ValidatePattern('^[0-9A-Fa-f]{64}$')][string]$ExpectedManifestSha256
)
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
if(![IO.Path]::IsPathRooted($Directory)){throw 'Use an absolute local package directory'}
$root=[IO.Path]::GetFullPath($Directory).TrimEnd([IO.Path]::DirectorySeparatorChar)
if($root.StartsWith('\\') -or $root.IndexOf(':',2) -ge 0 -or (New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($root))).DriveType -eq 'Network'){throw 'Remote/device/alternate-stream paths are unsupported'}
$ancestors=New-Object 'Collections.Generic.Stack[IO.DirectoryInfo]'
for($dir=New-Object IO.DirectoryInfo $root; $null -ne $dir; $dir=$dir.Parent){$ancestors.Push($dir)}
while($ancestors.Count){$dir=$ancestors.Pop();$attributes=$dir.Attributes;if([int]$attributes -eq -1){throw 'Package directory missing'};if(($attributes -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Offline)) -ne 0){throw 'Linked/offline directory rejected'}}
$manifestPath=Join-Path $root 'SHA256-MANIFEST.json'
$manifestFile=Get-Item -LiteralPath $manifestPath
if(($manifestFile.Attributes -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Offline)) -ne 0 -or $manifestFile.Length -gt 2097152){throw 'Manifest must be a bounded regular local file'}
if((Get-FileHash -LiteralPath $manifestPath -Algorithm SHA256).Hash -ne $ExpectedManifestSha256){throw 'Manifest SHA256 mismatch'}
$manifest=@(Get-Content -LiteralPath $manifestPath -Raw | ConvertFrom-Json)
if($manifest.Count -lt 1 -or $manifest.Count -gt 5000){throw 'Manifest entry count outside contract'}
$expected=New-Object 'Collections.Generic.Dictionary[string,object]' ([StringComparer]::OrdinalIgnoreCase)
foreach($entry in $manifest){
    $name=[string]$entry.path
    if([string]::IsNullOrWhiteSpace($name) -or [IO.Path]::IsPathRooted($name) -or $name.Contains(':') -or @($name -split '[\\/]' | Where-Object {$_ -in @('','..','.')}).Count -or $name -ieq 'SHA256-MANIFEST.json'){throw 'Unsafe manifest relative path'}
    if($expected.ContainsKey($name)){throw 'Duplicate manifest path'}
    if([long]$entry.bytes -lt 0 -or [string]$entry.sha256 -notmatch '^[0-9A-Fa-f]{64}$'){throw 'Invalid entry evidence'}
    $expected.Add($name.Replace('\','/'),$entry)
}
$stack=New-Object 'Collections.Generic.Stack[string]';$stack.Push($root);$seen=0
while($stack.Count){
    foreach($item in Get-ChildItem -LiteralPath $stack.Pop() -Force){
        if(($item.Attributes -band ([IO.FileAttributes]::ReparsePoint -bor [IO.FileAttributes]::Offline)) -ne 0){throw 'Linked/offline package entry rejected'}
        if($item.PSIsContainer){$stack.Push($item.FullName);continue}
        $relative=$item.FullName.Substring($root.Length+1).Replace('\','/')
        if($relative -ieq 'SHA256-MANIFEST.json'){continue}
        if(!$expected.ContainsKey($relative)){throw 'Unexpected file in package'}
        $entry=$expected[$relative]
        if($item.Length -ne [long]$entry.bytes -or (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash -ne $entry.sha256){throw 'Package entry size/SHA256 mismatch'}
        $seen++
    }
}
if($seen -ne $expected.Count){throw 'Missing package entry'}
[ordered]@{verified=$true;files=$seen+1;manifestSha256=$ExpectedManifestSha256.ToUpperInvariant()} | ConvertTo-Json -Compress
