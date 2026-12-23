# Bundle one private x64 library plus its notices. Never execute package tools
# or add a certificate to the Windows trust store during the build.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$PlayerData,
    [string]$Cache = $env:HOLDEM_CURL_CACHE
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
. "$PSScriptRoot/WindowsTransport.ps1"
$spec = $transportSpec
$version = $spec.Version
$name = "curl-$version-win64-mingw"
if (!$Cache) { $Cache = Join-Path (Split-Path -Parent $PSScriptRoot) 'Library/HoldemCurl' }
$root = Get-Item -LiteralPath $PlayerData
if (!$root.PSIsContainer -or $root.Name -notlike '*_Data' -or $root.Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw 'Expected a Windows player data directory'
}
$null = New-Item -Path $Cache -ItemType Directory -Force
$source = Join-Path $Cache "$name.zip"
if (!(Test-Path -LiteralPath $source)) {
    $partial = Join-Path $Cache ([Guid]::NewGuid().ToString('N') + '.partial')
    Invoke-WebRequest -UseBasicParsing -Uri "https://curl.se/windows/dl-$version/$name.zip" -OutFile $partial -TimeoutSec 120
    if ((Get-HoldemTransportDigest $partial) -ne $spec.ArchiveSHA256) {
        throw 'Unexpected curl distribution digest'
    }
    [IO.File]::Move($partial, $source)
}
if ((Get-HoldemTransportDigest $source) -ne $spec.ArchiveSHA256) {
    throw 'Unexpected cached curl distribution digest'
}
$plugins = Join-Path $root.FullName 'Plugins'
$native = Join-Path $plugins 'x86_64'
$dest = Join-Path $native 'HoldemCurl.dll'
$notice = Join-Path $plugins 'HoldemCurl-NOTICES.txt'
foreach ($path in $plugins,$native,$dest,$notice) {
    if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
        throw "Unexpected link in player plugins: $path"
    }
}
$null = [IO.Directory]::CreateDirectory($native)
$zip = [IO.Compression.ZipFile]::OpenRead($source)
try {
    $entry = $zip.GetEntry("$name/bin/libcurl-x64.dll")
    if (!$entry -or $entry.Length -gt 5MB) { throw 'Missing Windows x64 transport' }
    $bytes = [IO.MemoryStream]::new()
    $stream = $entry.Open()
    try { $stream.CopyTo($bytes); $module = $bytes.ToArray() }
    finally { $stream.Dispose(); $bytes.Dispose() }
    $hash = [Security.Cryptography.SHA256]::Create()
    try { $digest = [BitConverter]::ToString($hash.ComputeHash($module)).Replace('-', '') }
    finally { $hash.Dispose() }
    if ($digest -ne $spec.LibrarySHA256) { throw 'Unexpected transport library digest' }

    $text = [Text.StringBuilder]::new()
    $null = $text.AppendLine("$name | https://curl.se/windows/")
    foreach ($item in $zip.Entries) {
        if ($item.FullName -notmatch '/(COPYING|LICENSE)\.(txt|md)$') { continue }
        $reader = [IO.StreamReader]::new($item.Open(), [Text.Encoding]::UTF8)
        try {
            $null = $text.AppendLine().AppendLine($item.FullName).AppendLine($reader.ReadToEnd())
        } finally { $reader.Dispose() }
    }
    if (!$text.ToString().Contains("$name/COPYING.txt") -or !$text.ToString().Contains('dep/libressl/COPYING.txt')) {
        throw 'Missing third-party license notices'
    }
    [IO.File]::WriteAllText($notice, $text.ToString(), [Text.UTF8Encoding]::new($false))
    [IO.File]::WriteAllBytes($dest, $module)
    Write-Output "Windows HTTPS/WSS support verified ($version)"
} finally { $zip.Dispose() }
