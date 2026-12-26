# Local end-to-end tests use temporary fixtures only. No real targets,
# admin commands, task registration or policy deployment are involved.
param([switch]$OfflineOnly)
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot\..").Path
Set-Location $root
& ./tests/Desktop.ps1
& ./tests/BundledSigner.ps1
& ./tests/Tray.ps1
$program = Start-Process -FilePath "$root\dist\PactLock.exe" -ArgumentList '/ui-test' -Wait -PassThru
if ($program.ExitCode) { throw 'Packaged UI smoke test failed' }
Write-Output 'PASS embedded UI'
$persistenceError=$null
try { & ./tests/Persistence.ps1 }
catch { $persistenceError=$_; Write-Warning "Persistence test failed: $_" }
$compiler = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$temp = Join-Path ([IO.Path]::GetTempPath()) ('PactInterop-' + [guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $temp | Out-Null
Push-Location $temp
try {
    & "$PSScriptRoot\Samples.ps1"
    node "$root\tests\local-client.cjs"
    if ($LASTEXITCODE) { throw 'Android UI fixture build failed' }
    & $compiler /nologo '/define:TRACE;PACT_LOCAL_FIXTURE' /out:PairInterop.exe "$root\windows\NativeMail.cs" "$root\windows\DeviceBinding.cs" "$root\windows\Delegation.cs" "$root\tests\PairInterop.cs" "$root\tests\NativeInterop.cs" "$root\windows\Core.cs" "$root\tests\PairBridge.cs" "$root\windows\DeviceVault.cs" "$root\windows\DeviceInbox.cs" "$root\windows\DevicePackets.cs" "$root\windows\RecoveryParts.cs" "$root\windows\RecoverySync.cs" "$root\windows\UnlockFiles.cs" "$root\windows\FriendUnlock.cs" "$root\windows\PolicyTransfer.cs" /reference:System.Net.Http.dll /reference:System.Security.dll "$root\windows\League.cs" "$root\windows\CopyPolicy.cs" "$root\windows\PolicyFiles.cs" /reference:System.Management.dll "$root\windows\SignedLeague.cs" "$root\windows\SignedProtection.cs" "$root\windows\AuthorizedRelease.cs" "$root\windows\PolicyActivation.cs" "$root\windows\Notice.cs" "$root\windows\BlockAlerts.cs" /reference:Microsoft.CSharp.dll /reference:System.Web.Extensions.dll "/resource:$root\build\test-clients\keeper-local.html,PactConnect"
    if ($LASTEXITCODE) { throw 'Pairing fixture build failed' }
    if (!$OfflineOnly) {
        & "$temp\PairInterop.exe" --native
        if ($LASTEXITCODE) { throw 'Native Windows authorization failed' }
        node "$root\tests\native-client.cjs" "$temp\PairInterop.exe"
        if ($LASTEXITCODE) { throw 'Native and cross-platform pairing failed' }
        node "$root\tests\direct-windows.cjs" "$temp\PairInterop.exe"
        if ($LASTEXITCODE) { throw 'Direct friend unlock failed' }
        node "$root\tests\pairing.cjs" "$temp\PairInterop.exe"
        if ($LASTEXITCODE) { throw 'Signed mailbox + Windows test failed' }
        node "$root\tests\pairing.cjs" "$temp\PairInterop.exe" --trial --notify
        if ($LASTEXITCODE) { throw 'Cross-device rehearsal failed' }
        node "$root\tests\pairing.cjs" "$temp\PairInterop.exe" --fixtures
        if ($LASTEXITCODE) { throw 'Remote six-fixture integration failed' }
    }
    & $compiler /nologo /out:Fixture.exe "$root\tests\Fixture.cs" "$root\windows\Core.cs"
    if ($LASTEXITCODE) { throw 'Offline fixture build failed' }
    Copy-Item Fixture.exe Demo.exe
    & .\Fixture.exe create
    if ($LASTEXITCODE) { throw 'Offline key creation failed' }
    node "$root\tests\offline.cjs" --fixture
    if ($LASTEXITCODE) { throw 'Offline signature export failed' }
    & .\Fixture.exe verify
    if ($LASTEXITCODE) { throw 'Offline signature test failed' }
    if ($persistenceError) { throw $persistenceError }
} finally {
    Pop-Location
    # Only remove the new, unique test directory and its disposable keys.
    if ((Split-Path $temp -Leaf) -match '^PactInterop-[a-f0-9]{32}$') {
        Remove-Item -LiteralPath $temp -Recurse -Force
    }
}
