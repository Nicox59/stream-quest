param(
    [string]$Serial
)

. (Join-Path $PSScriptRoot 'quest-web-cast-tools.ps1')
$adb = Get-QuestWebCastAdb
$port = 27184
$player = Join-Path $questWebCastRoot 'StreamQuest.exe'
if (-not (Test-Path -LiteralPath $player -PathType Leaf)) {
    $localBuild = Join-Path $questWebCastRoot 'bin\Release\net10.0-windows\win-x64\StreamQuest.exe'
    $player = $localBuild
}
$created = $false
$mutex = [Threading.Mutex]::new($true, 'Local\QuestWebCastBridge', [ref]$created)
if (-not $created) { exit 0 }

try {
    $openedForCapture = $false
    $sawCapture = $false
    $missedPanels = 0
    $nextForwardCheck = [datetime]::MinValue
    $nextRecovery = [datetime]::MinValue
    $retryAudioAt = [datetime]::MinValue
    $audioProcess = $null
    while (Test-Path -LiteralPath $adb -PathType Leaf) {
        if (Test-QuestWebPanel -Port $port) {
            $sawCapture = $true
            $missedPanels = 0
            if (-not $openedForCapture) {
                try {
                    Start-Process "http://127.0.0.1:$port/" -ErrorAction Stop
                    $openedForCapture = $true
                }
                catch { }
            }
            if ([datetime]::UtcNow -ge $retryAudioAt -and (-not $audioProcess -or $audioProcess.HasExited) -and
                (Test-Path -LiteralPath $player -PathType Leaf)) {
                $retryAudioAt = [datetime]::UtcNow.AddSeconds(10)
                $audioProcess = Start-Process -FilePath $player -WindowStyle Hidden -PassThru -ArgumentList '--play-quest-audio'
            }
        } else {
            $missedPanels++
            if ($missedPanels -ge 3) { $openedForCapture = $false }
            if ($sawCapture -and $Serial -and $missedPanels -ge 3 -and
                [datetime]::UtcNow -ge $nextRecovery) {
                $nextRecovery = [datetime]::UtcNow.AddSeconds(45)
                $usbResponds = $false
                try {
                    $probe = Invoke-QuestAdb -Arguments @('-s', $Serial, 'shell', 'echo', 'STREAMQUEST_USB_OK') -TimeoutMs 2500
                    $usbResponds = $probe.ExitCode -eq 0 -and $probe.Output -eq 'STREAMQUEST_USB_OK'
                } catch { }
                if (-not $usbResponds) {
                    try {
                        $list = Invoke-QuestAdb -Arguments @('devices')
                        $attached = @($list.Output -split '\r?\n' | Where-Object { $_ -match '\t\S+' })
                        if ($attached.Count -eq 1 -and $attached[0].StartsWith("$Serial`t")) {
                            $null = Invoke-QuestAdb -Arguments @('reconnect') -TimeoutMs 2500
                        }
                    } catch { }
                }
            }
            if ([datetime]::UtcNow -ge $nextForwardCheck) {
                $nextForwardCheck = [datetime]::UtcNow.AddSeconds(6)
                try {
                    $serials = @(Get-QuestAdbSerials)
                    if (-not $Serial) { $Serial = $serials | Select-Object -First 1 }
                    if ($Serial -and $serials -contains $Serial) {
                        $null = Invoke-QuestAdb -Arguments @('-s', $Serial, 'forward', "tcp:$port", "tcp:$port")
                    }
                } catch { }
            }
        }

        Start-Sleep -Seconds 2
    }
} finally {
    $mutex.ReleaseMutex()
    $mutex.Dispose()
}
