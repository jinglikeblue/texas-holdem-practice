# Update the stable Windows entry only for real releases within this project's Builds tree.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$PlayerPath)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$builds = [IO.Path]::GetFullPath((Join-Path $project 'Builds'))
$player = (Get-Item -LiteralPath $PlayerPath -ErrorAction Stop).FullName
$prefix = $builds + [IO.Path]::DirectorySeparatorChar
$entry = Join-Path $builds 'HoldemPractice.exe'
if (!$player.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) -or $player -eq $entry) { return }

$folder = Split-Path -Parent $player
$data = Join-Path $folder ([IO.Path]::GetFileNameWithoutExtension($player) + '_Data')
$hostDir = Join-Path $data 'RoomServer'
foreach ($item in $player, "$folder/UnityPlayer.dll", "$data/globalgamemanagers", "$hostDir/Holdem.RoomServer.exe") {
    if (!(Test-Path -LiteralPath $item -PathType Leaf)) { throw "Incomplete Windows release: $item" }
}
if (Test-Path -LiteralPath "$builds/HoldemPractice_Data") { throw 'The Builds root already contains a Unity player.' }

# Build off to the side. Replacing the published entry is the very last operation.
$work = (New-Item -Path "$project/Library/PCEntry" -ItemType Directory -Force).FullName
$relative = $player.Substring($prefix.Length).Replace('/', '\')
$pathResource = Join-Path $work 'player.txt'
$iconPath = Join-Path $work 'game.ico'
$source = Join-Path $PSScriptRoot 'PCLauncher.cs'
[IO.File]::WriteAllText($pathResource, $relative, [Text.UTF8Encoding]::new($false))
$next = Join-Path $work 'HoldemPractice.exe'
$compiler = if ($env:OS -eq 'Windows_NT') {
    Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
} else { 'mcs' }
$options = @('/nologo','/target:winexe','/optimize+','/codepage:65001','/reference:System.Windows.Forms.dll',
    "/resource:$pathResource,PlayerPath","/out:$next")

# Reuse the exported 256px game icon as a PNG-backed Windows icon.
$png = Join-Path $hostDir 'wwwroot/Build/holdem-icon.png'
if (Test-Path -LiteralPath $png -PathType Leaf) {
    $image = [IO.File]::ReadAllBytes($png)
    $header = [byte[]](0,0,1,0,1,0, 0,0,0,0,1,0,32,0)
    [IO.File]::WriteAllBytes($iconPath, $header + [BitConverter]::GetBytes($image.Length) +
        [BitConverter]::GetBytes([int]22) + $image)
    $options += "/win32icon:$iconPath"
} elseif ($env:OS -eq 'Windows_NT') {
    Add-Type -AssemblyName System.Drawing
    $icon = [Drawing.Icon]::ExtractAssociatedIcon($player)
    $stream = [IO.File]::Create($iconPath)
    try { $icon.Save($stream) } finally { $stream.Dispose(); $icon.Dispose() }
    $options += "/win32icon:$iconPath"
}
& $compiler @options $source
if ($LASTEXITCODE -ne 0) { throw 'Unable to build the Windows launch entry.' }
if (Test-Path -LiteralPath $entry) {
    [IO.File]::Replace($next, $entry, "$work/previous.exe")
} else {
    [IO.File]::Move($next, $entry)
}
Write-Output "PC entry: $entry -> $relative"
