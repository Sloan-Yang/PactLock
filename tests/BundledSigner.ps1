# Sign synthetic requests through the packaged EXE, without opening the app,
# installing a certificate, invoking an SDK tool or activating a system policy.
[CmdletBinding()]
param([string]$LegacyInstaller)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.Security
$root = (Resolve-Path "$PSScriptRoot\..").Path
$exe=Join-Path $root 'dist\PactLock.exe'
$assembly=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($exe))
$static=[Reflection.BindingFlags]'Static,NonPublic,Public'
$fields=[Reflection.BindingFlags]'Instance,NonPublic,Public'
$policy=$assembly.GetType('SignedLeague',$true)
$names=$assembly.GetManifestResourceNames()
if ('LeagueSigner' -in $names -or 'LeagueLockTemplate' -notin $names -or 'LeagueRecoveryTemplate' -notin $names) {
    throw 'Unexpected signing resources.'
}
function New-TestPact($client) {
    $t=$client.GetType('Pact',$true)
    $p=[Activator]::CreateInstance($t,$true)
    $p.id=$id
    $p.pub=$public
    $p.label=$client.GetType('League',$true).GetField('Title',$static).GetValue($null)
    return $p
}
function Assert-Reader($client) {
    $reader=$client.GetType('SignedLeague',$true)
    $owner=New-TestPact $client
    $lock=$reader.GetMethod('Parse',$static).Invoke($null,@($owner,$guard,$tag,$false))
    $rescue=$reader.GetMethod('OpenRestore',$static).Invoke($null,@($owner,$archive,$tag))
    $reader.GetMethod('Match',$static).Invoke($null,@($lock,$rescue))
    if ($lock.GetType().GetField('Pin',$fields).GetValue($lock) -cne $pin) { throw 'Wrong policy certificate' }
    $version=$client.GetCustomAttributes([Reflection.AssemblyFileVersionAttribute],$false)[0].Version
    Write-Output "PASS packaged reader $version accepted both guard and restoration with the intended signer"
}
$id=([guid]::NewGuid().ToString('N')+[guid]::NewGuid().ToString('N').Substring(0,24))
$tag=([guid]::NewGuid().ToString('N')+[guid]::NewGuid().ToString('N')).ToUpperInvariant()
$ecdsa=[Security.Cryptography.ECDsaCng]::new(256)
try {
    $public=[Convert]::ToBase64String($ecdsa.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
    $secret=[Convert]::ToBase64String($ecdsa.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob))
} finally { $ecdsa.Dispose() }
$friend=New-TestPact $assembly
$issuer=$assembly
if ($LegacyInstaller) {
    $previous=(Resolve-Path -LiteralPath $LegacyInstaller).Path
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $previous).Hash -ne 'a7cae5d8c7ea36b0618e8abe84bc11a36ba1b1a8c7818a8c9a1463bb5aa07ef4') {
        throw 'Expected the pinned legacy release'
    }
    $legacy=[Reflection.Assembly]::Load([IO.File]::ReadAllBytes($previous))
    $issuer=$legacy
}
$identity=$issuer.GetType('PolicyCertificate',$true)
$enrollment=New-TestPact $issuer
$provider=[Security.Cryptography.CngProvider]::MicrosoftSoftwareKeyStorageProvider
$name='PactLock-Disposable-Test-'+[guid]::NewGuid().ToString('N')
$config=[Security.Cryptography.CngKeyCreationParameters]::new()
$config.Provider=$provider
$config.ExportPolicy=[Security.Cryptography.CngExportPolicies]::None
$config.KeyUsage=[Security.Cryptography.CngKeyUsages]::Signing
$config.Parameters.Add([Security.Cryptography.CngProperty]::new('Length',[BitConverter]::GetBytes([int]3072),0))
$private=[Security.Cryptography.CngKey]::Create([Security.Cryptography.CngAlgorithm]::Rsa,$name,$config)
try {
    $cert=$identity.GetMethod('Enroll',$static).Invoke($null,@($enrollment,$private))
    try {
        $pin=$policy.GetMethod('Digest',$static).Invoke($null,(,$cert.RawData))
        $pair=$policy.GetMethod('Issue',$static).Invoke($null,@($friend,$secret,$tag,$cert))
        $guard=$pair[0].GetType().GetField('Text',$fields).GetValue($pair[0])
        $archive=$policy.GetMethod('Archive',$static).Invoke($null,(,$pair))
        if ($archive.Contains($secret) -or $guard.Contains($secret) -or $guard.Contains('PactRestore2')) {
            throw 'Unexpected custody information in public handoff'
        }
        Write-Output 'PASS packaged app issued both signatures locally, without a certificate store write'
        if ($LegacyInstaller) { Write-Output 'PASS packaged app signed with the same certificate created by the legacy issuer' }
    } finally { $cert.Dispose() }
} finally {
    try { $private.Delete() } finally { $private.Dispose() }
}
if ([Security.Cryptography.CngKey]::Exists($name,$provider)) { throw 'Temporary key not removed' }
Assert-Reader $assembly
if ($LegacyInstaller) { Assert-Reader $legacy }
