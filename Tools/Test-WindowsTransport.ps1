# Run on loopback only. A disposable certificate is trusted by the temporary
# fixture process alone. Neither Windows nor the distributed client is changed.
[CmdletBinding()]
param([string]$Cache)
$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$work = Join-Path $project ('Library/TlsTest-' + [Guid]::NewGuid().ToString('N'))
$player = Join-Path $work 'Harness_Data'
$null = [IO.Directory]::CreateDirectory($player)
& "$PSScriptRoot/Publish-WindowsTransport.ps1" -PlayerData $player -Cache $Cache
$source = [IO.File]::ReadAllText("$project/Assets/Holdem/Runtime/WindowsSecureTransport.cs")
$anchor = 'Check(Set(handle, Option.VerifyPeer, 1));'
if (!$source.Contains($anchor)) { throw 'Certificate verification call missing' }
# CURLOPT_CAINFO adds a private test issuer for the positive cases. Both
# certificate and hostname verification remain mandatory during the tests.
$fixture = 'if (TestHost.LocalCA) Check(Set(handle, (Option)10065, "issuer.pem"));'
[IO.File]::WriteAllText("$work/Transport.cs", $source.Replace($anchor, $anchor + [Environment]::NewLine + $fixture))
Copy-Item -LiteralPath "$PSScriptRoot/WindowsTransportChecks.cs" -Destination "$work/Program.cs"
@'
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <DefineConstants>UNITY_STANDALONE_WIN</DefineConstants>
    <ImplicitUsings>enable</ImplicitUsings>
    <NuGetAudit>false</NuGetAudit>
    <UseAppHost>false</UseAppHost>
  </PropertyGroup>
</Project>
'@ | Set-Content -LiteralPath "$work/Check.csproj" -Encoding utf8
Push-Location $work
try {
    & dotnet build Check.csproj -c Release --nologo -o out
    if ($LASTEXITCODE) { throw 'Transport test compilation failed' }
    Copy-Item -LiteralPath "$player/Plugins/x86_64/HoldemCurl.dll" -Destination 'out'
    & dotnet out/Check.dll
    if ($LASTEXITCODE) { throw 'Transport validation failed' }
} finally { Pop-Location }
