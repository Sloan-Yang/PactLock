$ErrorActionPreference = "Stop"
Set-Location "$PSScriptRoot\.."
New-Item -ItemType Directory -Path dist -Force | Out-Null
& "$PSScriptRoot\BuildPolicy.ps1"
& "$PSScriptRoot\BuildIcon.ps1"
& "$PSScriptRoot\BuildQr.ps1"
$framework = "$env:windir\Microsoft.NET\Framework64\v4.0.30319"
$refs = @(
    '/reference:System.Net.Http.dll', '/reference:System.Security.dll','/reference:System.Management.dll', '/reference:Microsoft.CSharp.dll', '/reference:System.Web.Extensions.dll', '/reference:System.Xaml.dll',
    "/reference:$framework\WPF\PresentationCore.dll", "/reference:$framework\WPF\PresentationFramework.dll",
    "/reference:$framework\WPF\WindowsBase.dll"
)
$resources = @(
    '/resource:policy-build\zxing.dll,PactQr', '/resource:windows\ZXing-LICENSE.txt,PactQrNotice', '/resource:windows\Window.xaml,PactWindow',
    '/resource:windows\Landscape.xaml,PactLandscape',
    '/resource:policy-build\Probe.exe,LeagueProbe',
    '/resource:windows\Policies\lock.template,LeagueLockTemplate',
    '/resource:windows\Policies\recovery.template,LeagueRecoveryTemplate'
)
$source = @('App','ProgramIdentity','CopyMonitor','SecureBootSetup','GameProtection','GameSetup','StartupCheck','SignedLeague','SignedProtection','AuthorizedRelease','PolicyActivation','PolicyFiles','PolicyCustody','RecoveryView','PolicyCertificate','LeagueSigner','Tray','RequestNotice','ReleaseNotice','Actions','Delegation','StarInvite','Pairing','NativeMail','DeviceBinding','PairQr','CustodianInbox','DeviceVault','DevicePackets','RecoveryParts','RecoverySync','UnlockFiles','FriendUnlock','PolicyTransfer','DeviceInbox','Core','League','Notice','CopyPolicy','BlockAlerts') | ForEach-Object { "windows\$_.cs" }
& "$framework\csc.exe" /nologo /target:winexe /win32icon:policy-build\PactLock.ico /out:dist\PactLock.exe /platform:anycpu @refs @resources @source
if ($LASTEXITCODE) { throw 'Windows build failed' }
Copy-Item -LiteralPath 'README.md','README.en.md' -Destination dist
New-Item -ItemType Directory -Path dist\docs\assets -Force | Out-Null
Copy-Item docs\*.md dist\docs
Copy-Item -Path docs\assets\*.webp,docs\assets\*.png -Destination dist\docs\assets
