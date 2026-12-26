# Run from Desktop.ps1. Use only a new private store and generated samples.
if ((Split-Path $store -Leaf) -notmatch '^PactUI-[a-f0-9]{32}$' -or
    [IO.Path]::GetFullPath((Split-Path $store -Parent)) -ne [IO.Path]::GetTempPath().TrimEnd('\') -or
    (Test-Path -LiteralPath $store) -or (Test-Path -LiteralPath "$store.devices") -or
    (Test-Path -LiteralPath "$store.changes")) { throw 'Expected unused UI store' }
function Invoke-GameRender {
    $appType.GetMethod('Render',$flags).Invoke($app,$null)
}
function Select-TestDirectory($path) {
    if ($null -ne $path) { $path=[string]$path }
    $appType.GetMethod('SelectGameDirectory',$flags).Invoke($app,(,$path))
    Invoke-GameRender
}
function Test-GameRefused([scriptblock]$action,$message) {
    $rejected=$false
    try { & $action } catch { $rejected=$true }
    Assert-View $rejected $message
}
$static=[Reflection.BindingFlags]'Static,NonPublic,Public'
$leagueType=$assembly.GetType('League',$true)
$planType=$assembly.GetType('LeaguePlan',$true)
$policyType=$assembly.GetType('CopyPolicy',$true)
$boot=$policyType.GetMethod('BootStatus',$static)
Assert-View ($boot.Invoke($null,@([uint32]2,1)).ToString() -eq 'Enabled' -and
    $boot.Invoke($null,@([uint32]2,0)).ToString() -eq 'Disabled' -and
    $boot.Invoke($null,@([uint32]1,1)).ToString() -eq 'Legacy' -and
    $boot.Invoke($null,@([uint32]2,$null)).ToString() -eq 'Unknown' -and
    $boot.Invoke($null,@([uint32]0,'1')).ToString() -eq 'Unknown') 'disabled, legacy BIOS, unknown and enabled boot states stay distinct'
$null=New-Item -Type Directory -Path $store
try {
    Push-Location $store
    try { & "$PSScriptRoot\Samples.ps1" } finally { Pop-Location }
    $sampleRoot=[string](Join-Path $store 'fixture-game')
    $fakePath='D:\WeGameApps\英雄联盟'
    $rootField=$appType.GetField('gameRoot',$flags)
    $directoryButton=$window.FindName('GameDirectory')
    $planField=$appType.GetField('gamePlan',$flags)
    $protection=$window.FindName('ProtectionDetail')
    Assert-View ($protection.Content -eq '启用高级防护' -and $protection.Visibility -eq 'Visible' -and
        $null -eq $planField.GetValue($app)) 'protection settings are reachable before choosing an installation, without implicit consent'
    $preference=Join-Path $store 'league-directory.txt'
    $find=$leagueType.GetMethod('Find',$static)
    $currentGame=$leagueType.GetMethod('Current',$static)
    Select-TestDirectory (Join-Path $sampleRoot 'Game')
    Assert-View ($window.FindName('Context').Text -eq $sampleRoot -and $directoryButton.Visibility -eq 'Visible' -and
        $window.FindName('ChangeDirectory').Visibility -eq 'Visible' -and $find.Invoke($null,$null) -eq $sampleRoot -and
        $rows.Children[0].FindName('Do').Content -eq '配对朋友' -and $null -eq $currentGame.Invoke($null,$null) -and
        !(Test-Path "$store.devices")) 'selecting a valid subfolder before pairing resolves its root and sends no invitation'
    Test-GameRefused { Select-TestDirectory $store } 'an incomplete install is rejected'
    Select-TestDirectory $null
    $rootField.SetValue($app,$null)
    $window.FindName('More').ContextMenu.Items[0].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.MenuItem]::ClickEvent))
    Assert-View ($rootField.GetValue($app) -eq $sampleRoot -and [IO.File]::ReadAllText($preference) -eq $sampleRoot) 'cancel, invalid selection, refresh and a fresh lookup keep the last valid selection'
    $dir2=Join-Path $store '第二个安装目录'
    Copy-Item -Recurse -LiteralPath $sampleRoot -Destination $dir2
    Select-TestDirectory $dir2
    Assert-View ($find.Invoke($null,$null) -eq $dir2) 'a second valid installation can replace the automatic selection'
    Rename-Item -LiteralPath $dir2 -NewName 'moved'
    Assert-View ($null -eq $find.Invoke($null,$null)) 'a missing chosen installation never selects another drive silently'
    Select-TestDirectory $sampleRoot
    $install=$leagueType.GetMethod('Inspect',$static).Invoke($null,@($sampleRoot))
    $choose=$planType.GetMethod('Decide',$static)
    $enabled=$boot.Invoke($null,@([uint32]2,1))
    $plan=$choose.Invoke($null,@($enabled,[Func[bool]]{ return $false }))
    $managedPlan=$choose.Invoke($null,@($enabled,[Func[bool]]{ return $true }))
    Assert-View (!$planType.GetProperty('Standard',$flags).GetValue($plan,$null) -and
        $planType.GetField('Managed',$flags).GetValue($managedPlan)) 'direct and managed WDAC remain available when platform checks pass'
    $offerType=$assembly.GetType('ProtectionOffer',$true)
    $actionType=$assembly.GetType('ProtectionOffer+Action',$true)
    $offerFor=$offerType.GetMethod('For',$static)
    $resolve=$offerType.GetMethod('Resolve',$static)
    $remaining=$planType.GetMethod('StillAvailable',$flags)
    function Render-Protection($offer,$name,$action,$title,$label) {
        $panel=$appType.GetMethod('ProtectionPanel',$flags).Invoke($app,@($offer))
        $panel.SetValue([Windows.Documents.TextElement]::FontFamilyProperty,$window.FontFamily)
        $panel.SetValue([Windows.Documents.TextElement]::FontSizeProperty,[double]14)
        $panel.SetValue([Windows.Documents.TextElement]::ForegroundProperty,$window.Foreground)
        $panel.UseLayoutRounding=$true
        $primary=$panel.FindName('Proceed')
        $normal=$panel.FindName('Ordinary')
        $selected=$offerType.GetField('Primary',$flags).GetValue($offer)
        Assert-View ($selected.ToString() -eq $action -and $panel.FindName('ProtectionTitle').Text.Contains($title) -and
            $normal.Content -eq '使用普通防护' -and $normal.IsEnabled -and !$normal.IsCancel -and
            ($primary.Visibility -eq 'Visible') -eq ($null -ne $label) -and $primary.Content -eq $label) ("correct action for " + $name)
        $panel.Measure([Windows.Size]::new(510,[double]::PositiveInfinity))
        $height=[int][math]::Ceiling($panel.DesiredSize.Height)
        Save-View ('protection-'+$name) 510 $height $panel
        Assert-View ($height -lt 600 -and $panel.FindName('ProtectionScroll').ScrollableHeight -le 1) ("unclipped protection panel for " + $name)
        if ($name -eq 'manual') {
            $steps=$panel.FindName('NextSteps').Items -join ' '
            Assert-View ($steps -match 'BitLocker.*高级启动.*UEFI 固件设置.*Secure Boot.*启用高级防护') 'manual path explains backup, recovery, firmware settings and recheck in order'
            Save-View 'protection-manual-compact' 430 314 $panel
            Assert-View ($panel.FindName('ProtectionScroll').ScrollableHeight -gt 0 -and
                $normal.ActualWidth -ge 150 -and $primary.ActualHeight -ge 40) 'compact guide scrolls with both actions in view'
        }
    }
    $direct=$plan
    Render-Protection ($offerFor.Invoke($null,@($direct,$false,$false))) 'direct' 'Advanced' '可以启用高级防护' '启用高级防护'
    Render-Protection ($offerFor.Invoke($null,@($managedPlan,$false,$false))) 'managed' 'Advanced' '管理员部署' '启用高级防护'
    $yes=[Enum]::Parse($actionType,'Advanced')
    $no=[Enum]::Parse($actionType,'Ordinary')
    $ordinaryPlan=$resolve.Invoke($null,@($direct,$no))
    Assert-View ($planType.GetProperty('Standard',$flags).GetValue($ordinaryPlan,$null) -and
        $remaining.Invoke($ordinaryPlan,@($direct)) -and $remaining.Invoke($ordinaryPlan,@($managedPlan)) -and
        $remaining.Invoke($direct,@($direct)) -and !$remaining.Invoke($direct,@($managedPlan))) 'declining WDAC survives preflight and changing deployment channels requires new consent'
    foreach ($action in 'Close','Recovery','Firmware') {
        Assert-View ($null -eq $resolve.Invoke($null,@($direct,[Enum]::Parse($actionType,$action)))) ("no delegation from " + $action)
    }
    $planField.SetValue($app,$resolve.Invoke($null,@($direct,$yes)))
    Invoke-GameRender
    Assert-View ($rows.Children[2].FindName('Title').Text.Contains('确认锁定') -and
        $rows.Children[2].FindName('Detail').Text.Contains('Windows') -and $rows.Children[2].FindName('Do').Visibility -eq 'Collapsed' -and
        $window.FindName('Hint').Text.Contains('其他区服') -and $protection.Content -eq '更改防护方式' -and
        $window.FindName('State').Text -eq '尚未锁定') 'advanced selection is visible but never reported as deployed'
    $window.FindName('Context').Text=$fakePath
    Save-View 'league-selected'
    $signed=$planType.GetMethod('Draft',$flags).Invoke($plan,@($install))
    foreach ($bootCase in @(@([uint32]1,1),@([uint32]2,$null),@([uint32]2,0))) {
        $plan=$choose.Invoke($null,@($boot.Invoke($null,$bootCase),[Func[bool]]{ throw 'unsupported boot tried WDAC' }))
        Assert-View ($planType.GetProperty('Standard',$flags).GetValue($plan,$null) -and
            $null -eq $resolve.Invoke($null,@($plan,$yes)) -and !$remaining.Invoke($direct,@($plan))) 'unavailable WDAC invalidates an earlier selection and never starts a signed lock'
        if ($bootCase[0] -eq 1) { Render-Protection ($offerFor.Invoke($null,@($plan,$false,$true))) 'legacy' 'Close' '启动模式' $null }
        elseif ($null -eq $bootCase[1]) { Render-Protection ($offerFor.Invoke($null,@($plan,$false,$true))) 'unknown' 'Close' '暂时无法' $null }
    }
    Render-Protection ($offerFor.Invoke($null,@($plan,$false,$false))) 'manual' 'Recovery' '手动设置' '打开恢复设置'
    Render-Protection ($offerFor.Invoke($null,@($plan,$false,$true))) 'firmware' 'Firmware' '自动设置' '检查并设置'
    Render-Protection ($offerFor.Invoke($null,@($plan,$true,$true))) 'pending' 'Close' '重启' '稍后再说'
    $failed=$offerType.GetMethod('Failed',$static)
    $setupType=$assembly.GetType('SecureBootSetup',$true)
    foreach ($result in 'Unsupported','Encrypted','Denied','Uncertain') {
        $failure=$failed.Invoke($null,@($setupType.GetField($result,$static).GetRawConstantValue()))
        if ($result -eq 'Denied') { Render-Protection $failure 'denied' 'Close' '没有权限' $null }
        elseif ($result -eq 'Uncertain') { Render-Protection $failure 'uncertain' 'Close' '尚未确认' $null }
        else { Render-Protection $failure $result.ToLower() 'Recovery' '不支持自动启用' '打开恢复设置' }
    }
    Assert-View ($null -eq $currentGame.Invoke($null,$null) -and !(Test-Path "$store.devices")) 'protection preview and checks create no key or invitation'
    $plan=$ordinaryPlan
    $planField.SetValue($app,$plan)
    $appType.GetMethod('RefreshRecords',$flags).Invoke($app,$null)
    Invoke-GameRender
    Assert-View ($window.FindName('Hint').Text.Contains('普通防护') -and $protection.Content -eq '启用高级防护' -and
        $rows.Children[2].FindName('Detail').Text.Contains('6 个游戏原件') -and $window.FindName('Hint').Text.Contains('副本和重装')) 'background copy protection is explicit before inviting anyone'
    $window.FindName('Context').Text=$fakePath
    Save-View 'league-standard'
    $window.FindName('Context').Text='D:\Games\一个很长的游戏安装位置\WeGameApps\英雄联盟\英雄联盟(26)\英雄联盟'
    Save-View 'league-standard-compact' 664 546
    Assert-View ($directoryButton.ActualWidth -ge 160 -and $directoryButton.ActualHeight -ge 24 -and
        $window.FindName('ChangeDirectory').ActualWidth -gt 20 -and $window.FindName('Scroll').ScrollableHeight -le 1) 'the path remains clickable and the change action fits compact layout'
    $draft=$planType.GetMethod('Draft',$flags).Invoke($plan,@($install))
    Assert-View ($draft.id.Substring(32) -ne $signed.id.Substring(32) -and $draft.label -ne $signed.label) 'ordinary and signed delegations have different installation identities and signed labels'
    $delegation=$assembly.GetType('Delegation',$true)
    $draft=$delegation.GetMethod('Begin',$static).Invoke($null,@($draft,$true,$null,$null))
    $keeper=$planType.GetMethod('Draft',$flags).Invoke($plan,@($install))
    $keeper.id=$draft.id
    $key=$keeper.GetType().GetMethod('CreateKeeperKey',$flags).Invoke($keeper,$null)
    $private=$key.Split('|')[4]
    $receipt=$keeper.Sign($private,$false)
    $reply='Pact1-paired|'+$keeper.id+'|'+$keeper.pub+'|'+$receipt.Split('|')[2]
    $accept=$delegation.GetMethod('Accept',$static)
    $accept.Invoke($null,@($draft,$true,$false,$reply))
    Invoke-GameRender
    $ordinary=$currentGame.Invoke($null,$null)
    Assert-View ($ordinary.root -eq $sampleRoot -and $directoryButton.Visibility -eq 'Collapsed' -and $protection.Visibility -eq 'Collapsed' -and
        $window.FindName('CancelLock').Visibility -eq 'Visible' -and $rows.Children[0].FindName('Do').Content -eq '确认锁定') 'a paired receipt needs local confirmation and no additional signing request'
    Test-GameRefused { Select-TestDirectory (Join-Path $store 'moved') } 'no retargeting after a receipt'
    $apply=$leagueType.GetMethod('ApplyStandard',$flags)
    Test-GameRefused { $apply.Invoke($ordinary,@($false)) } 'ordinary locking requires a verified staged receipt'
    $ordinary.Prepare($false,$draft.file+'.received')
    $apply.Invoke($ordinary,@($false))
    $check=$leagueType.GetMethod('CheckOriginals',$flags)
    $check.Invoke($ordinary,$null)
    Invoke-GameRender
    Assert-View ($window.FindName('State').Text -eq '仅原件已锁' -and $rows.Children[0].FindName('Title').Text.Contains('6 / 6') -and
        $rows.Children[2].FindName('Do').Content -eq '申请解锁' -and !$rows.Children[2].FindName('Detail').Text.Contains('恢复包') -and
        $window.FindName('CancelLock').Visibility -eq 'Collapsed' -and !(Test-Path ($draft.file+'.wdac-*'))) 'six restricted originals, no WDAC files and no recovery archive needed'
    $window.FindName('Context').Text=$fakePath
    Save-View 'league-standard-locked'
    Test-GameRefused { $delegation.GetMethod('Cancel',$static).Invoke($null,@($draft,$true)) } 'an active ordinary delegation cannot be cancelled'
    Test-GameRefused { $apply.Invoke($ordinary,@($true)) } 'no unlock without the keeper permit'
    Test-GameRefused { $ordinary.Prepare($true,$draft.file+'.received') } 'a custody receipt cannot release the lock'
    $accept.Invoke($null,@($draft,$true,$true,$keeper.Sign($private,$true)))
    Invoke-GameRender
    $check.Invoke($ordinary,$null)
    Assert-View ($window.FindName('State').Text -eq '待确认解锁' -and $rows.Children[2].FindName('Do').Content -eq '确认解锁' -and
        $appType.GetMethod('PendingReleases',$flags).Invoke($app,$null).Count -eq 1 -and
        !(Test-Path ($draft.file+'.done'))) 'keeper approval prompts on Windows and leaves all six restrictions in place'
    $window.FindName('Context').Text=$fakePath
    Save-View 'league-standard-confirm'
    $ordinary.Prepare($true,$draft.file+'.received-release')
    $check.Invoke($ordinary,$null)
    $apply.Invoke($ordinary,@($true))
    Assert-View ($leagueType.GetMethod('OriginalsExecutable',$flags).Invoke($ordinary,$null) -and
        $null -eq $currentGame.Invoke($null,$null) -and (Test-Path ($draft.file+'.done')) -and
        !(Get-ChildItem $sampleRoot -Filter '*.ran' -Recurse)) 'confirmed ordinary release restores all six execute permissions without running samples'
    Test-GameRefused { $apply.Invoke($ordinary,@($false)) } 'a completed lock cannot be replayed'
    Invoke-GameRender
    Assert-View ($directoryButton.Visibility -eq 'Visible' -and $window.FindName('ReleaseBanner').Visibility -ne 'Visible') 'directory choice available again after release'
    # Offline delivery has exactly the same identity and local confirmation.
    $offlineDraft=$planType.GetMethod('Draft',$flags).Invoke($plan,@($install))
    $keyFile=[string](Join-Path $store 'temporary.pkey')
    $offline=$delegation.GetMethod('Begin',$static).Invoke($null,@($offlineDraft,$true,$keyFile,$null))
    $fixture=$currentGame.Invoke($null,$null)
    $keeperArgs=[object[]]@($keyFile,$null)
    $friend=$assembly.GetType('Pact').GetMethod('Friend',$static).Invoke($null,$keeperArgs)
    $receiptFile=[string](Join-Path $store 'temporary.receipt')
    $releaseFile=[string](Join-Path $store 'temporary.release')
    [IO.File]::WriteAllText($receiptFile,$friend.Sign($keeperArgs[1],$false))
    [IO.File]::WriteAllText($releaseFile,$friend.Sign($keeperArgs[1],$true))
    Test-GameRefused { $fixture.Prepare($false,$receiptFile) } 'offline lock waits until the exported key is removed'
    [IO.File]::Move($keyFile,(Join-Path $store 'keeper-only.pkey'))
    Test-GameRefused { $fixture.Prepare($false,$draft.file+'.done') } 'a past receipt cannot be used for a new lock of the same originals'
    $fixture.Prepare($false,$receiptFile)
    $apply.Invoke($fixture,@($false))
    Invoke-GameRender
    Assert-View ($rows.Children[2].FindName('Do').Content -eq '导入解锁许可') 'offline ordinary lock asks only for a release file'
    Test-GameRefused { $fixture.Prepare($true,$draft.file+'.permit') } 'a past release cannot be replayed over a new lock'
    $fixture.Prepare($true,$releaseFile)
    Invoke-GameRender
    $check.Invoke($fixture,$null)
    Assert-View ($rows.Children[2].FindName('Do').Content -eq '确认解锁') 'offline import cannot skip Windows confirmation'
    $apply.Invoke($fixture,@($true))
    Assert-View ($leagueType.GetMethod('OriginalsExecutable',$flags).Invoke($fixture,$null) -and
        $null -eq $currentGame.Invoke($null,$null)) 'offline confirmation restores execution with no WDAC dependencies'
    $signed=$delegation.GetMethod('Begin',$static).Invoke($null,@($signed,$true,$keyFile,$null))
    $signedRecord=$currentGame.Invoke($null,$null)
    Invoke-GameRender
    Assert-View ($protection.Visibility -eq 'Collapsed') 'no mode switch on an existing signed delegation'
    Test-GameRefused { $leagueType.GetMethod('RequireStandard',$flags).Invoke($signedRecord,$null) } 'a signed game delegation cannot change to ordinary on a failed policy check'
    $delegation.GetMethod('Cancel',$static).Invoke($null,@($signed,$true))
    $planField.SetValue($app,$direct)
    Select-TestDirectory (Join-Path $store 'moved')
    Assert-View ($null -eq $planField.GetValue($app)) 'a different installation requires its own choice'
} finally {
    foreach ($tempEntry in @($store,"$store.devices","$store.changes")) {
        if (Test-Path -LiteralPath $tempEntry) { Remove-Item -Recurse -Force -LiteralPath $tempEntry }
    }
    $appType.GetField('gameRoot',$flags).SetValue($app,$null)
    $appType.GetField('gamePlan',$flags).SetValue($app,$null)
    Invoke-GameRender
}
