#requires -Version 7.0
$ErrorActionPreference='Stop'
Set-StrictMode -Version Latest
$repo=(Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$run=Join-Path $repo ('.tools/verifier-fixtures/'+[DateTime]::UtcNow.ToString('yyyyMMddTHHmmssfff'))
$payload=Join-Path $run 'payload';New-Item $payload -ItemType Directory | Out-Null
$verifier=Join-Path $PSScriptRoot 'verify-package.ps1'
$data=Join-Path $payload 'data.txt';[IO.File]::WriteAllText($data,'synthetic payload',[Text.UTF8Encoding]::new($false))
$manifest=Join-Path $payload 'SHA256-MANIFEST.json'
$entry=[ordered]@{path='data.txt';bytes=(Get-Item $data).Length;sha256=(Get-FileHash $data -Algorithm SHA256).Hash}
function Manifest($items){ConvertTo-Json -InputObject @($items) -Depth 4 | Set-Content -LiteralPath $manifest -Encoding utf8;return (Get-FileHash $manifest -Algorithm SHA256).Hash}
$hash=Manifest @($entry)
$results=[Collections.Generic.List[object]]::new()
& $verifier -Directory $payload -ExpectedManifestSha256 $hash | Out-Null
$results.Add(@{case='valid exact package';passed=$true})
function Reject($name,$pattern,$digest=$hash,$directory=$payload){
    $rejected=$false
    try {& $verifier -Directory $directory -ExpectedManifestSha256 $digest | Out-Null}
    catch {if($_.Exception.Message -notmatch $pattern){throw};$rejected=$true}
    if(!$rejected){throw "Verifier accepted adversarial case: $name"}
    $results.Add(@{case=$name;passed=$true})
}
Reject 'wrong external manifest hash' 'Manifest SHA256 mismatch' ('0'*64)
[IO.File]::WriteAllText($data,'tampered payload',[Text.UTF8Encoding]::new($false));Reject 'tampered payload' 'entry size/SHA256 mismatch'
[IO.File]::WriteAllText($data,'synthetic payload',[Text.UTF8Encoding]::new($false))
$extra=Join-Path $payload 'extra.txt';[IO.File]::WriteAllText($extra,'own synthetic extra');Reject 'unexpected file' 'Unexpected file';[IO.File]::Delete($extra)
$held=Join-Path $run 'held-data.txt';[IO.File]::Move($data,$held);Reject 'missing file' 'Missing package entry';[IO.File]::Move($held,$data)
$unsafe=Manifest @(@{path='../outside.txt';bytes=0;sha256='0'*64});Reject 'path traversal' 'Unsafe manifest relative path' $unsafe
$duplicate=Manifest @($entry,$entry);Reject 'duplicate manifest entry' 'Duplicate manifest path' $duplicate
$hash=Manifest @($entry)
$link=Join-Path $run 'linked-payload';New-Item -ItemType Junction -Path $link -Target $payload | Out-Null
try {Reject 'junction root' 'Linked/offline directory rejected' $hash $link}
finally {if((Get-Item -LiteralPath $link).Attributes -band [IO.FileAttributes]::ReparsePoint){[IO.Directory]::Delete($link)}else{throw 'Own fixture link changed; refuse cleanup'}}
& $verifier -Directory $payload -ExpectedManifestSha256 $hash | Out-Null
$proof=[ordered]@{date=[DateTime]::UtcNow.ToString('yyyy-MM-dd');cases=$results;passed=$results.Count;failed=0;scope='Synthetic local package only; standard Windows NTFS junction, no admin or global settings'}
$proof | ConvertTo-Json -Depth 6 | Set-Content (Join-Path $run 'results.json') -Encoding utf8
$proof | ConvertTo-Json -Depth 6
Write-Output "Results: $(Join-Path $run 'results.json')"
