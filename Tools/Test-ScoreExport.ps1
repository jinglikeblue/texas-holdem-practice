# Compile the game's real encoder and clipboard implementation in an isolated
# test process. Optional pairs of PNG / DIB paths come from synthetic reports.
[CmdletBinding()]
param([string[]]$Reports=@())
$ErrorActionPreference='Stop'
$root=Split-Path -Parent $PSScriptRoot
$version=((Get-Content -LiteralPath "$root/ProjectSettings/ProjectVersion.txt" -First 1) -split ' ')[1]
$bin="C:/Program Files/Unity $version/Editor/Data/MonoBleedingEdge"
if (!(Test-Path -LiteralPath $bin)) { $bin="C:/Program Files/Unity/Hub/Editor/$version/Editor/Data/MonoBleedingEdge" }
$mono="$bin/bin/mono.exe"
$source="$root/Assets/Holdem/Runtime"
$output=(New-Item -Path "$root/Library/HoldemChecks" -ItemType Directory -Force).FullName + '\ScoreExportChecks.exe'
& $mono "$bin/lib/mono/4.5/mcs.exe" -langversion:latest -define:UNITY_STANDALONE_WIN -optimize+ "-out:$output" "$source/ScorePng.cs" "$source/WindowsScoreExport.cs" "$PSScriptRoot/ScoreExportChecks.cs"
if($LASTEXITCODE){throw 'Clipboard fixture did not compile'}
& $mono $output @Reports
if($LASTEXITCODE){throw 'Clipboard checks failed'}
