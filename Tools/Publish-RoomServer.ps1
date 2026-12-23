# Unity runs -WindowsOnly automatically. Use -ServerOnly for an independent cloud deployment.
[CmdletBinding()]
param(
    [string]$WindowsRoot = "Builds/Windows",
    [string]$WebRoot = "Builds/WebGL",
    [string]$ServerRoot = "Builds/Server",
    [string]$PlayerName = "HoldemPractice",
    [string]$PlayerVersion,
    [switch]$WindowsOnly,
    [switch]$ServerOnly,
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
# The .NET SDK caches its apphost. Confirm the PE subsystem at the point of
# distribution so a console build cannot be mistaken for the tray executable.
function Assert-RoomSubsystem([string]$File, [int]$Expected) {
    $bytes = [IO.File]::ReadAllBytes((Resolve-Path -LiteralPath $File).Path)
    $header = [BitConverter]::ToInt32($bytes, 60)
    if ([BitConverter]::ToUInt16($bytes,$header+92) -ne $Expected) { throw "Incorrect Windows subsystem in $File" }
}
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $project = 'Server/Holdem.RoomServer.csproj'
    if ($WindowsOnly -and $ServerOnly) { throw 'Select one publish target or omit both switches.' }
    $version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
    if ($PlayerVersion -and $version -ne $PlayerVersion) { throw "Unity $PlayerVersion and server $version must match." }

    # A fresh PC-only checkout can host native players. Never bundle a stale or partial web client.
    $webReady = $false
    if (Test-Path -LiteralPath "$WebRoot/index.html" -PathType Leaf) {
        $index = Get-Content -LiteralPath "$WebRoot/index.html" -Raw -Encoding UTF8
        $webReady = $index.Contains('productVersion: "' + $version + '"')
        foreach ($pattern in '*.loader.js','*.data.unityweb','*.wasm.unityweb','*.framework.js.unityweb','holdem-icon.png') {
            if (!(Get-ChildItem -LiteralPath "$WebRoot/Build" -File -Filter $pattern -ErrorAction SilentlyContinue)) { $webReady = $false }
        }
    }
    if (!$webReady) {
        if (!$WindowsOnly) { throw "Build WebGL $version first." }
        Write-Warning "No matching WebGL $version build. Bundling the native room host only."
    }

    $common = @('publish',$project,'-c','Release','-p:DebugType=None','-p:DisableTransitiveFrameworkReferenceDownloads=true')
    if ($NoRestore) { $common += '--no-restore' }
    $targets = @()
    if (!$ServerOnly) {
        if ($PlayerName -ne [IO.Path]::GetFileName($PlayerName) -or
            !(Test-Path -LiteralPath "$WindowsRoot/$PlayerName.exe" -PathType Leaf) -or
            !(Test-Path -LiteralPath "$WindowsRoot/${PlayerName}_Data" -PathType Container)) { throw 'Build Windows first.' }
        $hostRoot = Join-Path $WindowsRoot "${PlayerName}_Data/RoomServer"
        if (!$webReady -and (Test-Path -LiteralPath "$hostRoot/wwwroot")) {
            throw "Rebuild WebGL $version or select an empty Windows output folder to avoid shipping stale files."
        }
        # Both apphosts resolve the same self-contained DLL and runtime. The
        # CLI is a separate console build, never a hidden background shell.
        $consoleRoot = Join-Path (Get-Location) 'Library/HoldemPublish/RoomConsole'
        & dotnet @common -r win-x64 --self-contained true -p:HoldemConsole=true -p:IntermediateOutputPath=obj/ConsoleHost/ -p:OutputPath=bin/ConsoleHost/ -o $consoleRoot
        if ($LASTEXITCODE -ne 0) { throw 'Room console publish failed.' }
        & dotnet @common -r win-x64 --self-contained true -p:IntermediateOutputPath=obj/TrayHost/ -p:OutputPath=bin/TrayHost/ -o $hostRoot
        if ($LASTEXITCODE -ne 0) { throw 'Windows room service publish failed.' }
        Copy-Item -LiteralPath "$consoleRoot/Holdem.RoomServer.exe" -Destination "$hostRoot/Holdem.RoomServer.Console.exe" -Force
        Assert-RoomSubsystem "$hostRoot/Holdem.RoomServer.exe" 2
        Assert-RoomSubsystem "$hostRoot/Holdem.RoomServer.Console.exe" 3
        $targets += $hostRoot
        if ($PlayerName -eq 'HoldemPractice') {
            Copy-Item -LiteralPath 'Server/deploy/Start-LAN.cmd' -Destination $WindowsRoot -Force
            $launcher = Join-Path $WindowsRoot '局域网开服.exe'
            $source = (Resolve-Path -LiteralPath 'Tools/RoomLanLauncher.cs').Path
            $icon = (Resolve-Path -LiteralPath 'Server/RoomServer.ico').Path
            if ($env:OS -eq 'Windows_NT') {
                $compiler = Join-Path $env:WINDIR 'Microsoft.NET/Framework64/v4.0.30319/csc.exe'
                & $compiler /nologo /target:winexe /optimize+ /codepage:65001 /reference:System.Windows.Forms.dll "/win32icon:$icon" "/out:$launcher" $source
            } else {
                & mcs -target:winexe -optimize+ -r:System.Windows.Forms -win32icon:Server/RoomServer.ico "-out:$launcher" $source
            }
            if ($LASTEXITCODE -ne 0) { throw 'LAN launcher compilation failed.' }
            Assert-RoomSubsystem $launcher 2
        }
        Copy-Item -LiteralPath 'Documents/联机使用说明.html' -Destination $WindowsRoot -Force
    }
    if (!$WindowsOnly) {
        & dotnet @common --no-self-contained -p:UseAppHost=false -o $ServerRoot
        if ($LASTEXITCODE -ne 0) { throw 'Portable room service publish failed.' }
        $targets += $ServerRoot
        Copy-Item -LiteralPath 'Server/deploy/nginx.conf.example','Server/deploy/holdem.service.example','Documents/联机使用说明.html' -Destination $ServerRoot -Force
    }

    # Copy only web assets to the public directory. Keep settings, binaries and examples private.
    $assets = Get-Content -LiteralPath 'Server/obj/project.assets.json' -Raw | ConvertFrom-Json
    foreach ($folder in $targets) {
        $www = Join-Path $folder 'wwwroot'
        $licenses = Join-Path $folder 'licenses'
        $null = New-Item -ItemType Directory -Force -Path $licenses
        if ($webReady) {
            $null = New-Item -ItemType Directory -Force -Path $www
            Copy-Item -LiteralPath "$WebRoot/index.html","$WebRoot/Build" -Destination $www -Recurse -Force
        }
        Copy-Item -LiteralPath 'Server/QRCoder-LICENSE.txt','Server/SQLite-NOTICES.txt','Assets/Holdem/Resources/FontLicense.txt' -Destination $licenses -Force

        # Read versions from the actual deployment, including self-contained Microsoft runtime packs.
        $deps = Get-Content -LiteralPath "$folder/Holdem.RoomServer.deps.json" -Raw | ConvertFrom-Json
        foreach ($ref in $deps.libraries.PSObject.Properties.Name) {
            $key = ($ref -replace '^runtimepack\.','').ToLowerInvariant()
            if ($key -notmatch '^(microsoft\.|system\.)') { continue }
            $pkg = $assets.packageFolders.PSObject.Properties.Name |
                ForEach-Object { Join-Path $_ $key } | Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
            if (!$pkg) { throw "Missing package notices for $ref" }
            $dest = Join-Path $licenses ($key.Replace('/','-'))
            $null = New-Item -ItemType Directory -Force -Path $dest
            Get-ChildItem -LiteralPath $pkg -File | Where-Object { $_.Name -in 'LICENSE.TXT','THIRD-PARTY-NOTICES.TXT' } |
                Copy-Item -Destination $dest -Force
        }
    }
    if (!$ServerOnly) {
        & "$PSScriptRoot/Publish-WindowsTransport.ps1" -PlayerData "$WindowsRoot/${PlayerName}_Data"
        & "$PSScriptRoot/Publish-PCEntry.ps1" -PlayerPath "$WindowsRoot/$PlayerName.exe"
    }
    Write-Output "Ready: $targets (v$version, WebGL=$webReady)"
} finally {
    Pop-Location
}
