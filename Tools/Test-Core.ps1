# Compile the same rule files as Unity without opening a scene or installing a .NET SDK.
param([string]$EditorRoot)
$ErrorActionPreference = "Stop"
$project = Split-Path -Parent $PSScriptRoot
if (-not $EditorRoot) {
    $version = ((Get-Content "$project/ProjectSettings/ProjectVersion.txt" -First 1) -split ' ')[1]
    $EditorRoot = "C:/Program Files/Unity $version/Editor"
    if (-not (Test-Path $EditorRoot)) { $EditorRoot = "C:/Program Files/Unity/Hub/Editor/$version/Editor" }
}
$monoRoot = Join-Path $EditorRoot "Data/MonoBleedingEdge"
$mono = Join-Path $monoRoot "bin/mono.exe"
$compiler = Join-Path $monoRoot "lib/mono/4.5/mcs.exe"
$work = New-Item -ItemType Directory -Path "$project/Library/HoldemChecks" -Force
$files = (Get-ChildItem "$project/Assets/Holdem/Core/" -Filter '*.cs').FullName
$target = Join-Path $work.FullName "CoreChecks.exe"
& $mono $compiler "-langversion:latest" "-optimize+" "-out:$target" @files "$project/Tools/CoreChecks.cs"
if ($LASTEXITCODE -ne 0) { throw "Rule compilation failed." }
& $mono $target
if ($LASTEXITCODE -ne 0) { throw "Rule verification failed." }

# Run the actual table geometry with Unity's managed maths types. No scene,
# renderer, profile, service or editor session is needed.
$engine = Join-Path $EditorRoot 'Data/Managed/UnityEngine'
$layout = Join-Path $work.FullName 'TableLayoutChecks.exe'
$facade = Join-Path $monoRoot 'lib/mono/4.5/Facades/netstandard.dll'
& $mono $compiler '-langversion:latest' '-optimize+' "-r:$target" "-r:$facade" "-r:$engine/UnityEngine.CoreModule.dll" "-out:$layout" `
    "$project/Assets/Holdem/Runtime/TableLayout.cs" "$project/Tools/TableLayoutChecks.cs"
if ($LASTEXITCODE -ne 0) { throw 'Layout compilation failed.' }
$previousPath = $env:MONO_PATH
try {
    $env:MONO_PATH = $engine
    & $mono $layout
    if ($LASTEXITCODE -ne 0) { throw 'Table layout verification failed.' }
} finally {
    $env:MONO_PATH = $previousPath
}
