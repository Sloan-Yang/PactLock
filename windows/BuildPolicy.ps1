# Build the harmless verification image. Real signed policies are created
# only by the external custodian for the current delegation. Do not deploy
# anything or launch the probe on a machine that may already have a lock.
$ErrorActionPreference='Stop'
$repo=(Resolve-Path "$PSScriptRoot\..").Path
$build=Join-Path $repo 'policy-build'
New-Item -ItemType Directory -Force $build | Out-Null
$original='英雄联盟登录程序'
$source=Join-Path $build 'Probe.cs'
$compiled=Join-Path $build $original
'class Probe{ static int Main(){return 68;} }'|Set-Content $source -Encoding UTF8
$compiler="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
& $compiler /nologo /target:winexe "/out:$compiled" $source
if($LASTEXITCODE){throw 'Probe failed to compile'}
Copy-Item -LiteralPath $compiled -Destination "$build\Probe.exe" -Force
if((Get-Item "$build\Probe.exe").VersionInfo.OriginalFilename -ne $original){throw 'Wrong original filename'}
Write-Output 'Built the League verification sample. No installation or execution.'
