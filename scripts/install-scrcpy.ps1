param(
    [string]$Version = '3.3.4'
)

$ErrorActionPreference = 'Stop'
$projectRoot = Split-Path -Parent $PSScriptRoot
$isStable = $Version -eq '3.3.4'
$toolsRoot = Join-Path $projectRoot $(if ($isStable) { 'tools\scrcpy-stable' } else { 'tools\scrcpy' })
$zipPath = Join-Path ([IO.Path]::GetTempPath()) ("scrcpy-" + [guid]::NewGuid() + ".zip")
$url = "https://github.com/Genymobile/scrcpy/releases/download/v$Version/scrcpy-win64-v$Version.zip"

New-Item -ItemType Directory -Force -Path $toolsRoot | Out-Null
try {
    Write-Host "Descargando scrcpy v$Version desde su publicación oficial..."
    Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $zipPath
    if ($isStable -and (Get-FileHash -LiteralPath $zipPath -Algorithm SHA256).Hash -ne
        'D8A155B7C180B7CA4CDADD40712B8750B63F3AAB48CB5B8A2A39AC2D0D4C5D38') {
        throw 'El SHA-256 de scrcpy 3.3.4 no coincide con el de la publicación oficial.'
    }
    Expand-Archive -LiteralPath $zipPath -DestinationPath $toolsRoot -Force
} finally {
    if (Test-Path -LiteralPath $zipPath -PathType Leaf) { Remove-Item -LiteralPath $zipPath -Force }
}

Write-Host "Motor instalado en $toolsRoot"
