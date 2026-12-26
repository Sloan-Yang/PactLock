# Build-only dependency. The standalone EXE reads only its embedded,
# verified .NET assembly. Nothing is fetched at runtime.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$dir = Join-Path $PSScriptRoot '..\policy-build'
$dll = Join-Path $dir 'zxing.dll'
$hash = 'eb50a587dc536918aaa678f17110ec46ec549daf89a77a8548e9079c9b7b4595'
if ((Test-Path -LiteralPath $dll) -and (Get-FileHash -LiteralPath $dll).Hash -eq $hash) { return }
$zip = Join-Path $dir ('qr-' + [guid]::NewGuid().ToString('N') + '.zip')
try {
    $client = New-Object Net.WebClient
    try {
        $client.DownloadFile('https://api.nuget.org/v3-flatcontainer/zxing.net/0.16.11/zxing.net.0.16.11.nupkg',$zip)
    } finally { $client.Dispose() }
    if ((Get-FileHash -LiteralPath $zip).Hash -ne '7d39234d668e558b3d374d18116ed57021d7c0df482801f1e1db4f1db9314ec3') { throw 'Unexpected QR package' }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        [IO.Compression.ZipFileExtensions]::ExtractToFile($archive.GetEntry('lib/net47/zxing.dll'),$dll,$true)
    } finally { $archive.Dispose() }
    if ((Get-FileHash -LiteralPath $dll).Hash -ne $hash) { throw 'Unexpected QR library' }
} finally { if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip } }
