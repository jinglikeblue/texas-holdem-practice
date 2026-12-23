# Publish an independent console; never add private state to its web root.
[CmdletBinding()]
param(
    [string]$Output = 'Library/HoldemPublish/Admin',
    [switch]$NoRestore
)
$ErrorActionPreference='Stop'
$root=Split-Path $PSScriptRoot -Parent
Push-Location -LiteralPath $root
try {
    $project='Admin/Holdem.Admin.csproj'
    $server='Server/Holdem.RoomServer.csproj'
    $version=([xml](Get-Content -LiteralPath $project -Raw)).Project.PropertyGroup.Version
    if($version -ne ([xml](Get-Content -LiteralPath $server -Raw)).Project.PropertyGroup.Version){throw 'Admin and RoomServer versions differ'}
    $target=[IO.Path]::GetFullPath((Join-Path $root $Output))
    if(!($target.StartsWith((Join-Path $root 'Library')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase) -or
         $target.StartsWith((Join-Path $root 'Builds')+[IO.Path]::DirectorySeparatorChar,[StringComparison]::OrdinalIgnoreCase))){throw 'Select a local release directory.'}
    $params=@('publish',$project,'-c','Release','--no-self-contained','-p:UseAppHost=false','-p:DebugType=None','-o',$target)
    if($NoRestore){$params+='--no-restore'}
    & dotnet @params
    if($LASTEXITCODE){throw 'Admin build failed'}
    if([Reflection.AssemblyName]::GetAssemblyName((Join-Path $target 'Holdem.Admin.dll')).Version.ToString(3) -ne $version){throw 'Admin version mismatch'}
    $www=Join-Path $target 'wwwroot'
    $public=@('index.html','assets/app.css','assets/app.js')
    $seen=@(Get-ChildItem -LiteralPath $www -File -Recurse -Force)
    # The Web SDK may emit compressed twins of each asset. No additional
    # public files (including state and environment settings) are allowed.
    foreach ($item in $seen) {
        $rel=[IO.Path]::GetRelativePath($www,$item.FullName).Replace('\','/')
        if (($rel -replace '\.(br|gz)$','') -notin $public -or
            ($item.Attributes -band [IO.FileAttributes]::ReparsePoint)) {throw 'Unexpected management web file'}
    }
    foreach($file in $public){
        if((Get-FileHash -LiteralPath "$www/$file").Hash -ne (Get-FileHash -LiteralPath "Admin/wwwroot/$file").Hash){throw "Admin web file mismatch: $file"}
    }
    $templates=Join-Path $target 'deploy'
    $null=New-Item -ItemType Directory -Path $templates -Force
    Get-ChildItem -LiteralPath 'Admin/deploy' -File -Filter '*.example' | ForEach-Object {
        Copy-Item -LiteralPath $_.FullName -Destination $templates -Force
    }
    Copy-Item -LiteralPath 'Admin/README.md' -Destination $target -Force
    Write-Output "PASS independent management server $version"
} finally { Pop-Location }
