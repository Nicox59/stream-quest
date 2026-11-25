$questWebCastRoot = Split-Path -Parent $PSScriptRoot
$questWebCastTools = Join-Path $questWebCastRoot 'tools\scrcpy-stable\scrcpy-win64-v3.3.4'

function Get-QuestWebCastAdb {
    foreach ($candidate in @(
        (Join-Path $questWebCastTools 'adb.exe'),
        (Join-Path $env:LOCALAPPDATA 'Android\Sdk\platform-tools\adb.exe')
    )) {
        if (Test-Path -LiteralPath $candidate -PathType Leaf) {
            return $candidate
        }
    }

    throw 'No se encontro ADB para Quest Web Cast.'
}

function Invoke-QuestAdb {
    param(
        [Parameter(Mandatory)] [string[]]$Arguments,
        [int]$TimeoutMs = 4000
    )

    $start = [Diagnostics.ProcessStartInfo]::new()
    $start.FileName = $adb
    # These arguments are ADB commands, device IDs, and Windows paths to files.
    $start.Arguments = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    try {
        $watch = [Diagnostics.Stopwatch]::StartNew()
        $output = $process.StandardOutput.ReadToEndAsync()
        $errorOutput = $process.StandardError.ReadToEndAsync()
        if (-not $process.WaitForExit($TimeoutMs)) {
            try { if (-not $process.HasExited) { $process.Kill() } }
            catch [InvalidOperationException] { }
            throw [TimeoutException]::new('El Quest dejó de responder al comando ADB por USB.')
        }
        $remaining = [Math]::Max(0, $TimeoutMs - [int]$watch.ElapsedMilliseconds)
        if (-not [Threading.Tasks.Task]::WaitAll([Threading.Tasks.Task[]]@($output, $errorOutput), $remaining)) {
            throw [TimeoutException]::new('La respuesta del puente ADB se interrumpió.')
        }
        [pscustomobject]@{
            ExitCode = $process.ExitCode
            Output = $output.Result.Trim()
            ErrorOutput = $errorOutput.Result.Trim()
        }
    } finally {
        $process.Dispose()
    }
}

function Get-QuestAdbSerials {
    $result = Invoke-QuestAdb -Arguments @('devices') -TimeoutMs 6000
    if ($result.ExitCode -ne 0) { throw 'ADB no pudo enumerar los dispositivos USB.' }
    $result.Output -split '\r?\n' | ForEach-Object {
        if ($_ -match '^(?<serial>(?!emulator-)[A-Za-z0-9_-]+)\tdevice\s*$') { $Matches.serial }
    }
}

function Test-QuestWebPanel {
    param([int]$Port)
    try {
        $request = [System.Net.WebRequest]::Create("http://127.0.0.1:$Port/")
        $request.Proxy = $null
        $request.Timeout = 700
        $request.ReadWriteTimeout = 700
        $response = $request.GetResponse()
        try {
            $reader = [IO.StreamReader]::new($response.GetResponseStream())
            try { return $reader.ReadToEnd().Contains('<title>Quest Web Cast</title>') }
            finally { $reader.Dispose() }
        } finally { $response.Dispose() }
    } catch { return $false }
}
