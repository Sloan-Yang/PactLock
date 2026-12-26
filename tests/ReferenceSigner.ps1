#Requires -Version 5.1
# CI reference for byte-for-byte comparison only. Never bundled with the app.
# No user-provided XML or executable is accepted. Nothing here activates a policy.
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{8}-(?:[0-9a-fA-F]{4}-){3}[0-9a-fA-F]{12}\z')]
    [string]$PolicyId,
    [Parameter(Mandatory)][ValidatePattern('\A[0-9a-fA-F]{40}\z')]
    [string]$Thumbprint
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
if ($PSVersionTable.PSEdition -ne 'Desktop' -or ![Environment]::Is64BitProcess) {
    throw '需要 64 位 Windows PowerShell 5.1。'
}
$id = [Guid]::ParseExact($PolicyId, 'D')
if ($id -eq [Guid]::Empty -or $id -eq [Guid]'53556c10-0407-4a56-8410-ee95c104aab8') {
    throw '需要本次委托的独立策略编号。'
}
$policyGuid = $id.ToString('B').ToUpperInvariant()
$module = Join-Path $PSHOME 'Modules\ConfigCI\ConfigCI.psd1'
if (!(Test-Path -LiteralPath $module -PathType Leaf)) {
    throw '保管端需要包含 ConfigCI 的 Windows 专业版或企业版。'
}
Import-Module -Name $module -ErrorAction Stop
Add-Type -AssemblyName System.Security

function Find-SdkSignTool {
    $bin = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\bin'
    $versions = Get-ChildItem -LiteralPath $bin -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^10\.0\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending
    foreach ($version in $versions) {
        $tool = Join-Path $version.FullName 'x64\signtool.exe'
        if (!(Test-Path -LiteralPath $tool -PathType Leaf)) { continue }
        $auth = Get-AuthenticodeSignature -LiteralPath $tool
        if ($auth.Status -ne 'Valid' -or $auth.SignerCertificate.Subject -notmatch '(^|,\s*)O="?Microsoft Corporation"?(,|$)') {
            throw 'Windows SDK 的 SignTool 未通过 Microsoft 签名验证。'
        }
        return $tool
    }
    throw '请在保管端安装 Windows SDK 的 x64 Signing Tools。'
}

function Get-CustodianCertificate {
    $cert = Get-Item -LiteralPath "Cert:\CurrentUser\My\$Thumbprint"
    $now = Get-Date
    if (!$cert.HasPrivateKey -or $cert.Thumbprint -ne $Thumbprint -or
        $cert.NotBefore -gt $now -or $cert.NotAfter -le $now -or
        $cert.PublicKey.Oid.Value -ne '1.2.840.113549.1.1.1' -or
        $cert.SignatureAlgorithm.Value -ne '1.2.840.113549.1.1.11' -or
        $cert.PublicKey.Key.KeySize -notin @(2048,3072,4096)) {
        throw '需要 SHA256RSA 签发的有效 RSA 2048、3072 或 4096 位代码签名证书及其私钥。'
    }
    $rsa = [Security.Cryptography.X509Certificates.RSACertificateExtensions]::GetRSAPrivateKey($cert)
    try {
        if (!(($rsa -is [Security.Cryptography.RSACng] -and $rsa.Key.ExportPolicy -eq 0) -or
            ($rsa -is [Security.Cryptography.RSACryptoServiceProvider] -and !$rsa.CspKeyContainerInfo.Exportable))) {
            throw '需要保管端独占的不可导出签名私钥。'
        }
    } finally { if ($rsa) { $rsa.Dispose() } }
    $codeSigning = $false
    foreach ($ext in $cert.Extensions) {
        switch ($ext.Oid.Value) {
            '2.5.29.37' { $codeSigning = '1.3.6.1.5.5.7.3.3' -in $ext.EnhancedKeyUsages.Value }
            '2.5.29.15' { if (!($ext.KeyUsages -band [System.Security.Cryptography.X509Certificates.X509KeyUsageFlags]::DigitalSignature)) { throw '证书不允许签名。' } }
            '2.5.29.19' { if ($ext.CertificateAuthority) { throw '不能使用 CA 证书。' } }
        }
    }
    if (!$codeSigning) { throw '请选择具有代码签名用途的专用证书。' }
    return $cert
}

# Generate the entire scope locally. The only variable XML fields are the
# normalized GUID and the hex certificate TBS digest returned by ConfigCI.
function New-LeagueXml([bool]$Recovery, [string]$Tbs) {
    $version = '2.0.0.0'
    $name = 'PactLock League Recovery 2'
    $unsigned = '<Rule><Option>Enabled:Unsigned System Integrity Policy</Option></Rule>'
    $denies = $refs = $signer = $update = ''
    if (!$Recovery) {
        $version = '1.0.0.0'
        $name = 'PactLock League Signed 1'
        $unsigned = ''
        $files = @('英雄联盟登录程序','League of Legends.exe','LeagueClient.exe','LeagueClientUx.exe','LeagueClientUxRender.exe')
        for ($i=0; $i -lt $files.Count; $i++) {
            $denies += '<Deny ID="ID_DENY_PACT_{0}" FileName="{1}" FriendlyName="League of Legends {0}" />' -f $i,$files[$i]
            $refs += '<FileRuleRef RuleID="ID_DENY_PACT_{0}" />' -f $i
        }
    }
    if ($Tbs) {
        if ($Tbs -cnotmatch '\A[a-fA-F0-9]{64}\z') { throw '证书摘要无效。' }
        $signer = '<Signer ID="ID_SIGNER_PACT_UPDATE" Name="PactLock policy update"><CertRoot Type="TBS" Value="{0}" /></Signer>' -f $Tbs
        $update = '<UpdatePolicySigner SignerId="ID_SIGNER_PACT_UPDATE" />'
    } elseif (!$Recovery) { throw '缺少策略更新签名者。' }
    return @"
<?xml version="1.0" encoding="utf-8"?>
<SiPolicy xmlns="urn:schemas-microsoft-com:sipolicy" PolicyType="Base Policy">
  <VersionEx>$version</VersionEx>
  <PolicyID>$policyGuid</PolicyID><BasePolicyID>$policyGuid</BasePolicyID>
  <PlatformID>{2E07F7E4-194C-4D20-B7C9-6F44A6C5A234}</PlatformID>
  <Rules>
    <Rule><Option>Enabled:UMCI</Option></Rule>
    $unsigned
    <Rule><Option>Enabled:Advanced Boot Options Menu</Option></Rule>
    <Rule><Option>Enabled:Boot Audit On Failure</Option></Rule>
    <Rule><Option>Disabled:Script Enforcement</Option></Rule>
    <Rule><Option>Enabled:Update Policy No Reboot</Option></Rule>
  </Rules>
  <EKUs />
  <FileRules><Allow ID="ID_ALLOW_A_1" FileName="*" /><Allow ID="ID_ALLOW_A_2" FileName="*" />$denies</FileRules>
  <Signers>$signer</Signers>
  <SigningScenarios>
    <SigningScenario Value="131" ID="ID_SIGNINGSCENARIO_DRIVERS_1" FriendlyName="Drivers">
      <ProductSigners><FileRulesRef><FileRuleRef RuleID="ID_ALLOW_A_1" /></FileRulesRef></ProductSigners>
    </SigningScenario>
    <SigningScenario Value="12" ID="ID_SIGNINGSCENARIO_WINDOWS" FriendlyName="Windows">
      <ProductSigners><FileRulesRef><FileRuleRef RuleID="ID_ALLOW_A_2" />$refs</FileRulesRef></ProductSigners>
    </SigningScenario>
  </SigningScenarios>
  <UpdatePolicySigners>$update</UpdatePolicySigners><CiSigners />
  <HvciOptions>0</HvciOptions>
  <Settings>
    <Setting Provider="AllHostIds" Key="AllKeys" ValueName="EnterpriseDefinedClsId"><Value><Boolean>true</Boolean></Value></Setting>
    <Setting Provider="PolicyInfo" Key="Information" ValueName="Name"><Value><String>$name</String></Value></Setting>
  </Settings>
</SiPolicy>
"@
}

function Get-UpdateSignerDigest {
    $public = Join-Path $PSScriptRoot 'custodian.cer'
    $scratch = Join-Path $PSScriptRoot 'signer-template.xml'
    [IO.File]::WriteAllBytes($public, $cert.RawData)
    [IO.File]::WriteAllText($scratch, (New-LeagueXml $true ''))
    try {
        ConfigCI\Add-SignerRule -FilePath $scratch -CertificatePath $public -Update | Out-Null
        $doc = New-Object System.Xml.XmlDocument
        $doc.XmlResolver = $null
        $doc.Load($scratch)
        $signers = @($doc.SiPolicy.Signers.Signer)
        $updates = @($doc.SiPolicy.UpdatePolicySigners.UpdatePolicySigner)
        if ($signers.Count -ne 1 -or $updates.Count -ne 1 -or
            $updates[0].SignerId -cne $signers[0].ID -or
            $signers[0].ChildNodes.Count -ne 1 -or $signers[0].CertRoot.Type -cne 'TBS') {
            throw 'ConfigCI 未返回唯一的证书更新签名者。'
        }
        return $signers[0].CertRoot.Value
    } finally {
        Remove-Item -LiteralPath $public,$scratch -Force
    }
}

function Write-SignedPolicy([string]$Stem, [bool]$Recovery) {
    $xml = Join-Path $PSScriptRoot "$Stem.xml"
    $cip = Join-Path $PSScriptRoot "$Stem.cip"
    $expected = New-LeagueXml $Recovery $digest
    [IO.File]::WriteAllText($xml, $expected)
    ConfigCI\ConvertFrom-CIPolicy -XmlFilePath $xml -BinaryFilePath $cip | Out-Null
    if ([IO.File]::ReadAllText($xml) -cne $expected) { throw '编译时策略内容已变化。' }
    $binary = [IO.File]::OpenRead($cip)
    try {
        if ($binary.Length -lt 32 -or $binary.Length -gt 1MB) { throw '编译结果大小异常。' }
        $content = [IO.File]::ReadAllBytes($cip)
        & $signTool sign /v /s My /sha1 $Thumbprint /p7 $PSScriptRoot /p7co 1.3.6.1.4.1.311.79.1 /fd SHA256 $cip
        if ($LASTEXITCODE -ne 0) { throw "SignTool 签名失败 ($LASTEXITCODE)。" }
        $cms = New-Object System.Security.Cryptography.Pkcs.SignedCms
        $cms.Decode([IO.File]::ReadAllBytes("$cip.p7"))
        $cms.CheckSignature($true)
        # .NET Framework exposes the DER OCTET STRING for this custom OID.
        # Compare the entire expected encoding, including its exact length.
        $n = $content.Length
        [byte[]]$header = if ($n -lt 128) { 4,$n }
            elseif ($n -le 255) { 4,129,$n }
            elseif ($n -le 65535) { 4,130,($n -shr 8),($n -band 255) }
            else { 4,131,($n -shr 16),(($n -shr 8) -band 255),($n -band 255) }
        $actual = [Convert]::ToBase64String($cms.ContentInfo.Content)
        if ($cms.SignerInfos.Count -ne 1 -or $cms.SignerInfos[0].Certificate.Thumbprint -ne $Thumbprint -or
            $cms.SignerInfos[0].DigestAlgorithm.Value -ne '2.16.840.1.101.3.4.2.1' -or
            $cms.ContentInfo.ContentType.Value -ne '1.3.6.1.4.1.311.79.1' -or
            ($actual -cne [Convert]::ToBase64String($content) -and $actual -cne [Convert]::ToBase64String([byte[]]($header + $content)))) {
            $embedded = $cms.ContentInfo.Content
            $prefix = [BitConverter]::ToString($embedded,0,[Math]::Min(10,$embedded.Length))
            throw "签名证书、摘要或策略内容不匹配。Signer count $($cms.SignerInfos.Count), pin match $($cms.SignerInfos[0].Certificate.Thumbprint -eq $Thumbprint), OID $($cms.ContentInfo.ContentType.Value), digest $($cms.SignerInfos[0].DigestAlgorithm.Value), content $($embedded.Length)/$($content.Length), prefix $prefix"
        }
    } finally { $binary.Dispose() }
}

foreach ($file in 'custodian.cer','signer-template.xml','recovery.xml','recovery.cip','recovery.cip.p7','lock.xml','lock.cip','lock.cip.p7') {
    if (Test-Path -LiteralPath (Join-Path $PSScriptRoot $file)) { throw '请使用新的签名工作目录。' }
}
$signTool = Find-SdkSignTool
$cert = Get-CustodianCertificate
$digest = Get-UpdateSignerDigest
if (!$digest) { throw '缺少更新签名者证书摘要。' }
# Never sign the enforcing policy unless the recovery package verified first.
Write-SignedPolicy 'recovery' $true
Write-SignedPolicy 'lock' $false
