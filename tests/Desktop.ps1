# Build and render the actual desktop views without opening windows or using the real record store.
$ErrorActionPreference = 'Stop'
Set-Location "$PSScriptRoot\.."
& ./windows/build.ps1
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path dist\PactLock.exe).Path)
$flags = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$store = Join-Path ([IO.Path]::GetTempPath()) ('PactUI-' + [guid]::NewGuid().ToString('N'))
$assembly.GetType('Pact').GetField('Store').SetValue($null,$store)
$appType = $assembly.GetType('App')
try {
    $app = $appType.GetConstructor($flags,$null,@([bool]),$null).Invoke(@($false))
    $testPreference = $store + '.star'
    $appType.GetField('starMarker',$flags).SetValue($app,$testPreference)
    $window = $appType.GetField('window',$flags).GetValue($app)
    $dir = (New-Item -Force -ItemType Directory -Path dist\previews).FullName
    function Assert-View($check, $name) {
        if (!$check) { throw "UI assertion failed: $name" }
        Write-Output "PASS $name"
    }
    function Save-View($name, [int]$width=824, [int]$height=623, $root=$window.Content) {
        $size = [Windows.Size]::new($width,$height)
        $root.Measure($size)
        $root.Arrange([Windows.Rect]::new($size))
        $root.UpdateLayout()
        $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($width,$height,96,96,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($root)
        $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $stream = [IO.File]::Create((Join-Path $dir "$name.png"))
        try { $encoder.Save($stream) } finally { $stream.Dispose() }
        Write-Output "Rendered $name"
    }
    $window.Content.Background = $window.Background
    foreach ($entry in @{'PactQr'='policy-build\zxing.dll'; 'PactQrNotice'='windows\ZXing-LICENSE.txt'; 'LeagueLockTemplate'='windows\Policies\lock.template'; 'LeagueRecoveryTemplate'='windows\Policies\recovery.template'; 'LeagueProbe'='policy-build\Probe.exe'; 'PactWindow'='windows\Window.xaml'; 'PactLandscape'='windows\Landscape.xaml'}.GetEnumerator()) {
        $embedded = $assembly.GetManifestResourceStream($entry.Key)
        try {
            $actual = (Get-FileHash -Algorithm SHA256 -InputStream $embedded).Hash
            $source = (Get-FileHash -Algorithm SHA256 -LiteralPath $entry.Value).Hash
            Assert-View ($source -eq $actual) ("embedded resource matches " + $entry.Value)
        } finally { $embedded.Dispose() }
    }
    Assert-View ('PactConnect' -notin $assembly.GetManifestResourceNames() -and !$assembly.GetType('PairBridge')) 'native app has no pairing web page or local HTTP bridge'
    Assert-View ('LeagueSigner' -notin $assembly.GetManifestResourceNames()) 'no external signing script in the package'
    Assert-View ('LeaguePolicy' -notin $assembly.GetManifestResourceNames()) 'no embedded unsigned policy'
    Assert-View ($appType.GetMethod('UiTest',$flags).Invoke($app,$null)) 'two roles and nested program tabs'
    $roles = $window.FindName('Roles')
    $programs = $window.FindName('Programs')
    $rows = $window.FindName('Rows')
    Assert-View ($roles.Items[0].Header -eq '锁定本机程序' -and $roles.Items[1].Header -eq '代管朋友程序') 'role labels'
    Assert-View ($programs.Items[0].Header -eq '英雄联盟' -and $programs.Items[1].Header -eq '其他程序') 'local program labels'
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '选择目录' -and
        $window.FindName('GameDirectory').Visibility -eq 'Visible' -and
        $rows.Children[2].FindName('Do').Visibility -eq 'Collapsed' -and
        !$appType.GetField('saveOffline',$flags).GetValue($app)) 'select the game folder before online or offline custody'
    function Assert-RefreshOnly($view) {
        $items=$window.FindName('More').ContextMenu.Items
        Assert-View ($items.Count -eq 1 -and $items[0].Header -eq '刷新状态' -and $items[0].InputGestureText -eq 'F5') ("only refresh on " + $view)
    }
    Assert-RefreshOnly 'League home'
    $pickProgram=$window.FindName('NewProgram')
    Assert-View ($pickProgram.Visibility -eq 'Collapsed') 'EXE picker is hidden for League'
    Save-View 'league'
    Save-View 'compact' 664 590
    Assert-View ($window.FindName('Scroll').ScrollableHeight -le 1) 'compact window shows both actions and scope without scrolling'
    & "$PSScriptRoot\GameSetup.ps1"
    $programs.SelectedIndex = 1
    Assert-View ($window.FindName('GameDirectory').Visibility -eq 'Collapsed') 'League picker is hidden for other programs'
    Assert-RefreshOnly 'other programs'
    $history=$window.FindName('Records')
    Assert-View ($pickProgram.IsEnabled -and $pickProgram.Content -eq '选择新程序' -and $pickProgram.Visibility -eq 'Visible' -and
        $history.Visibility -eq 'Collapsed' -and $history.Items.Count -eq 0) 'direct EXE picker before the first record, no placeholder entry'
    Save-View 'other'
    . "$PSScriptRoot\ProgramPicker.ps1"
    $roles.SelectedIndex = 1
    Assert-View ($pickProgram.Visibility -eq 'Collapsed') 'EXE picker is hidden while keeping keys'
    Assert-View ($window.FindName('Local').Visibility -eq 'Collapsed') 'no local controls in friend mode'
    Assert-View ('打开离线密钥' -in $window.FindName('More').ContextMenu.Items.Header) 'offline custody available in menu'
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '生成配对码' -and $rows.Children[2].FindName('Do').Content -eq '识别二维码') 'built-in pairing code and QR importer'
    Save-View 'friend'
    $rows.Children.Clear()
    $appType.GetMethod('Header',$flags).Invoke($app,@('我代管的程序','已保管','实时在线  ·  已配对 1 台设备','Users',$true))
    $appType.GetMethod('Hint',$flags).Invoke($app,@('换电脑前请从「更多」备份密钥和恢复包。',$false))
    $rowType=$assembly.GetType('FriendUnlock+View')
    $managed=[Array]::CreateInstance($rowType,1)
    $item=[Activator]::CreateInstance($rowType)
    $item.id='5a2c61bd'.PadRight(56,'0')
    $item.label='Example.exe'
    $item.alias='小林'
    $item.phase='locked'
    $item.hasKey=$true
    $managed[0]=$item
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '给朋友解锁' -and $rows.Children[0].FindName('Do').IsEnabled) 'paired guardian has a one-click release action'
    Save-View 'friend-direct'
    $rows.Children.Clear()
    $item.hasKey=$false
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '关联原密钥') 'old custody requires one local association'
    $item.label='英雄联盟 · 国服（6 个程序）'
    $item.hasKey=$true
    $item.phase='waiting'
    $rows.Children.Clear()
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Detail').Text.Contains('等待朋友的签名请求') -and
      $rows.Children[0].FindName('Do').Visibility -eq 'Collapsed') 'paired guardian waits for auto delivery instead of prompting for a file'
    $item.signing='review'
    $noRequests=[Array]::CreateInstance([Collections.Generic.Dictionary[string,object]],0)
    $null=$appType.GetMethod('UpdateRequests',$flags).Invoke($app,@($null,$noRequests,$managed))
    $appType.GetMethod('Header',$flags).Invoke($app,@('我代管的程序','待处理','实时在线  ·  已配对 1 台设备','Users',$false))

    $rows.Children.Clear()
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '签发并回传' -and $rows.Children[0].FindName('Do').IsEnabled) 'paired guardian approves and returns guard directly'
    Assert-View ($window.FindName('RequestBadge').Visibility -eq 'Visible' -and !$window.FindName('DropBox')) 'pending signature has a visible tab indicator without file controls'
    Assert-View ($window.FindName('RequestCount').Text -eq '1' -and $window.FindName('RequestAction').Text.Contains('签发')) 'a signature review has one actionable notice'
    $appType.GetMethod('DismissRequest',$flags).Invoke($app,$null)
    $window.FindName('More').Visibility='Visible'
    Save-View 'paired-sign' 664 590
    Assert-View ($window.FindName('Scroll').ScrollableHeight -le 1) 'review and backup reminder fit the compact window'
    $panel=$appType.GetMethod('SigningPanel',$flags).Invoke($app,@('「小林」 · 英雄联盟 · 委托 5a2c61bd'))
    $next=$panel.FindName('Proceed')
    Assert-View ($next.IsEnabled -and !$next.IsDefault -and $next.Content -eq '创建证书' -and
        $panel.FindName('Later').IsCancel) 'explicit enrollment and safe cancellation'
    Assert-View (!$panel.FindName('Needed') -and !$panel.FindName('Sdk') -and !$panel.FindName('Instructions') -and
        $panel.FindName('PickExisting').Visibility -eq 'Visible' -and
        $panel.FindName('SetupNote').Text.Contains('已内置')) 'no external tool setup or edition gate'
    Assert-View ($panel.FindName('Explanation').Text.Contains('不可导出') -and
        $panel.FindName('Explanation').Text.Contains('SHA256RSA')) 'local signing consent shown'
    $preview=[Windows.Controls.Border]::new()
    $preview.Background=[Windows.Media.Brushes]::White
    $preview.SetValue([Windows.Documents.TextElement]::FontFamilyProperty,$window.FontFamily)
    $preview.SetValue([Windows.Documents.TextElement]::FontSizeProperty,[double]14)
    $preview.SetValue([Windows.Documents.TextElement]::ForegroundProperty,$window.Foreground)
    $preview.Child=$panel
    $preview.Measure([Windows.Size]::new(488,800))
    Save-View 'certificate-create' 488 ([math]::Ceiling($preview.DesiredSize.Height)) $preview
    Assert-View ($panel.ScrollableHeight -le 1 -and $next.ActualWidth -gt 115) 'enrollment panel fits'
    $item.signing='returned'
    $noRequests=[Array]::CreateInstance([Collections.Generic.Dictionary[string,object]],0)
    $null=$appType.GetMethod('UpdateRequests',$flags).Invoke($app,@($null,$noRequests,$managed))
    $item.canResend=$true
    $rows.Children.Clear()
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '重新回传') 'a lost guardian reply can be resent without changing the signing pair'
    Assert-View ($window.FindName('RequestBadge').Visibility -eq 'Collapsed') 'signing badge clears after approval'
    $item.signing='saved'
    $rows.Children.Clear()
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Detail').Text.Contains('等待确认锁定')) 'verified delivery is distinct from installation'
    $item.hasRecovery=$true
    $rows.Children.Clear()
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '给朋友解锁' -and $rows.Children[0].FindName('Detail').Text.Contains('恢复包')) 'keeper can return an approved recovery before a final lock notice'
    Assert-View ($window.FindName('More').ContextMenu.Items.Header -match '离线导出解锁文件') 'keeper can export both signed files from an associated archive'
    Save-View 'friend-recovery'
    $item.hasRecovery=$false
    $item.signing=$null
    $item.canResend=$false
    $item.phase='locked'
    $item.needsRecovery=$true
    $rows.Children.Clear()
    $appType.GetMethod('ManagedRows',$flags).Invoke($app,(,$managed))
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '关联恢复包') 'prior signed locks require original recovery before direct release'
    $demo = [Activator]::CreateInstance($assembly.GetType('Pact'))
    $demo.label = '英雄联盟 · 国服（6 个程序）'
    $demo.id = '193d7fea'.PadRight(56,'0')
    $appType.GetField('friend',$flags).SetValue($app,$demo)
    $appType.GetMethod('Render',$flags).Invoke($app,$null)
    Assert-View ($window.FindName('More').Visibility -eq 'Visible') 'custody menu returns when a key is open'
    Assert-View ($rows.Children[2].FindName('Do').Content -eq '签发 WDAC 策略' -and $rows.Children[4].FindName('Do').Content -eq '导出解锁文件' -and $rows.Children[4].FindName('Detail').Text.Contains('.plrestore') -and $rows.Children[4].FindName('Detail').Text.Contains('.release')) 'League custodian exports both release and restoration from the open-key screen'
    Save-View 'friend-ready'
    Assert-View ($window.FindName('Scroll').ScrollableHeight -le 1) 'signing requirements visible on the default custodian screen'
    $roles.SelectedIndex = 0
    $programs.SelectedIndex = 0
    $demo.file = Join-Path $store ($demo.id+'.pact')
    $game = [Activator]::CreateInstance($assembly.GetType('League'))
    $game.record = $demo
    $game.root = 'D:\Games\英雄联盟'
    foreach($state in @('queued','sent','review','receiving','declined','windows','expired','invalid','unavailable')){
        $rows.Children.Clear()
        $appType.GetMethod('OnlinePolicyStep',$flags).Invoke($app,@($game,$state,'小林'))
        $action=$rows.Children[0].FindName('Do')
        if($state -in 'queued','sent','review','receiving'){
            Assert-View ($action.Visibility -eq 'Collapsed') ("no duplicate action during policy transfer " + $state)
        }else{
            Assert-View ($action.IsEnabled) ("recoverable policy state " + $state)
        }
    }
    function Render-Game([int]$count,[int]$lost,[bool]$active,[bool]$pending,[bool]$copies) {
        $rows.Children.Clear()
        $appType.GetMethod('GameRecordView',$flags).Invoke($app,@($game,$count,$lost,$active,$pending,$copies))
    }
    function Render-Recovery([int]$count,[int]$lost,[bool]$copies,[bool]$loaded,[bool]$executable,$restarted,[int]$updated=0,[bool]$invalid=$false) {
        $kind=$assembly.GetType('SignedProtection+RecoveryProgress',$true)
        $status=[Activator]::CreateInstance($kind,$true)
        foreach($entry in @{Restricted=$count;Missing=$lost;Legacy=$copies;Loaded=$loaded;Executable=$executable;Restarted=$restarted;Updated=$updated;Invalid=$invalid}.GetEnumerator()){
            $kind.GetField($entry.Key,$flags).SetValue($status,$entry.Value)
        }
        $appType.GetMethod('DrawRecovery',$flags).Invoke($app,@($game,$status))
    }
    $rows.Children.Clear()
    $appType.GetMethod('DrawReleased',$flags).Invoke($app,@($game.root))
    Assert-View ($window.Title -ceq '网瘾戒毒锁·PactLock' -and $window.FindName('State').Text -eq '已解锁' -and
        $window.FindName('State').Foreground -eq [Windows.Media.Brushes]::PaleGreen -and
        $rows.Children[0].FindName('Detail').Text.Contains('无需重启') -and $rows.Children[0].FindName('Do').Visibility -eq 'Collapsed') 'green immediate unlock does not ask for a restart'
    Assert-View ($rows.Children.Count -eq 3 -and $rows.Children[2].FindName('Do').Content -eq '配对朋友') 'a new lock is immediately available'
    Save-View 'unlocked'
    Save-View 'unlocked-compact' 664 546
    Assert-View ($window.FindName('Scroll').ScrollableHeight -le 1) 'unlocked view fits compact window'
    $rows.Children.Clear()
    $appType.GetMethod('DrawManagedRelease',$flags).Invoke($app,@($game,$false))
    Assert-View ($window.FindName('State').Text -eq '已解锁' -and $rows.Children[2].FindName('Do').Content -eq '核对清理进度') 'managed access separated from external retirement'
    Save-View 'managed-access'
    Render-Recovery 0 0 $false $true $true $false
    Assert-View ($window.FindName('State').Text -eq '已放行' -and $rows.Children[0].FindName('Title').Text -eq '游戏限制已解除' -and
        $rows.Children[2].FindName('Do').Content -eq '完成解锁') 'a previously saved approval can finish without a reboot'
    Save-View 'recovery-allowed'
    Save-View 'recovery-allowed-compact' 664 546
    Assert-View ($window.FindName('Scroll').ScrollableHeight -le 1) 'access and action fit the compact window'
    Render-Recovery 0 0 $false $true $true $false 6
    Assert-View ($window.FindName('State').Text -eq '已放行' -and $rows.Children[0].FindName('Detail').Text.Contains('游戏已更新') -and
        $rows.Children[2].FindName('Do').Content -eq '完成解锁') 'updated installation can finish the previous release immediately'
    Save-View 'recovery-updated' 664 546
    Assert-View ($window.FindName('Scroll').ScrollableHeight -le 1) 'updated release fits compact window'
    Render-Recovery 0 0 $false $true $false $false 5 $true
    Assert-View ($window.FindName('State').Text -eq '恢复待核对' -and $rows.Children[2].FindName('Do').Content -eq '刷新状态') 'invalid replacement never offers immediate completion'
    Render-Recovery 0 0 $false $true $true $true
    Assert-View ($rows.Children[2].FindName('Do').Content -eq '完成清理' -and $rows.Children[2].FindName('Do').IsEnabled -and
        !$window.FindName('Hint').Text.Contains('重启')) 'an older recovery can finish cleanup after a full restart'
    Save-View 'recovery-cleanup'
    Render-Recovery 6 0 $false $true $false $false
    Assert-View ($window.FindName('State').Text -eq '可以解锁' -and $rows.Children[0].FindName('Title').Text.Contains('6 个') -and
        $rows.Children[2].FindName('Do').Content -eq '继续解锁') 'upgrading can restore all six originals in the current session'
    Save-View 'recovery-restricted' 664 546
    Render-Recovery 2 0 $false $true $false $true
    Assert-View ($rows.Children[0].FindName('Title').Text.Contains('2 个') -and $rows.Children[2].FindName('Do').Content -eq '继续解锁') 'a partial lock needs permission restoration'
    Render-Recovery 0 0 $true $true $true $false
    Assert-View ($rows.Children[0].FindName('Title').Text.Contains('旧版副本防护') -and $rows.Children[2].FindName('Do').Visibility -eq 'Collapsed') 'an active legacy policy is not mistaken for clear access'
    Render-Recovery 0 1 $false $true $true $false
    Assert-View ($rows.Children[0].FindName('Title').Text.Contains('缺失') -and $rows.Children[2].FindName('Do').Content -eq '刷新状态') 'a missing original cannot show clear access'
    Render-Recovery 0 0 $false $false $true $true
    Assert-View ($window.FindName('State').Text -eq '恢复待核对' -and $rows.Children[2].FindName('Do').Content -eq '继续核对') 'no access claim without a matching current activation'
    Render-Recovery 0 0 $false $true $false $null
    Assert-View ($window.FindName('State').Text -eq '恢复待核对' -and $rows.Children[2].FindName('Do').IsEnabled) 'unknown boot or file permissions preserve the verification path'
    $demo.export = Join-Path $store 'deleted.pkey'
    Render-Game 0 0 $false $false $false
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '重新生成密钥' -and $rows.Children[0].FindName('Do').IsEnabled -and $rows.Children[2].FindName('Do').IsEnabled) 'lost game key offers both replacement and original receipt import'
    Save-View 'lost-key' 664 590
    Render-Game 1 0 $false $false $false
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '导入回执') 'partial restriction cannot be reset even without a pending marker'
    Render-Game 0 0 $false $false $true
    Assert-View ($rows.Children[2].FindName('Do').Content -eq '导入解锁许可') 'copy protection prevents reissue'
    $programs.SelectedIndex=1
    $selector=$window.FindName('Records')
    $demo.label='Example.exe'
    $demo.path='D:\Example.exe'
    $null=$selector.Items.Add($demo)
    $selector.SelectedItem=$demo
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '重新生成密钥' -and $rows.Children[2].FindName('Do').IsEnabled) 'single EXE can regenerate a lost key'
    $cancel = $window.FindName('CancelLock')
    Assert-View ($cancel.Visibility -eq 'Visible' -and $cancel.Content -eq '取消锁定' -and $null -ne $cancel.Tag) 'cancel is visible on an unfinished offline EXE delegation'
    Save-View 'cancel-lock'
    Save-View 'cancel-lock-compact' 664 590
    Assert-View ($cancel.ActualWidth -gt 70 -and $cancel.ActualHeight -ge 28 -and $window.FindName('Scroll').ScrollableHeight -le 1) 'cancel fits the compact window without scrolling'
    $selector.Items.Remove($demo)
    $programs.SelectedIndex=0
    Assert-View ($cancel.Visibility -eq 'Collapsed' -and $null -eq $cancel.Tag) 'no stale cancel action after switching targets'
    $demo.label='英雄联盟 · 国服（6 个程序）'
    $appType.GetField('pairing',$flags).SetValue($app,$demo)
    foreach ($release in $false,$true) {
        $appType.GetField('requestingRelease',$flags).SetValue($app,$release)
        $rows.Children.Clear()
        $appType.GetMethod('PairView',$flags).Invoke($app,@($true))
        Assert-View (($window.FindName('PairReset').Visibility -eq 'Visible') -ne $release) "remote reset only before locking, release=$release"
        Assert-View (($cancel.Visibility -eq 'Visible') -ne $release) "remote cancel only before locking, release=$release"
        if (!$release) { Save-View 'remote-reset' }
    }
    $appType.GetField('requestingRelease',$flags).SetValue($app,$false)
    $appType.GetField('pairing',$flags).SetValue($app,$null)
    Render-Game 6 0 $true $false $true
    Assert-RefreshOnly 'locked League'
    Assert-View ($cancel.Visibility -eq 'Collapsed' -and $null -eq $cancel.Tag) 'active protection cannot be cancelled'
    Assert-View ($window.FindName('State').Text -eq '旧版锁定' -and $rows.Children[0].FindName('Do').Content -eq '导出签名请求' -and $rows.Children[2].FindName('Do').Content -eq '导入解锁许可') 'existing unsigned lock shows upgrade with compatible release'
    Save-View 'legacy'
    $demo.file = $store + '.sample'
    try {
        [IO.File]::WriteAllText(($demo.file+'.wdac-request'),'requested')
        Render-Game 0 0 $false $true $false
        Assert-View ($rows.Children[0].FindName('Do').Content -eq '重新生成密钥' -and $rows.Children[2].FindName('Do').Content -eq '导入并锁定') 'requested guard is still replaceable'
        Save-View 'wdac-waiting' 664 590
        [IO.File]::WriteAllText(($demo.file+'.wdac-guard'),'guard')
        Render-Game 0 0 $false $true $false
        Assert-View ($rows.Children[0].FindName('Do').Content -eq '重新生成密钥' -and $rows.Children[2].FindName('Do').Content -eq '继续锁定') 'cached guard alone cannot confirm protection'
        [IO.File]::WriteAllText(($demo.file+'.wdac-started'),'started')
        Render-Game 0 0 $false $true $false
        Assert-View ($rows.Children[0].FindName('Do').Content -eq '继续锁定' -and $rows.Children[2].FindName('Do').Content -eq '导入解锁文件') 'offline interrupted submission prohibits key replacement and preserves file release'
        $exportFile=$demo.export
        $demo.export=''
        Render-Game 0 0 $false $true $false
        Assert-View ($window.FindName('State').Text -eq '锁定尚未完成' -and $rows.Children[0].FindName('Do').Content -eq '继续锁定' -and $rows.Children[2].FindName('Do').Content -eq '申请解锁') 'no reboot claim for an interrupted paired submission'
        Save-View 'wdac-resume'
        $signing=[Security.Cryptography.ECDsaCng]::new(256)
        try {
            $demo.pub=[Convert]::ToBase64String($signing.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
            $tempSecret=[Convert]::ToBase64String($signing.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPrivateBlob))
            [IO.File]::WriteAllText(($demo.file+'.received-release'),$demo.Sign($tempSecret,$true))
        } finally { $signing.Dispose(); $tempSecret=$null }
        Render-Game 0 0 $false $true $false
        Assert-View ($rows.Children[0].FindName('Title').Text -eq '已验证朋友的解锁许可' -and $rows.Children[2].FindName('Do').Content -eq '重新请求' -and
            $appType.GetField('openOffline',$flags).GetValue($app) -and $window.FindName('Hint').Text.Contains('Ctrl+O')) 'approved interrupted lock waits for automatic recovery with offline fallback'
        Assert-RefreshOnly 'waiting for recovery'
        Save-View 'wdac-receiving'
        [IO.File]::WriteAllText(($demo.file+'.wdac-recovery'),'saved')
        Render-Game 0 0 $false $true $false
        Assert-View ($rows.Children[2].FindName('Do').Content -eq '确认解锁') 'received archive offers local confirmation'
        Save-View 'wdac-restore-ready'
        [IO.File]::Delete($demo.file+'.wdac-recovery')
        [IO.File]::Delete($demo.file+'.received-release')
        [IO.File]::WriteAllText(($demo.file+'.wdac-installed'),'installed')
        Render-Game 0 0 $false $true $false
        Assert-View ($rows.Children[0].FindName('Do').Content -eq '继续锁定') 'partial originals are not marked ready for restart'
        Render-Game 6 0 $false $true $false
        Assert-View ($rows.Children[0].FindName('Do').Visibility -eq 'Collapsed' -and $window.FindName('State').Text -ne '已锁定') 'legacy readback alone cannot turn green or require a reboot click'
        $demo.export=$exportFile
        Assert-RefreshOnly 'automatic signed policy check'
        Save-View 'wdac-reboot'
        [IO.File]::WriteAllText(($demo.file+'.wdac-recovering'),'restoring')
        Render-Game 6 0 $true $false $false
        Assert-View ($window.FindName('State').Text -eq '正在恢复') 'recovery is never shown as a confirmed lock'
        [IO.File]::Delete($demo.file+'.wdac-recovering')
        [IO.File]::WriteAllText(($demo.file+'.wdac-started'),'sent|managed')
        Render-Game 0 0 $false $true $false
        Assert-View ($window.FindName('State').Text -eq '待部署核验' -and $rows.Children[0].FindName('Do').Content -eq '核验或导出') 'managed export is pending, never a completed lock'
        Save-View 'managed-verify' 664 590
        [IO.File]::WriteAllText(($demo.file+'.wdac-recovering'),'sent')
        Render-Game 6 0 $true $false $false
        Assert-View ($rows.Children[0].FindName('Title').Text -eq '等待核验恢复策略') 'managed recovery has a separate deployment step'
        [IO.File]::WriteAllText(($demo.file+'.wdac-restored'),'verified')
        Render-Game 6 0 $true $false $false
        Assert-View ($rows.Children[0].FindName('Title').Text -eq '恢复策略已核验' -and $rows.Children[0].FindName('Detail').Text.Contains('撤回')) 'verified managed recovery needs explicit retirement'
    } finally {
        [IO.File]::Delete($demo.file+'.received-release')
        foreach($kind in 'request','guard','started','installed','recovery','recovering','restored') {
            [IO.File]::Delete($demo.file+'.wdac-'+$kind)
        }
        $demo.file=Join-Path $store ($demo.id+'.pact')
    }
    Render-Game 6 0 $true $false $true
    $offer = $appType.GetMethod('OfferStar',$flags)
    $star = $window.FindName('StarInvite')
    $trial = $assembly.GetType('Pact').GetMethod('Trial',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
    $offer.Invoke($app,@($trial,$true))
    $offer.Invoke($app,@($demo,$false))
    Assert-View ($star.Visibility -eq 'Collapsed' -and !(Test-Path -LiteralPath $testPreference)) 'no Star prompt during rehearsal, release or normal rendering'
    $offer.Invoke($app,@($demo,$true))
    Assert-View ($star.Visibility -eq 'Visible' -and !$window.FindName('Main').IsEnabled) 'first successful lock offers optional feedback'
    Save-View 'star-invitation'
    Save-View 'star-compact' 664 450
    $click=[Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent)
    $window.FindName('SkipStar').RaiseEvent($click)
    $offer.Invoke($app,@($demo,$true))
    Assert-View ($star.Visibility -eq 'Collapsed' -and $window.FindName('Main').IsEnabled -and (Get-Item $testPreference).Length -eq 0) 'skipping dismisses permanently and stores no user data'
    $appType.GetField('starMarker',$flags).SetValue($app,(Join-Path $testPreference 'read-only'))
    $offer.Invoke($app,@($demo,$true))
    Assert-View ($star.Visibility -eq 'Collapsed') 'unavailable preferences do not block the user'
    $appType.GetField('starMarker',$flags).SetValue($app,$testPreference)
    Remove-Item -LiteralPath $testPreference
    $script:openedUrl=$null
    $appType.GetField('visitProject',$flags).SetValue($app,[Action[string]]{param($url) $script:openedUrl=$url})
    $offer.Invoke($app,@($demo,$true))
    $window.FindName('OpenStar').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Assert-View ($star.Visibility -eq 'Collapsed' -and $script:openedUrl -ceq 'https://github.com/Sloan-Yang/PactLock') 'explicit Star opens just the project URL'
    $script:openedUrl=$null
    $entry=$window.FindName('StarEntry')
    Assert-View ($entry.Visibility -eq 'Visible' -and $entry.IsEnabled) 'persistent top bar Star entry'
    $entry.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Assert-View ($star.Visibility -eq 'Visible' -and !$script:openedUrl) 'manual Star shows the prompt without navigation'
    $window.FindName('SkipStar').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Assert-View ($star.Visibility -eq 'Collapsed' -and !$script:openedUrl) 'dismissing manual Star does not navigate'
    $entry.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    $window.FindName('OpenStar').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    Assert-View ($star.Visibility -eq 'Collapsed' -and $script:openedUrl -ceq 'https://github.com/Sloan-Yang/PactLock') 'manual Star can reopen after dismissal'
    Render-Game 6 0 $true $false $false
    Assert-View ($rows.Children[0].FindName('Do').Content -eq '导出签名请求') 'existing ACL-only records cannot start unsigned protection'
    Render-Game 0 6 $false $true $false
    Assert-View ($rows.Children[0].FindName('Do').Content -ne '重新生成密钥' -and $rows.Children[2].FindName('Do').Content -eq '导入解锁许可') 'interrupted lock with missing originals keeps a release path'
    Render-Game 5 1 $true $false $true
    Assert-View ($window.FindName('State').Text -ne '已锁定' -and $rows.Children[2].FindName('Do').IsEnabled) 'changed originals do not show fully locked'
    $testPact=$assembly.GetType('Pact').GetMethod('Trial',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,$null)
    $appType.GetField('pairing',$flags).SetValue($app,$testPact)
    $window.FindName('Local').Visibility='Collapsed'
    $window.FindName('Region').Visibility='Collapsed'
    $rows.Children.Clear()
    $appType.GetMethod('PairView',$flags).Invoke($app,@($true))
    $rows.Children.Clear()
    $appType.GetMethod('PairCode',$flags).Invoke($app,@('RABC2345WXYZ','12:30:00 前有效',[Action]{}))
    Assert-View ($rows.Children[0].Children[0].Children[1].Text -eq 'RABC 2345 WXYZ') 'native pairing code visible'
    Save-View 'trial-invite'
    $qr=$assembly.GetType('PairQr')
    $static=[Reflection.BindingFlags]'Static,NonPublic'
    $code=$qr.GetMethod('Decode',$static).Invoke($null,@([string](Join-Path $dir 'trial-invite.png')))
    Assert-View ($code -eq 'RABC2345WXYZ') 'scan the QR from an actual rendered WPF window'
    $appType.GetField('pairing',$flags).SetValue($app,$null)
    $appType.GetField('trial',$flags).SetValue($app,$testPact)
    $appType.GetMethod('Render',$flags).Invoke($app,$null)
    Assert-View ($rows.Children[2].FindName('Do').Content -eq '申请测试解锁') 'trial can confirm that the custodian retained the key'
    Save-View 'trial-saved'
    $testPact.GetType().GetProperty('TrialComplete',$flags).GetSetMethod($true).Invoke($testPact,@($true))
    $appType.GetMethod('Render',$flags).Invoke($app,$null)
    Assert-View ($window.FindName('State').Text -eq '测试通过') 'trial shows confirmation without offering real locks'
    $trialHint=$window.FindName('Hint').Text
    Assert-View ($trialHint.Contains('自动创建新密钥') -and !$trialHint.Contains('重新生成')) 'trial reuses the pairing and explains automatic key creation'
    Save-View 'trial-passed'
    # Build synthetic, in-memory previews. Do not connect or save a profile.
    $appType.GetField('trial',$flags).SetValue($app,$null)
    $appType.GetField('friend',$flags).SetValue($app,$null)
    $roles.SelectedIndex=1
    $mailType=$assembly.GetType('NativeMail')
    $profile=$mailType.GetMethod('Create',$static).Invoke($null,$null)
    $map=[Collections.Generic.Dictionary[string,object]]
    $mail=$mailType.GetConstructor($flags,$null,@($map),$null).Invoke(@($profile))
    $me=$mailType.GetField('me',$flags).GetValue($mail)
    $link='a' * 32
    $pending=$map::new()
    $pending['id']=$link
    $pending['confirmed']=$false
    $pending['fingerprint']='9A85104CA913441D'
    $pending['deadline']=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+240
    $profile['data']['pending']=$pending
    $rows.Children.Clear()
    $appType.GetMethod('Header',$flags).Invoke($app,@('添加朋友设备','实时在线','配对一次，以后直接收发申请','Users',$true))
    $appType.GetMethod('BindingView',$flags).Invoke($app,@($mail))
    Assert-View ($rows.Children[0].FindName('Title').Text -eq '9A85 104C A913 441D') 'local fingerprint displayed before confirmation'
    Save-View 'pair-confirm'
    $profile['data']['pending']=$null
    $contactType=$assembly.GetType('PairedContact')
    $contact=[Activator]::CreateInstance($contactType,$true)
    $contactType.GetField('alias',$flags).SetValue($contact,'小林')
    $contactType.GetField('id',$flags).SetValue($contact,[string]$link)
    $contactType.GetField('peer',$flags).SetValue($contact,[string]('b' * 64))
    $me.GetType().GetField('contacts',$flags).GetValue($me)[$link]=$contact
    $req=$map::new()
    $req['link']=$link
    $req['id']='c' * 32
    $empty=[Array]::CreateInstance($rowType,0)
    $single=[Array]::CreateInstance($map,1)
    $single[0]=$req
    foreach($label in 'PactLock 配对测试','英雄联盟 · 国服（6 个程序）'){
        $isLeague=$label -eq '英雄联盟 · 国服（6 个程序）'
        $req['raw']='Pact1-request|'+'5a2c61bd'.PadRight(56,'0')+'|'+[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes($label))
        $rows.Children.Clear()
        $appType.GetMethod('Header',$flags).Invoke($app,@('我代管的程序','待处理','实时在线  ·  已配对 1 台设备','Users',$false))
        $appType.GetMethod('Hint',$flags).Invoke($app,@('请核对朋友、应用和委托编号。私钥和恢复包保存在本机。',$false))
        $null=$appType.GetMethod('UpdateRequests',$flags).Invoke($app,@($mail,$single,$empty))
        $appType.GetMethod('DismissRequest',$flags).Invoke($app,$null)
        $appType.GetMethod('IncomingRow',$flags).Invoke($app,@($mail,$req,$empty))
        $name=if($isLeague){'保管并签发'}else{'同意保管'}
        Assert-View ($rows.Children[0].FindName('Do').Content -eq $name) 'custody decision is in the native inbox'
        if($isLeague){Save-View 'league-approve'}else{Save-View 'pair-receive'}
    }
    Assert-View (!(Test-Path $store)) 'UI did not write any records'
    # Use the actual encrypted profile and inbox renderer, but only in the
    # isolated directory set above. Never start the network or use real locks.
    $vault=$assembly.GetType('DeviceVault')
    $devices=$vault.GetProperty('Folder',$static).GetValue($null)
    if ($devices -ne ($store+'.devices') -or (Test-Path $devices)) { throw 'Expected an empty temporary device profile' }
    $packets=$assembly.GetType('DevicePackets')
    $serializer=$packets.GetMethod('Json',$static).Invoke($null,$null)
    $fresh=$mailType.GetMethod('Create',$static).Invoke($null,$null)
    $peer=$mailType.GetMethod('Create',$static).Invoke($null,$null)
    $identity=$packets.GetMethod('Identity',$static)
    $owner=$identity.Invoke($null,@($fresh['signing'],$fresh['agreement']))
    $guest=$identity.Invoke($null,@($peer['signing'],$peer['agreement']))
    $remote=$map::new()
    $remote['id']=$link
    $remote['alias']='小林'
    $remote['peer']=$guest
    $remote['signing']=$peer['signing']
    $remote['agreement']=$peer['agreement']
    $remote['owner']=$owner
    $remote['guest']=$guest
    $remote['invitation']='8' * 32
    $remote['active']=$true
    $fresh['data']['contacts'][$link]=$remote
    $invite='e' * 32
    $unlock='d' * 32
    $messages=$fresh['data']['incoming']
    function Add-TestRequest($key,$body) {
        $m=$map::new()
        $m['id']=$key
        $m['link']=$link
        $m['expires']=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()+3600
        $m['raw']=$body
        $messages[$key]=$m
    }
    function Save-TestProfile {
        $old=$fresh['version']
        $fresh['version']=$old+1
        $bytes=[Text.Encoding]::UTF8.GetBytes([string]$old+[char]10+$serializer.Serialize($fresh))
        if (!$vault.GetMethod('Save',$static).Invoke($null,(,$bytes))) { throw 'Could not save test inbox' }
    }
    function Refresh-Inbox { $appType.GetMethod('RefreshFriends',$flags).Invoke($app,$null) }
    function Invoke-InboxButton($name) {
        $window.FindName($name).RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
    }
    try {
        $roles.SelectedIndex=0
        $programs.SelectedIndex=1
        Refresh-Inbox
        $banner=$window.FindName('RequestBanner')
        $badge=$window.FindName('RequestBadge')
        $count=$window.FindName('RequestCount')
        $encoded=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('PotPlayerMini64.exe'))
        Add-TestRequest $invite ('Pact1-request|'+'5a2c61bd'.PadRight(56,'0')+'|'+$encoded)
        $work=$appType.GetMethod('Working',$flags)
        $work.Invoke($app,@('正在同步'))
        Save-TestProfile
        Refresh-Inbox
        Assert-View ($banner.Visibility -eq 'Collapsed' -and $appType.GetField('refreshAfterWork',$flags).GetValue($app)) 'requests cannot interrupt an active operation'
        $work.Invoke($app,(,$null))
        $window.Dispatcher.Invoke([Action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
        Assert-View ($roles.SelectedIndex -eq 0 -and $programs.SelectedIndex -eq 1 -and $banner.Visibility -eq 'Visible') 'in-app invitation arrives without tray click or tab change'
        Assert-View ($count.Text -eq '1' -and $window.FindName('RequestSender').Text -eq '小林' -and $window.FindName('RequestAction').Text -eq '邀请你保管' -and $window.FindName('RequestDetail').Text.Contains('PotPlayerMini64.exe')) 'banner identifies the friend, action and application'
        Save-View 'request-banner'
        Save-View 'request-compact' 664 452
        Assert-View ($window.FindName('ViewRequest').ActualWidth -ge 80 -and $window.FindName('DismissRequest').ActualWidth -gt 0 -and $window.FindName('Scroll').ScrollableWidth -eq 0) 'compact layout keeps banner actions available'
        Invoke-InboxButton 'DismissRequest'
        Refresh-Inbox
        Refresh-Inbox
        Assert-View ($banner.Visibility -eq 'Collapsed' -and $count.Text -eq '1' -and $badge.Visibility -eq 'Visible') 'dismissal keeps the request without replaying on reconnect'
        $messages[$invite]['expires']=[DateTimeOffset]::UtcNow.ToUnixTimeSeconds()-1
        Save-TestProfile
        Refresh-Inbox
        Assert-View ($badge.Visibility -eq 'Collapsed' -and !$appType.GetField('requestExpiry',$flags).GetValue($app).IsEnabled) 'an expired request does not leave a stale badge or timer'
        $invite='f' * 32
        Add-TestRequest $invite ('Pact1-request|'+'5a2c61bd'.PadRight(56,'0')+'|'+$encoded)
        Save-TestProfile
        Refresh-Inbox
        Assert-View ($banner.Visibility -eq 'Visible' -and $count.Text -eq '1') 'a fresh request with the same label gets its own alert'
        Invoke-InboxButton 'DismissRequest'
        $roles.SelectedIndex=1
        Assert-View ($rows.Children[0].Tag -eq $invite -and $rows.Children[0].FindName('Do').Content -eq '同意保管') 'manual navigation also shows the pending request'
        $pub=[Security.Cryptography.ECDsaCng]::new(256)
        try { $encodedKey=[Convert]::ToBase64String($pub.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)) }
        finally { $pub.Dispose() }
        $game=[Convert]::ToBase64String([Text.Encoding]::UTF8.GetBytes('英雄联盟 · 国服（6 个程序）'))
        Add-TestRequest $unlock ('Pact1-unlock|'+'fdc49319'.PadRight(56,'1')+'|'+$game+'|'+$encodedKey)
        Save-TestProfile
        Refresh-Inbox
        Assert-View ($count.Text -eq '2' -and $banner.Visibility -eq 'Visible' -and $window.FindName('RequestAction').Text -eq '申请解锁' -and $rows.Children[2].Tag -eq $unlock) 'active inbox updates without clicking a notification'
        Save-View 'request-inbox'
        $roles.SelectedIndex=0
        Invoke-InboxButton 'ViewRequest'
        Assert-View ($roles.SelectedIndex -eq 1 -and $banner.Visibility -eq 'Collapsed' -and $count.Text -eq '2' -and $appType.GetField('reviewTarget',$flags).GetValue($app) -eq $unlock) 'view opens the exact request without approving either item'
        Assert-View ($rows.Children[2].FindName('Disc').Background -eq $window.FindResource('Accent')) 'only the chosen row is highlighted'
        Save-View 'request-focus'
        $reject=$rows.Children[2].FindName('Do').Parent.Children[0]
        Assert-View ($reject.Content -eq '拒绝') 'separate explicit refusal remains available'
        $reject.RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
        Assert-View ($count.Text -eq '1' -and $rows.Children[0].Tag -eq $invite) 'refusing one request only removes its own badge count'
        $rows.Children[0].FindName('Do').RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.Button]::ClickEvent))
        Assert-View ($badge.Visibility -eq 'Collapsed' -and $banner.Visibility -eq 'Collapsed' -and !$count.Text) 'accepting the last invitation clears badge and banner'
        Refresh-Inbox
        Assert-View ($badge.Visibility -eq 'Collapsed') 'delivered decisions remain cleared on another sync'
        $roles.SelectedIndex=0
        $appType.GetMethod('OpenRequest',$flags).Invoke($app,@($unlock))
        Assert-View ($roles.SelectedIndex -eq 0) 'a stale tray target cannot open a different pending item'
    } finally {
        if (Test-Path -LiteralPath $devices) { Remove-Item -LiteralPath $devices -Recurse -Force }
    }
    $window.Close()
    . "$PSScriptRoot\Release.ps1"
} catch {
    Write-Host $_.Exception.ToString()
    throw
} finally {
    if ($testPreference -and (Test-Path -LiteralPath $testPreference)) { Remove-Item -LiteralPath $testPreference }
}
