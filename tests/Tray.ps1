# Run the packaged window against an empty store. No inbox, games or sign-in.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Xaml, System.Windows.Forms
Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
public static class TrayCheck {
    [StructLayout(LayoutKind.Sequential)]
    struct Identifier {
        public int size;
        public IntPtr window;
        public int id;
        public Guid guid;
    }
    [DllImport("shell32.dll")]
    static extern int Shell_NotifyIconGetRect(ref Identifier identifier, [Out] int[] rect);
    [DllImport("user32.dll", CharSet=CharSet.Unicode)]
    public static extern IntPtr FindWindow(string name,string title);
    public static void HoldForWrite(string file) {
        var handle = new System.IO.FileStream(file,System.IO.FileMode.OpenOrCreate,System.IO.FileAccess.ReadWrite,System.IO.FileShare.None);
        new System.Threading.Thread(() => { System.Threading.Thread.Sleep(650); handle.Dispose(); }).Start();
    }
    public static bool Registered(IntPtr window,int id) {
        Identifier item = new Identifier { size=Marshal.SizeOf(typeof(Identifier)), window=window, id=id };
        return Shell_NotifyIconGetRect(ref item,new int[4]) >= 0;
    }
}
'@
$assembly = [Reflection.Assembly]::LoadFrom((Resolve-Path "$PSScriptRoot\..\dist\PactLock.exe").Path)
$flags = [Reflection.BindingFlags]'Instance,NonPublic,Public'
$store = Join-Path ([IO.Path]::GetTempPath()) ('PactTray-' + [guid]::NewGuid().ToString('N'))
$assembly.GetType('Pact').GetField('Store').SetValue($null,$store)
$appType = $assembly.GetType('App')
$app = $appType.GetConstructor($flags,$null,@([bool]),$null).Invoke(@($false))
$window = $appType.GetField('window',$flags).GetValue($app)
$field = $appType.GetField('tray',$flags)
function Assert-Tray($condition, $description) {
    if (!$condition) { throw "Tray assertion failed: $description" }
    Write-Output "PASS $description"
}
try {
    Assert-Tray ($null -eq $field.GetValue($app)) 'no tray in noninteractive helper mode'
    $window.ShowInTaskbar = $false
    $window.Opacity = 0
    $appType.GetField('hinted',$flags).SetValue($app,$true)
    $window.Show()
    $window.Dispatcher.Invoke([action]{},[Windows.Threading.DispatcherPriority]::ApplicationIdle)
    $tray = $field.GetValue($app)
    Assert-Tray ($tray.Visible -and $tray.Icon -and $tray.Text -ceq 'PactLock') 'window load creates the branded icon before the first message'
    $appType.GetMethod('StartTray',$flags).Invoke($app,$null)
    Assert-Tray ($tray -eq $field.GetValue($app)) 'repeated initialization keeps a single tray icon'
    $canNotify=$appType.GetMethod('CanNotify',$flags)
    if ($window.IsActive) {
        Assert-Tray (!$canNotify.Invoke($app,$null)) 'active window does not duplicate request banners in the Windows notification area'
    }
    $items = $tray.ContextMenu.MenuItems
    $quit = $items[$items.Count - 1]
    Assert-Tray ($items[1].Text -eq '分享使用统计') 'opt-in reporting is accessible in the tray'
    $choice = $assembly.GetType('DeviceInbox').GetField('MetricsChoice',[Reflection.BindingFlags]'Static,NonPublic').GetValue($null)
    Assert-Tray ($items[1].Checked -eq [IO.File]::Exists($choice)) 'reporting requires an explicit saved preference'
    Assert-Tray ($items[0].Text -eq '显示主窗口' -and $quit.Text -eq '退出 PactLock') 'tray provides show and quit actions'
    $shell = [TrayCheck]::FindWindow('Shell_TrayWnd',$null) -ne [IntPtr]::Zero
    if ($shell) {
        $id = $tray.GetType().GetField('id',$flags).GetValue($tray)
        $handle = $tray.GetType().GetField('window',$flags).GetValue($tray).Handle
        Assert-Tray ([TrayCheck]::Registered($handle,$id)) 'Explorer registered the icon, including in the overflow area'
        $window.WindowState = 'Minimized'
        Assert-Tray (!$window.IsVisible -and $tray.Visible) 'minimize keeps the tray icon'
        Assert-Tray ($canNotify.Invoke($app,$null)) 'system notifications remain available when the app is hidden'
        $click = $tray.GetType().GetMethod('OnMouseClick',$flags)
        $click.Invoke($tray,@([Windows.Forms.MouseEventArgs]::new('Left',1,0,0,0)))
        Assert-Tray ($window.IsVisible -and $window.WindowState -eq 'Normal') 'left click restores the window'
        $window.Close()
        Assert-Tray (!$window.IsVisible -and [TrayCheck]::Registered($handle,$id)) 'closing the window leaves the same tray icon'
        $items[0].PerformClick()
        Assert-Tray ($window.IsVisible) 'show action restores the hidden window'
        $window.WindowState = 'Maximized'
        $window.WindowState = 'Minimized'
        $items[0].PerformClick()
        Assert-Tray ($window.IsVisible -and $window.WindowState -eq 'Maximized') 'restoring retains maximized placement'
    } else {
        Write-Output 'No Explorer session on this runner. Testing quit and cleanup without a shell.'
    }
    $busy = $appType.GetField('busy',$flags)
    $busy.SetValue($app,$true)
    $quit.PerformClick()
    Assert-Tray ($window.IsVisible -and $tray.Visible) 'busy guard still blocks quit'
    $busy.SetValue($app,$false)
    if ($shell) { $window.Close() }
    $quit.PerformClick()
    Assert-Tray (!$window.IsVisible -and $null -eq $field.GetValue($app)) 'explicit quit disposes the tray'
    if ($shell) { Assert-Tray (![TrayCheck]::Registered($handle,$id)) 'Explorer removed the icon on quit' }
    Assert-Tray (!(Test-Path -LiteralPath $store)) 'tray operations did not create records'
    $vault = $assembly.GetType('DeviceVault')
    $load = $vault.GetMethod('Load',[Reflection.BindingFlags]'Static,NonPublic')
    $folder = $store + '.devices'
    New-Item -ItemType Directory -Path $folder | Out-Null
    try {
        [TrayCheck]::HoldForWrite((Join-Path $folder 'access.lock'))
        $state = [Text.Encoding]::UTF8.GetString($load.Invoke($null,$null))
        Assert-Tray ($state -eq 'null') 'short concurrent vault writes do not abort a read or alter custody'
    } finally {
        Remove-Item -LiteralPath $folder -Force -Recurse
    }
} finally {
    $appType.GetMethod('StopTray',$flags).Invoke($app,$null)
    $appType.GetField('busy',$flags).SetValue($app,$false)
    if ($window.IsLoaded) { $window.Close() }
}
