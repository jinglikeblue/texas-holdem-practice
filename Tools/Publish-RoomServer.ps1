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
        & dotnet @common -r win-x64 --self-contained true -o $hostRoot
        if ($LASTEXITCODE -ne 0) { throw 'Windows room service publish failed.' }
        $targets += $hostRoot
        if ($PlayerName -eq 'HoldemPractice') {
            Copy-Item -LiteralPath 'Server/deploy/Start-LAN.cmd' -Destination $WindowsRoot -Force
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
        Copy-Item -LiteralPath 'Server/QRCoder-LICENSE.txt','Assets/Holdem/Resources/FontLicense.txt' -Destination $licenses -Force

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
        & "$PSScriptRoot/Publish-PCEntry.ps1" -PlayerPath "$WindowsRoot/$PlayerName.exe"
    }
    Write-Output "Ready: $targets (v$version, WebGL=$webReady)"
} finally {
    Pop-Location
}
