param([string]$ISCC = 'ISCC.exe')
$ErrorActionPreference = 'Stop'
Push-Location $PSScriptRoot
try {
    if (!(Test-Path bin\ClipKey.exe)) { throw 'Run build.ps1 first' }
    $bootstrap = 'bin\MicrosoftEdgeWebview2Setup.exe'
    Invoke-WebRequest -UseBasicParsing -Uri 'https://go.microsoft.com/fwlink/p/?LinkId=2124703' -OutFile $bootstrap
    $signature = Get-AuthenticodeSignature $bootstrap
    if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch '^CN=Microsoft Corporation,') {
        throw 'Invalid WebView2 bootstrapper signature'
    }
    & $ISCC /Q setup.iss
    if ($LASTEXITCODE) { throw "ISCC exited with code $LASTEXITCODE" }
    Get-FileHash bin\ClipKey-Setup-x64.exe -Algorithm SHA256
} finally {
    Pop-Location
}
