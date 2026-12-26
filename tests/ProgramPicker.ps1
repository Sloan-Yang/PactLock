# Loaded by Desktop.ps1. Only use temporary copies, never user programs.
if ((Split-Path $store -Leaf) -notmatch '^PactUI-[a-f0-9]{32}$' -or
    [IO.Path]::GetFullPath((Split-Path $store -Parent)) -ne [IO.Path]::GetTempPath().TrimEnd('\') -or
    (Test-Path -LiteralPath $store) -or (Test-Path -LiteralPath "$store.devices") -or
    (Test-Path -LiteralPath "$store.changes")) { throw 'Expected unused UI store' }
function Select-TestProgram($path) {
    if ($null -ne $path) { $path=[string]$path }
    $appType.GetMethod('SelectProgram',$flags).Invoke($app,(,$path))
    $appType.GetMethod('Render',$flags).Invoke($app,$null)
}
function Invoke-TestRefresh {
    $window.FindName('More').ContextMenu.Items[0].RaiseEvent([Windows.RoutedEventArgs]::new([Windows.Controls.MenuItem]::ClickEvent))
}
$null=New-Item -Type Directory -Path $store
try {
    $sample=Join-Path $store 'FocusDemo.exe'
    [IO.File]::Copy($assembly.Location,$sample)
    Select-TestProgram $sample
    Assert-View ($window.FindName('Subject').Text -eq 'FocusDemo.exe' -and $window.FindName('Context').Text -eq $sample -and
        $history.Items.Count -eq 0 -and !(Test-Path "$store\*.pact") -and !(Test-Path "$store.devices")) 'selection only previews the EXE and creates no lock, device or invitation'
    $pactClass=$assembly.GetType('Pact')
    foreach ($n in 1,2,3) {
        $record=$pactClass.GetMethod('Draft',[Reflection.BindingFlags]'Static,NonPublic').Invoke($null,@(('0'*23+[string]$n),'Example.exe','D:\Apps\Example.exe',[string]$store))
        $null=$pactClass.GetMethod('CreateKeeperKey',$flags).Invoke($record,$null)
        $pactClass.GetMethod('SaveRecord',$flags).Invoke($record,@($record.file))
        [IO.File]::WriteAllText($record.file+'.done','test')
    }
    Invoke-TestRefresh
    Assert-View ($history.Items.Count -eq 3 -and $history.SelectedIndex -eq -1 -and $window.FindName('HistoryPrompt').Visibility -eq 'Visible' -and
        $window.FindName('Context').Text -eq $sample) 'refresh preserves the selected new EXE even with other records'
    foreach ($entry in $history.Items) {
        Assert-View ($entry.GetType() -eq $pactClass) 'history contains only existing delegations'
    }
    $history.SelectedIndex=1
    $chosen=$history.SelectedItem.id
    Select-TestProgram $null
    Invoke-TestRefresh
    Assert-View ($history.SelectedItem.id -eq $chosen -and $window.FindName('Subject').Text -eq 'Example.exe' -and
        !$appType.GetField('programPath',$flags).GetValue($app)) 'switching, cancelling the picker and refreshing keep the exact prior delegation'
    Assert-RefreshOnly 'unlocked EXE'
    Save-View 'program-history'
    Save-View 'program-history-compact' 664 546
    $tabsEnd=$programs.TranslatePoint([Windows.Point]::new($programs.ActualWidth,0),$window.Content).X
    $left=$history.TranslatePoint([Windows.Point]::new(0,0),$window.Content).X
    $right=$pickProgram.TranslatePoint([Windows.Point]::new(0,0),$window.Content).X
    Assert-View ($pickProgram.ActualWidth -ge 120 -and $history.ActualWidth -ge 158 -and $left -gt $tabsEnd -and
        $right -gt ($left+$history.ActualWidth) -and ($right+$pickProgram.ActualWidth) -le 664) 'tabs, history and new-program action fit compact width'
    $refused=$false
    try { Select-TestProgram $assembly.Location } catch { $refused=$true }
    Assert-View ($refused -and $history.SelectedItem.id -eq $chosen) 'a rejected file cannot replace the active selection'
    Select-TestProgram $sample
    Select-TestProgram $null
    Assert-View ($history.SelectedIndex -eq -1 -and $window.FindName('Context').Text -eq $sample -and
        @(Get-ChildItem "$store\*.pact").Count -eq 3) 'the picker switches away from history and cancelling preserves the preview'
    $window.FindName('Context').Text='D:\Apps\FocusDemo.exe'
    Save-View 'new-program'
    $history.SelectedIndex=0
    Assert-View ($history.SelectedItem.id -ne $chosen -and $window.FindName('State').Text -eq '已解锁') 'first history item is a normal record'
    $history.SelectedItem.label='ExamplePlayerWithAVeryLongFileName64.exe'
    $history.SelectedIndex=1
    $history.SelectedIndex=0
    Save-View 'program-long-name' 664 546
    Select-TestProgram $sample
    [IO.File]::Move($sample,$sample+'.old')
    [IO.File]::Copy($assembly.Location,$sample)
    $makeDraft=$appType.GetMethod('NewLock',$flags)
    $changed=$false
    try { $makeDraft.Invoke($app,@($true)) } catch { $changed=$_.Exception.GetBaseException().Message.Contains('已更换') }
    Assert-View ($changed -and !(Test-Path "$store.devices")) 'a replaced executable needs a fresh selection before invitation'
    Select-TestProgram $sample
    $makeDraft.Invoke($app,@($true))
    $appType.GetMethod('Render',$flags).Invoke($app,$null)
    $draft=$appType.GetField('pairing',$flags).GetValue($app)
    Assert-View ($draft.path -eq $sample -and !$pickProgram.IsEnabled -and !$history.IsEnabled -and
        $window.FindName('CancelLock').Visibility -eq 'Visible') 'the invitation reuses the selection and prevents switching mid-pairing'
    Assert-RefreshOnly 'pending invitation'
    $appType.GetMethod('CancelDraft',$flags).Invoke($app,@($draft,$false))
    $appType.GetMethod('Render',$flags).Invoke($app,$null)
    Assert-View ($history.SelectedIndex -eq -1 -and $pickProgram.IsEnabled -and $history.Items.Count -eq 3 -and
        $window.FindName('State').Text -eq '尚未锁定') 'cancelling a draft never switches to an unrelated history entry'
} finally {
    foreach ($path in @($store,"$store.devices","$store.changes")) {
        if (Test-Path -LiteralPath $path) { Remove-Item -Recurse -Force -LiteralPath $path }
    }
    Invoke-TestRefresh
}
