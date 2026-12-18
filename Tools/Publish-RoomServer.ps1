# After building both Unity targets, bundle the same WebGL client for LAN and standalone hosting.
[CmdletBinding()]
param(
    [string]$WindowsRoot = "Builds/Windows",
    [string]$WebRoot = "Builds/WebGL",
    [string]$ServerRoot = "Builds/Server",
    [switch]$NoRestore
)
$ErrorActionPreference = 'Stop'
Push-Location (Split-Path -Parent $PSScriptRoot)
try {
    $project = 'Server/Holdem.RoomServer.csproj'
    if (-not (Test-Path -LiteralPath "$WindowsRoot/HoldemPractice.exe" -PathType Leaf)) { throw 'Build Windows first.' }
    $index = Get-Content -LiteralPath "$WebRoot/index.html" -Raw -Encoding UTF8
    $version = ([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
    if (-not $index.Contains('productVersion: "' + $version + '"')) { throw "Build WebGL $version first." }
    $common = @('publish',$project,'-c','Release','-p:DebugType=None','-p:DisableTransitiveFrameworkReferenceDownloads=true')
    if ($NoRestore) { $common += '--no-restore' }
    $hostRoot = Join-Path $WindowsRoot 'RoomServer'
    & dotnet @common -r win-x64 --self-contained true -o $hostRoot
    if ($LASTEXITCODE -ne 0) { throw 'Windows room service publish failed.' }
    & dotnet @common --no-self-contained -p:UseAppHost=false -o $ServerRoot
    if ($LASTEXITCODE -ne 0) { throw 'Portable room service publish failed.' }

    # Copy only web assets to the public directory. Keep settings, binaries and examples private.
    $assets = Get-Content -LiteralPath 'Server/obj/project.assets.json' -Raw | ConvertFrom-Json
    foreach ($folder in $hostRoot,$ServerRoot) {
        $www = Join-Path $folder 'wwwroot'
        $licenses = Join-Path $folder 'licenses'
        $null = New-Item -ItemType Directory -Force -Path $www,$licenses
        Copy-Item -LiteralPath "$WebRoot/index.html","$WebRoot/Build" -Destination $www -Recurse -Force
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
    Copy-Item -LiteralPath 'Server/deploy/Start-LAN.cmd' -Destination $WindowsRoot -Force
    Copy-Item -LiteralPath 'Server/deploy/nginx.conf.example','Server/deploy/holdem.service.example' -Destination $ServerRoot -Force
    foreach ($dest in $WindowsRoot,$ServerRoot) {
        Copy-Item -LiteralPath 'Documents/联机使用说明.html' -Destination $dest -Force
    }
    Write-Output "Ready: $hostRoot and $ServerRoot (v$version)"
} finally {
    Pop-Location
}
