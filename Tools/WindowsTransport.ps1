# Official curl-for-Windows x64 distribution and the single library shipped with the player.
function Get-HoldemTransportDigest([string]$File) {
    $stream = [IO.File]::OpenRead((Get-Item -LiteralPath $File).FullName)
    $hash = [Security.Cryptography.SHA256]::Create()
    try { return [BitConverter]::ToString($hash.ComputeHash($stream)).Replace('-', '') }
    finally { $stream.Dispose(); $hash.Dispose() }
}

$transportSpec = @{
    Version = '8.24.0_4'
    ArchiveSHA256 = '0DDE57ADCDB805C3EB0A1200D944527C19C16BDDC84C5465CE3EFDAD7B4E4064'
    LibrarySHA256 = 'CAFCEDAD29F87D7F8DA95FF4D1A4E86EAFCEE02D94131BCDC04465C3A8A58254'
}
