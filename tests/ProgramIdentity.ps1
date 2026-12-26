# No machine policy, sign-in entry, actual user record or game is used.
$ErrorActionPreference="Stop"
$temporary=Join-Path ([IO.Path]::GetTempPath()) ("PactCopy-"+[guid]::NewGuid().ToString("N"))
$null=New-Item -ItemType Directory -Path $temporary
$a=[Reflection.Assembly]::LoadFrom((Resolve-Path "$PSScriptRoot\..\dist\PactLock.exe").Path)
$static=[Reflection.BindingFlags]"Public,NonPublic,Static"
$inst=[Reflection.BindingFlags]"Public,NonPublic,Instance"
function TypeOf([string]$name){return $a.GetType($name,$true)}
function Assert-Result($condition,[string]$message){if(!$condition){throw $message};Write-Output "PASS $message"}
function Test-Match([string]$file, $profile) {
   $typed=[Array]::CreateInstance((TypeOf ProgramIdentity),$profile.rules.Count)
   for($i=0;$i -lt $typed.Length;$i++){$typed[$i]=$profile.rules[$i]}
   return $null -ne (TypeOf ProgramIdentity).GetMethod("Match",$static).Invoke($null,@($file,$typed))
}
function New-Profile($record,$game){
   $profile=(TypeOf CopyProfile).GetMethod("Collect",$static).Invoke($null,@($record,$game))
   (TypeOf CopyProfile).GetMethod("Save",$inst).Invoke($profile,$null)
   return $profile
}
function Read-Profile($record,$game){return (TypeOf CopyProfile).GetMethod("Load",$static).Invoke($null,@($record,$game))}
function Find-Profiles {
    $arg=[object[]]@($false)
    $result=(TypeOf CopyProfile).GetMethod("Find",$static).Invoke($null,$arg)
    if($arg[0]){throw "A profile failed validation"}
    return $result
}
function Test-Refused([scriptblock]$op,[string]$title){
    $rejected=$false
    try{$null=& $op}catch{$rejected=$true}
    Assert-Result $rejected $title
}
function New-Delegation($draft) {
    $key=(TypeOf Pact).GetMethod('CreateKeeperKey',$inst).Invoke($draft,$null)
    (TypeOf Pact).GetMethod('SaveRecord',$inst).Invoke($draft,@($draft.file))
    [IO.File]::WriteAllText($draft.file+".receipt",$draft.Sign($key.Split("|")[4],$false))
    [IO.File]::WriteAllText($draft.file+".release",$draft.Sign($key.Split("|")[4],$true))
}
$store=[string](Join-Path $temporary "records")
(TypeOf Pact).GetField("Store").SetValue($null,$store)
$null=New-Item -Type Directory -Path "$store\League"
Push-Location $temporary
try {
    # Evaluate only pure eligibility checks. No firmware API, UAC or reboot.
    $boot=(TypeOf SecureBootSetup)
    $firmware=(TypeOf "CopyPolicy+BootState")
    $disabled=[Enum]::Parse($firmware,"Disabled")
    $enabled=[Enum]::Parse($firmware,"Enabled")
    $supported=$boot.GetMethod("Supported",$static)
    $eligible=$boot.GetMethod("Eligible",$static)
    $result=$boot.GetMethod("CheckResult",$static)
    Assert-Result ($supported.Invoke($null,@("LENOVO","ThinkPad T14",$disabled))) "explicit ThinkPad candidate"
    foreach($state in "Enabled","Legacy","Unknown"){
        Assert-Result (!$supported.Invoke($null,@("LENOVO","ThinkPad T14",[Enum]::Parse($firmware,$state)))) "no firmware prompt for $state state"
    }
    Assert-Result (!$supported.Invoke($null,@("Other","ThinkPad",$disabled))) "unknown hardware is never offered an automatic change"
    $valid=[object[]]@($true,$true,$true,"SecureBoot,Disable","Disable,Enable",0)
    Assert-Result ($eligible.Invoke($null,$valid)) "documented firmware values, platform key and plaintext drive are required"
    $bad=@($false,$false,$false,"SecureBoot,Enable","Disable",2)
    for($i=0;$i -lt $valid.Count;$i++){
        $sample=$valid.Clone();$sample[$i]=$bad[$i]
        Assert-Result (!$eligible.Invoke($null,$sample)) "firmware prerequisite $i fails closed"
    }
    Assert-Result ($null -eq $result.Invoke($null,@("boot1","boot1",$enabled))) "same boot never announces success"
    Assert-Result ($result.Invoke($null,@("boot1","boot2",$enabled)) -ne $result.Invoke($null,@("boot1","boot2",$disabled))) "post-reboot result requires Windows readback"
    $setter=$boot.GetMethod("SetterResult",$static)
    Assert-Result ($setter.Invoke($null,@("Success")) -eq 0) "only an explicit firmware success may proceed to save"
    foreach($entry in @{"Not Supported"="Unsupported";"Invalid Parameter"="Unsupported";"Access Denied"="Denied";
        "Item is show only, inaccessible"="Unsupported";"System Busy"="Uncertain";"Unexpected"="Uncertain";""="Uncertain"}.GetEnumerator()){
        $expected=$boot.GetField($entry.Value,$static).GetRawConstantValue()
        Assert-Result ($setter.Invoke($null,@($entry.Key)) -eq $expected -and $expected -ne 0) ("no firmware save for response "+$entry.Key+" ("+$entry.Value+")")
    }
    & "$PSScriptRoot\Samples.ps1"
    $orig=[string](Join-Path $temporary "fixture-game")
    $other=[string](Join-Path $temporary "reinstall")
    Copy-Item $orig $other -Recurse
    $league=(TypeOf League).GetMethod("Inspect",$static).Invoke($null,@($orig))
    $draft=(TypeOf League).GetMethod("StandardDraft",$inst).Invoke($league,$null)
    New-Delegation $draft
    $game=(TypeOf League).GetMethod("Current",$static).Invoke($null,$null)
    $profile=New-Profile $draft $game
    Assert-Result (@(Find-Profiles).Count -eq 0) "a staged identity alone cannot enforce a lock"
    $game.Prepare($false,$draft.file+".receipt")
    (TypeOf League).GetMethod("ApplyStandard",$inst).Invoke($game,@($false))
    $profile=Read-Profile $draft $game
    Assert-Result (@(Find-Profiles).Count -eq 1) "active signed receipt restores a locally sealed six-file profile"
    foreach($part in (TypeOf League).GetField("Parts").GetValue($null)) {
        Assert-Result (Test-Match (Join-Path $other $part) $profile) "matching reinstallation $part"
    }
    $moved=[string](Join-Path $temporary "renamed.exe")
    Copy-Item "$other\Game\League of Legends.exe" $moved
    Assert-Result (Test-Match $moved $profile) "renamed executable outside the selected folder is identified"
    $common=[string](Join-Path $temporary "Client.exe")
    Copy-Item "$other\TCLS\client.exe" $common
    Assert-Result (!(Test-Match $common $profile)) "shared login from another game does not trigger enforcement"
    $fake=[string](Join-Path $temporary "League of Legends.exe")
    Copy-Item "$other\TCLS\client.exe" $fake
    Assert-Result (!(Test-Match $fake $profile)) "matching the EXE name alone does not select an unrelated program"
    # Recompile the six programs in a fresh directory, changing their digests.
    $null=New-Item -ItemType Directory -Path "$temporary\fresh"
    Push-Location "$temporary\fresh"
    try { & "$PSScriptRoot\Samples.ps1" } finally {Pop-Location}
    $newFile=[string](Join-Path $temporary "fresh\fixture-game\Game\League of Legends.exe")
    Assert-Result (((Get-FileHash $moved).Hash -ne (Get-FileHash $newFile).Hash) -and (Test-Match $newFile $profile)) "fresh game installation with distinct bytes matches the complete product layout"
    Copy-Item $newFile $fake -Force
    Assert-Result (!(Test-Match $fake $profile)) "spoofed metadata alone never grants an unsigned cross-version match"
    $game.Prepare($true,$draft.file+".release")
    Assert-Result (@(Find-Profiles).Count -eq 1) "keeper approval alone cannot disable copy protection"
    (TypeOf League).GetMethod("ApplyStandard",$inst).Invoke($game,@($true))
    Assert-Result (@(Find-Profiles).Count -eq 0) "confirmed game release retires the rule"
    $viewer=[string](Join-Path $temporary "Viewer.exe")
    $compiler="$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
    'class Viewer {static int Main(){System.Threading.Thread.Sleep(16000);return 8;}}' | Set-Content Viewer.cs
    & $compiler /nologo /target:winexe /out:Viewer.exe Viewer.cs
    if ($LASTEXITCODE){throw 'fixture build failed'}
    $sel=[Activator]::CreateInstance((TypeOf Target),@($viewer,$false,$false))
    try {
        $record=(TypeOf Pact).GetMethod("Draft",$static).Invoke($null,@($sel.id,"Viewer.exe",$viewer,$store))
    } finally {$sel.Dispose()}
    New-Delegation $record
    $profile=New-Profile $record $null
    $record.Apply($record.file+".receipt",$false,$viewer)
    Copy-Item $viewer $moved -Force
    Assert-Result (Test-Match $moved (Read-Profile $record $null)) "ordinary program renamed after locking"
    Assert-Result (!(Test-Match $fake $profile)) "non-matching binary in another directory is allowed"
    $sealed=$record.file+".copies-v1"
    $saved=[IO.File]::ReadAllBytes($sealed)
    $wrong=[byte[]]$saved.Clone()
    $wrong[$wrong.Length-1]=$wrong[$wrong.Length-1] -bxor 1
    [IO.File]::WriteAllBytes($sealed,$wrong)
    Test-Refused {Read-Profile $record $null} "corrupt local profile cannot select any program"
    [IO.File]::WriteAllBytes($sealed,$saved)
    # Only pass the exact process that we start here, never enumerate the user's processes.
    $monitor=[Activator]::CreateInstance((TypeOf CopyMonitor))
    $listType=[System.Collections.Generic.List[int]].GetGenericTypeDefinition().MakeGenericType((TypeOf CopyProfile))
    $pool=[Activator]::CreateInstance($listType)
    $pool.Add((Read-Profile $record $null))
    $gate=(TypeOf CopyMonitor).GetMethod("Check",$inst)
    $proc=[Diagnostics.Process]::Start($moved)
    try {
        Start-Sleep -Milliseconds 150
        $blocked=$gate.Invoke($monitor,@($proc,$pool,$true))
        Assert-Result ($blocked -and $proc.WaitForExit(1300)) "a running fixture copy is stopped after launch"
    } finally { if(!$proc.HasExited){$proc.Kill()};$proc.Dispose() }
    $record.Apply($record.file+".release",$true,$viewer)
    $proc=[Diagnostics.Process]::Start($moved)
    try {
        Start-Sleep -Milliseconds 150
        $blocked=$gate.Invoke($monitor,@($proc,$pool,$true))
        Assert-Result (!$blocked -and !$proc.HasExited) "a stale in-memory rule allows the same copy immediately after confirmation"
    } finally { if(!$proc.HasExited){$proc.Kill()};$proc.Dispose() }
    Assert-Result (@(Find-Profiles).Count -eq 0) "ordinary program release retires the rule"

    # Simulate an in-place update while locked. The approval must release
    # this delegation without touching the ACL on the newly installed file.
    $replacement=[string](Join-Path $temporary "Reinstalled.exe")
    Copy-Item $viewer $replacement
    $sel=[Activator]::CreateInstance((TypeOf Target),@($replacement,$false,$false))
    try {
        $reinstall=(TypeOf Pact).GetMethod("Draft",$static).Invoke($null,@($sel.id,"Reinstalled.exe",$replacement,$store))
    } finally {$sel.Dispose()}
    New-Delegation $reinstall
    $null=New-Profile $reinstall $null
    $reinstall.Apply($reinstall.file+".receipt",$false,$replacement)
    $retire=(TypeOf Pact).GetMethod("CompleteUninstalled",$inst)
    Test-Refused {$retire.Invoke($reinstall,@($reinstall.file+".release"))} "an original still present must be released normally"
    Move-Item $replacement "$temporary\before-update.exe"
    Copy-Item $viewer $replacement
    $permissions=(Get-Acl $replacement).Sddl
    Assert-Result (Test-Match $replacement (Read-Profile $reinstall $null)) "fresh installation at the original path stays covered"
    Test-Refused {$retire.Invoke($reinstall,@($record.file+".release"))} "another approval cannot retire a removed original"
    Assert-Result (@(Find-Profiles).Count -eq 1) "replacement keeps the original delegation until confirmation"
    $retire.Invoke($reinstall,@($reinstall.file+".release"))
    Assert-Result (((Get-Acl $replacement).Sddl -eq $permissions) -and @(Find-Profiles).Count -eq 0) "authorized removal does not rewrite the replacement's permissions"
} finally {
    Pop-Location
    if((Split-Path $temporary -Leaf) -match "^PactCopy-[0-9a-f]{32}$"){Remove-Item -Recurse -Force -LiteralPath $temporary}
}
