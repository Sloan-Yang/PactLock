# Loaded by Desktop.ps1. All paths, device keys and fixtures are disposable.
# Exercise the real packaged WPF handlers and launch only copies of /probe.
if ((Split-Path $store -Leaf) -notmatch '^PactUI-[0-9a-f]{32}$' -or
    [IO.Path]::GetFullPath((Split-Path $store -Parent)) -ne [IO.Path]::GetTempPath().TrimEnd('\') -or
    (Test-Path -LiteralPath $store) -or (Test-Path -LiteralPath $devices)) { throw 'Expected isolated UI storage' }
$targetType=$assembly.GetType('Target')
$pactType=$assembly.GetType('Pact')
$direct=$assembly.GetType('FriendUnlock')
$profile=$assembly.GetType('DeviceProfile')
$trayGrant=$appType.GetMethod('ReceiveFriendPermit',$flags)
$click=[Windows.Controls.Button]::ClickEvent
function Invoke-Probe($path) {
    $start=[Diagnostics.ProcessStartInfo]::new($path,'/probe')
    $start.UseShellExecute=$false
    try {
        $proc=[Diagnostics.Process]::Start($start)
        try {
            if (!$proc.WaitForExit(8000) -or $proc.ExitCode -ne 42) { throw 'Unexpected test executable' }
            return $true
        } finally { $proc.Dispose() }
    } catch {
        $errorCode=$_.Exception.GetBaseException().NativeErrorCode
        if ($errorCode -ne 5 -and $errorCode -ne 32) { throw }
        return $false
    }
}
function New-ApprovalFixture($name) {
    $file=[IO.Path]::Combine($store,$name)
    [IO.File]::Copy($assembly.Location,$file)
    if (!(Invoke-Probe $file)) { throw 'Test EXE already blocked' }
    $target=$targetType.GetConstructor(@([string],[bool],[bool])).Invoke(@($file,$false,$false))
    try { $p=$pactType.GetMethod('Draft',$static).Invoke($null,@($target.id,$name,$file,[string]$store)) }
    finally { $target.Dispose() }
    $signing=[Security.Cryptography.ECDsaCng]::new(256)
    try {
        $p.pub=[Convert]::ToBase64String($signing.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
        $secret=[Convert]::ToBase64String($signing.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob))
        $receipt=$p.Sign($secret,$false)
        $permit=$p.Sign($secret,$true)
    } finally { $secret=$null; $signing.Dispose() }
    $pin=$map::new()
    $pin['peer']=$guest
    $pin['pub']=$p.pub
    $fresh['data']['custody'][$p.id]=$pin
    $paired='Pact1-paired|'+$p.id+'|'+$p.pub+'|'+$receipt.Split('|')[2]
    $pactType.GetField('pub').SetValue($p,$null)
    $pactType.GetMethod('Receive',$flags).Invoke($p,@($paired,$false))
    $p.Apply($p.file+'.received',$false,$file)
    if (Invoke-Probe $file) { throw 'Fixture did not lock' }
    return @{pact=$p;permit=$permit}
}
function Open-ApprovalWindow {
    $script:app=$appType.GetConstructor($flags,$null,@([bool]),$null).Invoke(@($false))
    $script:window=$appType.GetField('window',$flags).GetValue($app)
    $window.Content.Background=$window.Background
    $script:roles=$window.FindName('Roles')
    $script:programs=$window.FindName('Programs')
    $script:rows=$window.FindName('Rows')
    $script:selector=$window.FindName('Records')
    $script:releaseBadge=$window.FindName('ReleaseBadge')
    $script:releaseBanner=$window.FindName('ReleaseBanner')
}
function Get-DirectGrant($fixture) {
    $body=$map::new()
    $body['type']='grant'
    $body['raw']=$fixture.permit
    $params=@($me,$contacts[$link],$body,$false)
    $null=$direct.GetMethod('Receive',$static).Invoke($null,$params)
    return $direct.GetMethod('Pending',$static).Invoke($null,@($me,$contacts))
}
try {
    [IO.Directory]::CreateDirectory($store) | Out-Null
    $fresh=$mailType.GetMethod('Create',$static).Invoke($null,$null)
    $remote['owner']=$identity.Invoke($null,@($fresh['signing'],$fresh['agreement']))
    $fresh['data']['contacts'][$link]=$remote
    $first=New-ApprovalFixture 'FocusDemo.exe'
    $second=New-ApprovalFixture 'PaperDemo.exe'
    $p=$first.pact
    $other=$second.pact
    $request=$pactType.GetMethod('Request',$flags).Invoke($other,@($true))
    $reply=$map::new()
    $reply['id']='3' * 32
    $reply['raw']=$request
    $reply['state']='accepted'
    $reply['link']=$link
    $reply['expires']=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+3600
    $reply['reply']=$second.permit
    $fresh['data']['sent']=$map::new()
    $fresh['data']['sent'][$reply['id']]=$reply
    Save-TestProfile
    $me=$profile.GetMethod('Load',$static).Invoke($null,$null)
    $contacts=$profile.GetField('contacts',$flags).GetValue($me)
    $key=$packets.GetMethod('Import',$static).Invoke($null,@($fresh['key'],$false))
    $signer=[Security.Cryptography.ECDsaCng]::new($key)
    try {
        $out=$direct.GetMethod('Outgoing',$static).Invoke($null,@($me,$contacts,$signer))
        foreach($message in $out){$null=$direct.GetMethod('Sent',$static).Invoke($null,@($message['id']))}
    } finally { $signer.Dispose(); $key.Dispose() }
    Open-ApprovalWindow
    $roles.SelectedIndex=1
    $grant=Get-DirectGrant $first
    if (!$grant) { throw 'Expected a valid authenticated direct permit' }
    # Simulate exiting between the device-vault write and the UI callback.
    Assert-View (!(Test-Path ($p.file+'.received-release')) -and !(Invoke-Probe $p.path)) 'a queued permission has no effect before the UI callback'
    $window.Close()
    Open-ApprovalWindow
    $roles.SelectedIndex=1
    $work.Invoke($app,@('正在同步'))
    $appType.GetMethod('ResumeSavedPermits',$flags).Invoke($app,$null)
    Assert-View ($releaseBanner.Visibility -eq 'Collapsed' -and (Test-Path ($p.file+'.received-release')) -and !(Invoke-Probe $p.path)) 'reopening offline while busy recovers an undelivered UI callback without unlocking'
    $work.Invoke($app,(,$null))
    $window.Dispatcher.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
    Assert-View ($releaseBanner.Visibility -eq 'Visible' -and $releaseBadge.Content -eq '1' -and $roles.SelectedIndex -eq 1 -and
      $window.FindName('ReleaseDetail').Text.Contains($p.label)) 'incoming permission has an in-app notice on the other tab'
    Assert-View ((Test-Path ($p.file+'.received-release')) -and !(Test-Path ($p.file+'.done')) -and !(Invoke-Probe $p.path)) 'verified Android-style grant alone does not allow an EXE to run'
    Save-View 'permission-banner'
    Save-View 'permission-compact' 664 452
    Assert-View ($window.FindName('ViewRelease').ActualWidth -ge 80 -and $window.FindName('LaterRelease').ActualWidth -gt 0) 'compact notice keeps both actions visible'
    Invoke-InboxButton 'LaterRelease'
    $trayGrant.Invoke($app,@($grant.psobject.BaseObject))
    Refresh-Inbox
    Assert-View ($releaseBanner.Visibility -eq 'Collapsed' -and $releaseBadge.Content -eq '1' -and !(Invoke-Probe $p.path)) 'later, duplicate and reconnect preserve the locked EXE and a single pending approval'
    $window.Close()
    Open-ApprovalWindow
    Assert-View ($releaseBanner.Visibility -eq 'Visible' -and $releaseBadge.Content -eq '1' -and !(Invoke-Probe $p.path)) 'reopening offline finds the verified permission and preserves execution denial'
    Invoke-InboxButton 'ViewRelease'
    Assert-View ($selector.SelectedItem.id -eq $p.id -and $programs.SelectedIndex -eq 1 -and $releaseBanner.Visibility -eq 'Collapsed' -and
      $rows.Children[2].FindName('Do').Content -eq '确认解锁' -and !(Invoke-Probe $p.path)) 'view navigates to the exact EXE without unlocking'
    $window.FindName('Context').Text='D:\Apps\FocusDemo.exe'
    Save-View 'confirm-unlock'
    Save-View 'confirm-compact' 664 590
    $confirm=$rows.Children[2].FindName('Do')
    $later=$confirm.Parent.Children[0]
    Assert-View ($later.Content -eq '稍后' -and $confirm.ActualWidth -ge 100 -and $window.FindName('Scroll').ScrollableWidth -eq 0) 'compact approval row fits confirm and later'
    $later.RaiseEvent([Windows.RoutedEventArgs]::new($click))
    Assert-View ($rows.Children[2].FindName('Title').Text.Contains('保留') -and !(Invoke-Probe $p.path)) 'local later still blocks execution'
    $appType.GetField('pairing',$flags).SetValue($app,$other)
    $appType.GetField('requestingRelease',$flags).SetValue($app,$true)
    Refresh-Inbox
    Assert-View ($selector.SelectedItem.id -eq $other.id -and $releaseBadge.Content -eq '2' -and !(Invoke-Probe $other.path)) 'approval of a Windows request also remains locked, alongside the first permit'
    $confirm.RaiseEvent([Windows.RoutedEventArgs]::new($click))
    Assert-View (!(Invoke-Probe $p.path) -and !(Invoke-Probe $other.path)) 'a detached button cannot unlock another selected record'
    $rows.Children[2].FindName('Do').RaiseEvent([Windows.RoutedEventArgs]::new($click))
    Assert-View ((Invoke-Probe $other.path) -and !(Invoke-Probe $p.path) -and $releaseBadge.Content -eq '1' -and $window.FindName('State').Text -eq '已解锁') 'confirmation restores exactly one EXE and displays completion'
    Invoke-InboxButton 'ReleaseBadge'
    $old=$rows.Children[2].FindName('Do')
    [IO.File]::WriteAllText(($p.file+'.received-release'),$second.permit)
    $old.RaiseEvent([Windows.RoutedEventArgs]::new($click))
    Assert-View (!(Invoke-Probe $p.path) -and $releaseBadge.Visibility -eq 'Collapsed' -and !(Test-Path ($p.file+'.done'))) 'a changed or mismatched cached permit cannot authorize confirmation'
    [IO.File]::WriteAllText(($p.file+'.received-release'),$first.permit)
    Refresh-Inbox
    $rows.Children[2].FindName('Do').RaiseEvent([Windows.RoutedEventArgs]::new($click))
    $trayGrant.Invoke($app,@($grant.psobject.BaseObject))
    Assert-View ((Invoke-Probe $p.path) -and (Test-Path ($p.file+'.done')) -and $releaseBanner.Visibility -eq 'Collapsed' -and $releaseBadge.Visibility -eq 'Collapsed') 'the original valid permission restores access only on explicit confirmation and cannot be replayed'
    $window.FindName('Context').Text='D:\Apps\FocusDemo.exe'
    Save-View 'unlock-complete'
} finally {
    if ($window) { $window.Close() }
    foreach ($path in @($devices,$store)) {
        if (Test-Path -LiteralPath $path) { Remove-Item -LiteralPath $path -Recurse -Force }
    }
}
