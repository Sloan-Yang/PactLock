$ErrorActionPreference = 'Stop'
$compiler = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$root = (Resolve-Path "$PSScriptRoot\..").Path
$test = Join-Path $env:TEMP ("PactTest-" + [guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $test | Out-Null
Push-Location $test
try {
    & $compiler /nologo /out:PersistenceTest.exe "$root\tests\Regenerate.cs" "$root\windows\Delegation.cs" "$root\windows\DeviceVault.cs" /reference:System.Security.dll "$root\tests\PersistenceTest.cs" "$root\windows\Core.cs" "$root\windows\League.cs" "$root\windows\CopyPolicy.cs" "$root\windows\PolicyFiles.cs" /reference:System.Management.dll "$root\windows\SignedLeague.cs" "$root\windows\SignedProtection.cs" "$root\windows\AuthorizedRelease.cs" "$root\windows\PolicyActivation.cs" "$root\windows\Notice.cs" "$root\windows\BlockAlerts.cs" /reference:Microsoft.CSharp.dll /reference:System.Web.Extensions.dll
    if ($LASTEXITCODE) { throw "Test build failed" }
    & "$PSScriptRoot\Samples.ps1"
    foreach ($action in 'regenerate','prepare','lock','release','verify') {
        & .\PersistenceTest.exe $action
        if ($LASTEXITCODE) { throw "Failed in $action" }
    }
} finally {
    Pop-Location
    if ((Split-Path $test -Leaf) -match '^PactTest-[a-f0-9]{8}$') {
        Remove-Item -LiteralPath $test -Recurse -Force
    }
}
