$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$watcher = Join-Path $PSScriptRoot 'watch-quest-web-cast.ps1'
$shortcutName = 'Quest Web Cast - Conector PC.lnk'
if (Test-Path -LiteralPath (Join-Path $projectRoot 'apk\QuestWebCast.apk') -PathType Leaf) {
    $shortcutName = 'Stream Quest - Conector PC.lnk'
}
$shortcut = Join-Path ([Environment]::GetFolderPath('Startup')) $shortcutName

$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($shortcut)
$link.TargetPath = (Get-Command powershell.exe).Source
$link.Arguments = "-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File `"$watcher`""
$link.WorkingDirectory = $projectRoot
$link.Description = 'Abre Quest Web Cast en el PC cuando el Quest se conecte por USB.'
$link.Save()

Write-Host 'Inicio automatico activado para Quest Web Cast.'
