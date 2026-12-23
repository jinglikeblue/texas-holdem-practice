# Validate a complete x64 Unity distribution *before* changing a public directory.
# Release builds stage this file in WebGL/downloads. A launcher alone cannot pass.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$WebRoot,
    [Parameter(Mandatory)][string]$Package,
    [Parameter(Mandatory)][ValidatePattern('^\d+\.\d+\.\d+$')][string]$Version,
    [switch]$VerifyOnly
)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$filename = "HoldemPractice-$Version-Windows-x64.zip"
$inputFile = Get-Item -LiteralPath $Package
$root = Get-Item -LiteralPath $WebRoot
if (!$root.PSIsContainer -or $inputFile.PSIsContainer -or $inputFile.Name -cne $filename -or
    $inputFile.Length -gt 1GB -or $inputFile.Attributes -band [IO.FileAttributes]::ReparsePoint -or
    $root.Attributes -band [IO.FileAttributes]::ReparsePoint) { throw "Unexpected package or web path: $Package" }
$versionTag = 'productVersion: "' + $Version + '"'
if (!([IO.File]::ReadAllText((Join-Path $root.FullName 'index.html'))).Contains($versionTag)) {
    throw 'Wrong staged WebGL version'
}

function Read-PackageBytes([string]$Key) {
    $part = $entries[$Key]
    if (!$part -or $part.Length -gt 5MB) { throw "Invalid entry: $Key" }
    $stream = $part.Open()
    $content = [IO.MemoryStream]::new()
    try { $stream.CopyTo($content); return ,$content.ToArray() }
    finally { $content.Dispose(); $stream.Dispose() }
}

$zip = [IO.Compression.ZipFile]::OpenRead($inputFile.FullName)
try {
    $entries = @{}
    $prefix = 'HoldemPractice/'
    $data = $prefix + 'HoldemPractice_Data/'
    $server = $data + 'RoomServer/'
    $total = 0L
    foreach ($entry in $zip.Entries) {
        $key = $entry.FullName
        if (!$key.StartsWith($prefix,[StringComparison]::Ordinal) -or $key -match '[:\\]|(^|/)\.\.?(/|$)|/downloads/|/Backups/|/profits\.jsonl$' -or
            $entries.ContainsKey($key)) { throw "Unsafe, duplicate or recursive entry: $key" }
        if ($key.EndsWith('/')) { continue }
        $total += $entry.Length
        if ($total -gt 3GB -or $entry.Length -le 0) { throw "Invalid ZIP size: $key" }
        $entries.Add($key,$entry)
    }
    foreach ($key in "$($prefix)HoldemPractice.exe","$($prefix)UnityPlayer.dll","$($prefix)Start-LAN.cmd",
        "$($prefix)MonoBleedingEdge/EmbedRuntime/mono-2.0-bdwgc.dll","$($data)globalgamemanagers",
        "$($data)Managed/Assembly-CSharp.dll","$($data)resources.assets","$($server)Holdem.RoomServer.exe",
        "$($server)Holdem.RoomServer.dll","$($server)Holdem.RoomServer.runtimeconfig.json",
        "$($server)coreclr.dll","$($server)QRCoder.dll","$($server)wwwroot/index.html") {
        if (!$entries.ContainsKey($key)) { throw "Missing Windows runtime entry: $key" }
    }
    if ([Version]$Version -ge [Version]'0.9.14') {
        if (!$entries.ContainsKey($prefix + '局域网开服.exe')) { throw 'Missing desktop LAN launcher' }
        foreach ($dep in 'Holdem.RoomServer.Console.exe','Microsoft.Data.Sqlite.dll','SQLitePCLRaw.core.dll','SQLitePCLRaw.provider.winsqlite3.dll','licenses/SQLite-NOTICES.txt') {
            if (!$entries.ContainsKey($server + $dep)) { throw "Missing leaderboard runtime entry: $dep" }
        }
    }
    if ([Version]$Version -ge [Version]'0.9.22') {
        # The Windows download must include the same verified HTTPS/WSS library used during acceptance.
        . "$PSScriptRoot/WindowsTransport.ps1"
        $spec = $transportSpec
        $module = Read-PackageBytes ($data + 'Plugins/x86_64/HoldemCurl.dll')
        $hash = [Security.Cryptography.SHA256]::Create()
        try { $digest = [BitConverter]::ToString($hash.ComputeHash($module)).Replace('-', '') }
        finally { $hash.Dispose() }
        $notices = [Text.Encoding]::UTF8.GetString((Read-PackageBytes ($data + 'Plugins/HoldemCurl-NOTICES.txt')))
        if ($digest -ne $spec.LibrarySHA256 -or !$notices.Contains('dep/libressl/COPYING.txt') -or
            !$notices.Contains("curl-$($spec.Version)-win64-mingw/COPYING.txt")) { throw 'Invalid Windows HTTPS/WSS runtime' }
    }
    $exe = Read-PackageBytes ($prefix + 'HoldemPractice.exe')
    $offset = [BitConverter]::ToInt32($exe,0x3c)
    if ([BitConverter]::ToUInt16($exe,0) -ne 0x5a4d -or [BitConverter]::ToInt32($exe,$offset) -ne 0x4550 -or
        [BitConverter]::ToUInt16($exe,$offset+4) -ne 0x8664) { throw 'Not a Windows x64 player' }
    $config = Read-PackageBytes ($data + 'globalgamemanagers')
    $marker = [BitConverter]::GetBytes([int]$Version.Length) + [Text.Encoding]::ASCII.GetBytes($Version)
    $encoding = [Text.Encoding]::GetEncoding(28591)
    if (!$encoding.GetString($config).Contains($encoding.GetString($marker))) { throw 'Unexpected Unity player version' }
    $web = [Text.Encoding]::UTF8.GetString((Read-PackageBytes ($server + 'wwwroot/index.html')))
    $deps = [Text.Encoding]::UTF8.GetString((Read-PackageBytes ($server + 'Holdem.RoomServer.deps.json')))
    if (!$web.Contains($versionTag) -or !$deps.Contains('"Holdem.RoomServer/' + $Version + '"')) {
        throw 'Embedded server/website version mismatch'
    }
    foreach ($name in 'WebGL.loader.js','WebGL.data.unityweb','WebGL.wasm.unityweb','WebGL.framework.js.unityweb','holdem-icon.png') {
        $asset = $server + 'wwwroot/Build/' + $name
        if (!$entries.ContainsKey($asset) -or !(Test-Path -LiteralPath "$WebRoot/Build/$name" -PathType Leaf)) {
            throw "Missing browser asset: $name"
        }
    }
    # Read all compressed streams to catch truncation before replacing a working release.
    foreach ($entry in $entries.Values) {
        $inputStream = $entry.Open()
        try { $inputStream.CopyTo([IO.Stream]::Null) } finally { $inputStream.Dispose() }
    }
    $digest = (Get-FileHash -LiteralPath $inputFile.FullName -Algorithm SHA256).Hash
    if (!$VerifyOnly) {
        $out = Join-Path $root.FullName 'downloads'
        if (!(Test-Path -LiteralPath $out)) { $null = [IO.Directory]::CreateDirectory($out) }
        $dest = Join-Path $out $filename
        foreach ($path in $out,$dest) {
            if ((Test-Path -LiteralPath $path) -and ((Get-Item -LiteralPath $path -Force).Attributes -band [IO.FileAttributes]::ReparsePoint)) {
                throw "Linked destination: $path"
            }
        }
        $temp = Join-Path $out ('.' + [Guid]::NewGuid().ToString('N') + '.tmp')
        [IO.File]::Copy($inputFile.FullName,$temp,$false)
        if ((Get-FileHash -LiteralPath $temp -Algorithm SHA256).Hash -ne $digest) { throw 'ZIP copy verification failed' }
        if ([IO.File]::Exists($dest)) { [IO.File]::Replace($temp,$dest,[NullString]::Value) }
        else { [IO.File]::Move($temp,$dest) }
    }
    Write-Output "PASS Windows x64 $Version, $($entries.Count) files, $($inputFile.Length) bytes, SHA256 $digest"
} finally { $zip.Dispose() }
