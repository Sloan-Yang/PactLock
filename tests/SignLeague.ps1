# A disposable CI certificate exercises the real compiler and SignTool. No deployment.
$ErrorActionPreference = 'Stop'
if ($env:CI -ne 'true' -or $env:GITHUB_ACTIONS -ne 'true' -or
    $env:RUNNER_ENVIRONMENT -ne 'github-hosted' -or $env:RUNNER_OS -ne 'Windows' -or
    [Environment]::OSVersion.Platform -ne [PlatformID]::Win32NT) {
    throw 'Run this fixture only on a disposable GitHub-hosted Windows runner.'
}
Add-Type -AssemblyName System.Security
$root = (Resolve-Path -LiteralPath "$PSScriptRoot\..").Path
$temp = (Resolve-Path -LiteralPath $env:RUNNER_TEMP).Path
$id = [Guid]::NewGuid()
$work = Join-Path $temp ('PactSigning-' + $id.ToString('N'))
$subject = 'CN=PactLock-CI-' + $id.ToString('N')
$cert = $null

# The recipient can be running Windows Home, without the ConfigCI compiler.
# Compute a reproducible reference from Microsoft's compiler on a build machine.
# No signed artifact or identity is published. Only the three GUID slots and
# the single update-signer TBS slot may vary in the binary.
function Get-Reference([string]$stem,[byte[]]$compiled,[string]$tbs,[string]$source) {
    if ($tbs -cnotmatch '^[0-9A-Fa-f]{64}$') { throw 'Expected SHA256 certificate TBS' }
    $mask = [byte[]]$compiled.Clone()
    $guid = $id.ToByteArray()
    $digest = [byte[]]@(for ($i=0;$i -lt 64;$i+=2) { [Convert]::ToByte($tbs.Substring($i,2),16) })
    $slots = @()
    foreach ($needle in $guid,$digest) {
        $found = @()
        for ($i=0;$i -le $mask.Length-$needle.Length;$i++) {
            if ($mask[$i] -ne $needle[0]) { continue }
            if ([BitConverter]::ToString($mask,$i,$needle.Length) -ceq [BitConverter]::ToString($needle)) {
                $found += $i
                [Array]::Clear($mask,$i,$needle.Length)
            }
        }
        $slots += ($found -join ',')
    }
    $text = $source.Replace(([string][char]13),'').Replace($id.ToString('B').ToUpperInvariant(),'{GUID}').Replace($tbs,'TBS')
    $sha = [Security.Cryptography.SHA256]::Create()
    try {
        $xmlHash = [BitConverter]::ToString($sha.ComputeHash([Text.Encoding]::UTF8.GetBytes($text))).Replace('-','')
        $binHash = [BitConverter]::ToString($sha.ComputeHash($mask)).Replace('-','')
        Write-Output "ConfigCI $stem length=$($mask.Length) GUID=$($slots[0]) TBS=$($slots[1]) binary=$binHash xml=$xmlHash"
    } finally { $sha.Dispose() }
    if ($slots[0] -notmatch '^\d+,\d+,\d+$' -or $slots[1] -notmatch '^\d+$') { throw 'Unexpected ConfigCI template layout' }
    # The only build inputs are the two public, fixed rule sets. Never emit
    # a policy file, certificate, signature, or any per-device information.
    $expected = @{
        lock=@('F33495C98F4A2AEAE29EE3368447ED4A947D8046E07F7822963190BB73CE5646','016EE550B266A127C4AE067616F1B0CA542AA38DD9AE5ACC6DF02C4EC6923422','4,1272,1288','428')
        recovery=@('DEA62B3CC86ABDA753C8354A8DC00376ADE470A43594170D3D91EA4CD072E984','91154C0937DC3EC4E55113D187425EF63E7147CF8AA2278E660BE65372C68D86','4,700,716','132')
    }[$stem]
    if (!$expected -or $binHash -cne $expected[0] -or $xmlHash -cne $expected[1] -or
        $slots[0] -cne $expected[2] -or $slots[1] -cne $expected[3]) { throw 'Rule set changed. Review required.' }
    $ids = $slots[0].Split(',') | ForEach-Object { [int]$_ }
    $certPos=[int]$slots[1]
    $parts = @(
        [Convert]::ToBase64String($mask,0,$ids[0])
        [Convert]::ToBase64String($mask,$ids[0]+16,$certPos-$ids[0]-16)
        [Convert]::ToBase64String($mask,$certPos+32,$ids[1]-$certPos-32)
        [Convert]::ToBase64String($mask,$ids[2]+16,$mask.Length-$ids[2]-16)
    )
    $canonical = "PactLock.ConfigCI.1 $stem`n" + ($parts -join "`n") + "`n" +
        $text.Replace("`n    `n","`n    {EMPTY}`n") + "`n"
    $bundled = [IO.File]::ReadAllText("$root\windows\Policies\$stem.template").Replace("`r`n","`n")
    if ($bundled -cne $canonical) { throw "$stem embedded resource differs from ConfigCI" }
    Write-Output "PASS $stem embedded resources are reproducible from ConfigCI"
}

function Assert-PolicyPackage([string]$stem, [string]$name, [string]$version, [bool]$recovery) {
    $prefix = Join-Path $work $stem
    $cms = [Security.Cryptography.Pkcs.SignedCms]::new()
    $cms.Decode([IO.File]::ReadAllBytes("$prefix.cip.p7"))
    # Verify the signature without trusting or installing the throwaway root.
    $cms.CheckSignature($true)
    $info=$cms.SignerInfos[0]
    Write-Output "Reference envelope $stem version=$($cms.Version) signerVersion=$($info.Version) signed=$($info.SignedAttributes.Oid.Value -join ',') unsigned=$($info.UnsignedAttributes.Count) certificates=$($cms.Certificates.Count) length=$($cms.Encode().Length) content=$($cms.ContentInfo.Content.Length)"
    $compiled = [IO.File]::ReadAllBytes("$prefix.cip")
    # Both fixtures are small real WDAC payloads between 256 and 65535 bytes.
    if ($compiled.Length -lt 256 -or $compiled.Length -gt 65535) {throw 'Unexpected fixture size'}
    [byte[]]$octets = @(4,130,($compiled.Length -shr 8),($compiled.Length -band 255)) + $compiled
    $actual = [Convert]::ToBase64String($cms.ContentInfo.Content)
    if ($cms.Detached -or $cms.ContentInfo.ContentType.Value -ne '1.3.6.1.4.1.311.79.1' -or
        ($actual -cne [Convert]::ToBase64String($compiled) -and $actual -cne [Convert]::ToBase64String($octets))) {
        throw "$stem has the wrong CMS content or policy OID"
    }
    if ($cms.SignerInfos.Count -ne 1 -or $cms.SignerInfos[0].Certificate.Thumbprint -ne $cert.Thumbprint -or
        $cms.SignerInfos[0].DigestAlgorithm.Value -ne '2.16.840.1.101.3.4.2.1') {
        throw "$stem must have exactly the test signer with SHA-256"
    }

    [xml]$xml = [IO.File]::ReadAllText("$prefix.xml")
    $p = $xml.SiPolicy
    $labels = @($p.Settings.Setting | Where-Object { $_.Provider -eq 'PolicyInfo' -and $_.Key -eq 'Information' -and $_.ValueName -eq 'Name' })
    if ($p.PolicyType -ne 'Base Policy' -or $p.PolicyID -ne $id.ToString('B') -or
        $p.BasePolicyID -ne $p.PolicyID -or $p.VersionEx -ne $version -or
        $labels.Count -ne 1 -or $labels[0].Value.String -cne $name) { throw "$stem policy identity mismatch" }
    $rules = @($p.Rules.Rule | ForEach-Object { $_.Option })
    if ('Enabled:UMCI' -notin $rules -or 'Enabled:Audit Mode' -in $rules -or
        ('Enabled:Unsigned System Integrity Policy' -in $rules) -ne $recovery) { throw "$stem unexpected rule options" }
    if ($xml.GetElementsByTagName('Signer').Count -ne 1 -or
        $xml.GetElementsByTagName('UpdatePolicySigner').Count -ne 1 -or
        $p.UpdatePolicySigners.UpdatePolicySigner.SignerId -cne $p.Signers.Signer.ID -or
        $p.Signers.Signer.CertRoot.Type -ne 'TBS' -or !$p.Signers.Signer.CertRoot.Value -or
        $xml.GetElementsByTagName('SupplementalPolicySigner').Count -ne 0 -or
        $xml.GetElementsByTagName('AllowedSigner').Count -ne 0 -or
        $xml.GetElementsByTagName('DeniedSigner').Count -ne 0) { throw "$stem unexpected signer scope" }

    $expected = @('英雄联盟登录程序','League of Legends.exe','LeagueClient.exe','LeagueClientUx.exe','LeagueClientUxRender.exe')
    if ($recovery) { $expected = @() }
    $denies = @($xml.GetElementsByTagName('Deny'))
    $scenarios = @($p.SigningScenarios.SigningScenario)
    if ($scenarios.Count -ne 2 -or $denies.Count -ne $expected.Count) { throw "$stem unexpected rule count" }
    foreach ($scenario in '12','131') {
        $scope = @($scenarios | Where-Object { $_.Value -eq $scenario })
        if ($scope.Count -ne 1) { throw "$stem missing or duplicate scenario $scenario" }
        $ids = @($scope[0].ProductSigners.FileRulesRef.FileRuleRef | ForEach-Object { $_.RuleID })
        $allow = @($p.FileRules.Allow | Where-Object { $_.ID -in $ids -and $_.FileName -eq '*' })
        $blocked = @($denies | Where-Object { $_.ID -in $ids } | ForEach-Object { $_.FileName })
        $count = if ($scenario -eq '12') { $expected.Count } else { 0 }
        if ($allow.Count -ne 1 -or $blocked.Count -ne $count -or $ids.Count -ne (1 + $count) -or
            ($count -and (Compare-Object $expected $blocked -CaseSensitive))) { throw "$stem scenario $scenario is out of scope" }
    }
    Get-Reference $stem $compiled $p.Signers.Signer.CertRoot.Value ([IO.File]::ReadAllText("$prefix.xml"))
    Write-Output "PASS $stem policy identity, scope, update signer, CMS signature and compiled payload"
}

New-Item -ItemType Directory -Path $work | Out-Null
try {
    Copy-Item -LiteralPath "$root\tests\ReferenceSigner.ps1" -Destination "$work\SignLeague.ps1"
    $cert = New-SelfSignedCertificate -Type CodeSigningCert -Subject $subject -CertStoreLocation 'Cert:\CurrentUser\My' `
        -Provider 'Microsoft Software Key Storage Provider' -KeyAlgorithm RSA -KeyLength 3072 -HashAlgorithm SHA256 `
        -KeyExportPolicy NonExportable
    & "$work\SignLeague.ps1" -PolicyId $id.ToString('D') -Thumbprint $cert.Thumbprint
    if (!$?) { throw 'Signer failed' }
    Assert-PolicyPackage 'lock' 'PactLock League Signed 1' '1.0.0.0' $false
    Assert-PolicyPackage 'recovery' 'PactLock League Recovery 2' '2.0.0.0' $true
    # Compare the bundled implementation with the real Microsoft tools.
    # Application.Main isn't called. No device management or activation takes place.
    $fx = Join-Path $env:SystemRoot 'Microsoft.NET\Framework64\v4.0.30319'
    $sources = (Get-ChildItem -LiteralPath "$root\windows" -Filter '*.cs' -File).FullName
    $refs = @('/reference:System.Net.Http.dll','/reference:System.Security.dll','/reference:System.Management.dll','/reference:Microsoft.CSharp.dll','/reference:System.Web.Extensions.dll','/reference:System.Xaml.dll',
        "/reference:$fx\WPF\PresentationCore.dll","/reference:$fx\WPF\PresentationFramework.dll","/reference:$fx\WPF\WindowsBase.dll")
    $resources = @("/resource:$root\windows\Policies\lock.template,LeagueLockTemplate",
        "/resource:$root\windows\Policies\recovery.template,LeagueRecoveryTemplate", "/resource:$root\windows\Window.xaml,PactWindow", "/resource:$root\windows\Landscape.xaml,PactLandscape")
    & "$fx\csc.exe" /nologo /target:exe /platform:x64 /main:CustodyTest "/out:$work\CustodyTest.exe" "$root\tests\CustodyTest.cs" "$root\tests\SignedFlow.cs" "$root\tests\PolicyTransport.cs" @resources @refs @sources
    if ($LASTEXITCODE) { throw 'Custody test failed to compile' }
    Push-Location $work
    try {
        & "$root\tests\Samples.ps1"
        & "$work\CustodyTest.exe" $cert.Thumbprint $id.ToString('D')
        if ($LASTEXITCODE) { throw 'Custody test failed' }
    } finally { Pop-Location }
    # Organizations may use other supported key sizes. Check a different
    # certificate and a different policy ID for each against the SDK.
    foreach ($bits in 2048,4096) {
        $scope=[Guid]::NewGuid()
        $label='CN=PactLock-CI-'+$scope.ToString('N')
        $job=Join-Path $work "RSA-$bits"
        New-Item -ItemType Directory -Path $job | Out-Null
        Copy-Item -LiteralPath "$root\tests\ReferenceSigner.ps1" -Destination "$job\SignLeague.ps1"
        $extra=$null
        Push-Location $job
        try {
            $extra=New-SelfSignedCertificate -Type CodeSigningCert -Subject $label -CertStoreLocation 'Cert:\CurrentUser\My' -Provider 'Microsoft Software Key Storage Provider' -KeyAlgorithm RSA -KeyLength $bits -HashAlgorithm SHA256 -KeyExportPolicy NonExportable
            & "$job\SignLeague.ps1" -PolicyId $scope.ToString('D') -Thumbprint $extra.Thumbprint
            if (!$?) { throw "Reference signing failed for RSA $bits" }
            & "$work\CustodyTest.exe" $extra.Thumbprint $scope.ToString('D') reference-only
            if ($LASTEXITCODE) { throw "Reference comparison failed for RSA $bits" }
            Write-Output "PASS RSA $bits signed policy and recovery compatibility"
        } finally {
            Pop-Location
            if ($extra -and $extra.Subject -eq $label -and $extra.Thumbprint -match '^[A-F0-9]{40}$') {
                Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $extra.Thumbprint) -DeleteKey -Force
            }
        }
    }
} finally {
    try {
        if ($cert -and $cert.Subject -eq $subject -and $cert.Thumbprint -match '^[A-F0-9]{40}$') {
            Remove-Item -LiteralPath ('Cert:\CurrentUser\My\' + $cert.Thumbprint) -DeleteKey -Force
        }
    } finally {
        $dir = Get-Item -LiteralPath $work
        if ($dir.Parent.FullName -ne $temp -or $dir.Name -ne ('PactSigning-' + $id.ToString('N')) -or
            ($dir.Attributes -band [IO.FileAttributes]::ReparsePoint)) { throw 'Unexpected signing test directory' }
        Remove-Item -LiteralPath $dir.FullName -Recurse -Force
    }
}
