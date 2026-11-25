param(
    [string]$Serial,
    [switch]$Reinstall,
    [switch]$Gui
)

$ErrorActionPreference = 'Stop'
if ($Gui) { [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false) }
. (Join-Path $PSScriptRoot 'quest-web-cast-tools.ps1')
$adb = Get-QuestWebCastAdb
$apk = Join-Path $questWebCastRoot 'apk\QuestWebCast.apk'
if (-not (Test-Path -LiteralPath $apk -PathType Leaf)) {
    $apk = Join-Path $questWebCastRoot 'quest-web-cast\app\build\outputs\apk\debug\app-debug.apk'
}
$package = 'com.labi.questwebcast'
$port = 27184
$watcher = Join-Path $PSScriptRoot 'watch-quest-web-cast.ps1'

$devices = @(Get-QuestAdbSerials)
if (-not $Serial) { $Serial = $devices | Select-Object -First 1 }
if (-not $Serial -or $devices -notcontains $Serial) {
    throw 'El Quest seleccionado no está conectado o autorizado. Revisa el cable y acepta la depuración USB en los lentes.'
}

$probe = Invoke-QuestAdb -Arguments @('-s', $Serial, 'shell', 'echo', 'STREAMQUEST_USB_OK')
if ($probe.ExitCode -ne 0 -or $probe.Output -ne 'STREAMQUEST_USB_OK') {
    throw 'Windows detectó el Quest, pero el visor no respondió al comando USB. Desconecta y vuelve a conectar el cable con el visor activo.'
}
Write-Host 'Conexión USB verificada sin usar la red del PC.'
$packagePath = Invoke-QuestAdb -Arguments @('-s', $Serial, 'shell', 'pm', 'path', $package)
$installed = $packagePath.Output -match '(?m)^package:'
$needsUpdate = $false
$versionFile = Join-Path $questWebCastRoot 'apk\version-code.txt'
if ($installed -and -not $Reinstall -and (Test-Path -LiteralPath $versionFile -PathType Leaf)) {
    $bundledVersion = [int](Get-Content -LiteralPath $versionFile -Raw)
    $info = Invoke-QuestAdb -Arguments @('-s', $Serial, 'shell', 'dumpsys', 'package', $package)
    if ($info.ExitCode -ne 0 -or $info.Output -notmatch '(?m)^\s*versionCode=(\d+)\b') {
        throw 'No se pudo comprobar la versión de Quest Web Cast instalada en el visor.'
    }
    $needsUpdate = [int]$Matches[1] -lt $bundledVersion
}
if ($Reinstall -or -not $installed -or $needsUpdate) {
    if (-not (Test-Path -LiteralPath $apk)) {
        throw 'No se encontró el APK. Compila quest-web-cast antes de instalarlo.'
    }
    Write-Host 'Instalando Quest Web Cast en el Quest...'
    $install = Invoke-QuestAdb -Arguments @('-s', $Serial, 'install', '-r', $apk) -TimeoutMs 18000
    if ($install.ExitCode -ne 0) { throw "No se pudo instalar Quest Web Cast. $($install.ErrorOutput)" }
} else {
    Write-Host 'Quest Web Cast ya está instalado: no se reinstalará.'
}

$forward = Invoke-QuestAdb -Arguments @('-s', $Serial, 'forward', "tcp:$port", "tcp:$port")
if ($forward.ExitCode -ne 0) { throw "No se pudo preparar el puente USB. $($forward.ErrorOutput)" }

$activity = Invoke-QuestAdb -Arguments @('-s', $Serial, 'shell', 'am', 'start', '-n', "$package/.MainActivity")
if ($activity.ExitCode -ne 0 -or $activity.Output -match '(?m)^Error') {
    throw "No se pudo abrir Quest Web Cast en los lentes. $($activity.ErrorOutput) $($activity.Output)"
}

# Replace this installation's earlier bridge, including a bridge stalled in ADB.
$watcherArgument = '-File\s+"?' + [regex]::Escape($watcher) + '"?(?:\s|$)'
Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe'" | Where-Object {
    $_.CommandLine -match $watcherArgument
} | ForEach-Object { Stop-Process -Id $_.ProcessId -ErrorAction SilentlyContinue }

Start-Process -FilePath 'powershell.exe' -WindowStyle Hidden -ArgumentList @(
    '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$watcher`"", '-Serial', $Serial
)
Write-Host 'El conector del PC quedó activo. Pulsa "Iniciar vista web por USB" en los lentes; el panel se abrirá solo.'
