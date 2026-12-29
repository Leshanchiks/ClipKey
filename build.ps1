param([string]$FFmpeg = "$PSScriptRoot\ffmpeg.exe")
$ErrorActionPreference = 'Stop'
$ff = (Resolve-Path -LiteralPath $FFmpeg).Path
$csc = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$metadata = "$env:WINDIR\System32\WinMetadata"
Add-Type -AssemblyName System.IO.Compression.FileSystem

function Expand-ClipKeyPackage($id, $version, $hash) {
    $base = "$PSScriptRoot\.packages\$id.$version"
    $archive = "$base.zip"
    if (!(Test-Path -LiteralPath $archive)) {
        $url = "https://api.nuget.org/v3-flatcontainer/$id/$version/$id.$version.nupkg"
        Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile "$archive.part"
        Move-Item -LiteralPath "$archive.part" -Destination $archive
    }
    if ((Get-FileHash -LiteralPath $archive -Algorithm SHA256).Hash -ne $hash) {
        throw "Unexpected SHA256 for $archive"
    }
    if (!(Test-Path -LiteralPath $base)) {
        [IO.Compression.ZipFile]::ExtractToDirectory($archive, $base)
    }
    return $base
}

Push-Location $PSScriptRoot
try {
    New-Item -ItemType Directory -Force -Path bin,.packages | Out-Null
    $wv = Expand-ClipKeyPackage microsoft.web.webview2 1.0.2903.40 EF128016DD1E51C59178C827ED5B8AA3322C57AFA8675D930F8109505542AD74
    $audio = Expand-ClipKeyPackage naudio 1.10.0 E4A80EED41DAD794695F9C114432DE4667D20BDFA80825AA94D159708CF29217
    Copy-Item "$wv\lib\net462\Microsoft.Web.WebView2.Core.dll","$wv\lib\net462\Microsoft.Web.WebView2.WinForms.dll","$wv\runtimes\win-x64\native\WebView2Loader.dll","$audio\lib\net35\NAudio.dll" bin
    Copy-Item -LiteralPath $ff -Destination bin\ffmpeg.exe
    Copy-Item src\ClipKey.ico bin\ClipKey-Indigo.ico

    $refs = @('Microsoft.VisualBasic.dll','System.Web.Extensions.dll',
        'System.Runtime.InteropServices.WindowsRuntime.dll','System.Runtime.dll',
        'System.Runtime.WindowsRuntime.dll','bin\NAudio.dll',
        'bin\Microsoft.Web.WebView2.Core.dll','bin\Microsoft.Web.WebView2.WinForms.dll',
        "$metadata\Windows.UI.winmd","$metadata\Windows.Data.winmd","$metadata\Windows.Foundation.winmd")
    $references = $refs | ForEach-Object { "/r:$_" }
    $sources = (Get-ChildItem src\*.cs).FullName
    & $csc /nologo /target:winexe /platform:x64 /optimize+ /codepage:65001 @references /resource:src\index.html,index.html /resource:src\brand.png,brand.png /win32icon:src\ClipKey.ico /out:bin\ClipKey.exe @sources
    if ($LASTEXITCODE) { throw "csc exited with code $LASTEXITCODE" }
    Write-Output "Built $PSScriptRoot\bin\ClipKey.exe"
} finally {
    Pop-Location
}
