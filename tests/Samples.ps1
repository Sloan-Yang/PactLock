# The caller provides a new temporary working directory.
$ErrorActionPreference = 'Stop'
if (Test-Path 'fixture-game') { throw 'Test directory is already occupied' }
$compiler = "$env:windir\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$programs = [ordered]@{
    'Game\League of Legends.exe'='League of Legends (TM) Client'
    'LeagueClient\LeagueClient.exe'='League of Legends'
    'LeagueClient\LeagueClientUx.exe'='League of Legends'
    'LeagueClient\LeagueClientUxRender.exe'='League of Legends'
    'Launcher\Client.exe'='英雄联盟登录程序'
    'TCLS\client.exe'='腾讯游戏统一登录系统'
}
foreach ($name in $programs.Keys) {
    $path = Join-Path 'fixture-game' $name
    New-Item -Type Directory -Path (Split-Path $path) -Force | Out-Null
    ('[assembly:System.Reflection.AssemblyProduct("' + $programs[$name] + '")]class Demo {static int Main(){System.IO.File.WriteAllText(typeof(Demo).Assembly.Location+".ran","test");return 72;}}') | Set-Content Sample.cs -Encoding UTF8
    & $compiler /nologo /target:winexe "/out:$path" Sample.cs
    if ($LASTEXITCODE) { throw "Test fixture failed" }
}
