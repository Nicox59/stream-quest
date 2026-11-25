#Requires -Version 7.0
param(
    [Parameter(Mandatory)] [string]$Wix,
    [Parameter(Mandatory)] [string]$WorkDirectory,
    [Parameter(Mandatory)] [string]$OutputDirectory,
    [string]$Version = '1.0.5'
)

$ErrorActionPreference = 'Stop'
$project = Split-Path -Parent $PSScriptRoot
$wixCommand = (Get-Command $Wix -CommandType Application).Source
$build = Join-Path (New-Item -ItemType Directory -Force $WorkDirectory).FullName ([guid]::NewGuid())
$payload = Join-Path $build 'payload'
$output = (New-Item -ItemType Directory -Force $OutputDirectory).FullName
$apk = Join-Path $project 'quest-web-cast\app\build\outputs\apk\debug\app-debug.apk'
if (-not (Test-Path -LiteralPath $apk -PathType Leaf)) {
    throw 'Compila quest-web-cast con :app:assembleDebug antes de empaquetar.'
}

$scrcpyRoot = Join-Path $project 'tools\scrcpy-stable\scrcpy-win64-v3.3.4'
$requiredScrcpyFiles = 'adb.exe', 'scrcpy.exe', 'scrcpy-server', 'AdbWinApi.dll', 'AdbWinUsbApi.dll',
    'avcodec-61.dll', 'avformat-61.dll', 'avutil-59.dll', 'libusb-1.0.dll', 'SDL2.dll', 'swresample-5.dll'
$missingScrcpyFiles = $requiredScrcpyFiles | Where-Object {
    -not (Test-Path -LiteralPath (Join-Path $scrcpyRoot $_) -PathType Leaf)
}
if ($missingScrcpyFiles) { & (Join-Path $project 'scripts\install-scrcpy.ps1') }

dotnet publish (Join-Path $project 'StreamQuest.csproj') -c Release -r win-x64 --self-contained true -o $payload
if ($LASTEXITCODE -ne 0) { throw 'No se pudo publicar StreamQuest para Windows x64.' }

# Copy only the pinned scrcpy version used by both launchers.
$unusedScrcpy = Join-Path $payload 'tools\scrcpy'
if (Test-Path -LiteralPath $unusedScrcpy) {
    Get-ChildItem -LiteralPath $unusedScrcpy -Recurse -File | Remove-Item -Force
}
Get-ChildItem -LiteralPath $payload -Filter '*.pdb' -File | Remove-Item -Force
Remove-Item -LiteralPath (Join-Path $payload 'scripts\install-scrcpy.ps1')
Copy-Item -LiteralPath (Join-Path $project 'Iniciar Quest Web Cast.cmd'),
    (Join-Path $project 'Actualizar Quest Web Cast.cmd'),
    (Join-Path $project 'Activar inicio automatico Quest Web Cast.cmd'),
    (Join-Path $PSScriptRoot 'Como conectar el Quest.txt') -Destination $payload

$apkDirectory = (New-Item -ItemType Directory -Path (Join-Path $payload 'apk')).FullName
$apkMetadata = Get-Content -LiteralPath (Join-Path (Split-Path -Parent $apk) 'output-metadata.json') -Raw |
    ConvertFrom-Json
$apkBuild = @($apkMetadata.elements | Where-Object { $_.outputFile -eq (Split-Path -Leaf $apk) })
if ($apkMetadata.applicationId -ne 'com.labi.questwebcast' -or $apkBuild.Count -ne 1 -or $apkBuild[0].versionCode -lt 1) {
    throw 'Los metadatos de compilación del APK no corresponden a Quest Web Cast.'
}
Copy-Item -LiteralPath $apk -Destination (Join-Path $apkDirectory 'QuestWebCast.apk')
Set-Content -LiteralPath (Join-Path $apkDirectory 'version-code.txt') -Value $apkBuild[0].versionCode -Encoding ascii
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'notices') -Destination $payload -Recurse

function Add-WixElement($parent, [string]$name, [hashtable]$attributes) {
    $element = $parent.OwnerDocument.CreateElement($name, $parent.NamespaceURI)
    foreach ($key in $attributes.Keys) { $element.SetAttribute($key, $attributes[$key]) }
    [void]$parent.AppendChild($element)
    return $element
}

[xml]$manifest = '<Wix xmlns="http://wixtoolset.org/schemas/v4/wxs"><Fragment /></Wix>'
$fragment = $manifest.DocumentElement.FirstChild
$group = Add-WixElement $fragment 'ComponentGroup' @{ Id = 'StreamQuestPayload' }
$directories = @{
    $payload = (Add-WixElement $fragment 'DirectoryRef' @{ Id = 'INSTALLFOLDER' })
}
$hasRemoval = [Collections.Generic.HashSet[string]]::new()
$shortcutFiles = @{
    'StreamQuest.exe' = 'StreamQuestExe'
    'Iniciar Quest Web Cast.cmd' = 'StartWebCast'
    'Actualizar Quest Web Cast.cmd' = 'UpdateWebCast'
    'Activar inicio automatico Quest Web Cast.cmd' = 'EnableAutostart'
    'Como conectar el Quest.txt' = 'ConnectGuide'
}

foreach ($folder in Get-ChildItem -LiteralPath $payload -Directory -Recurse | Sort-Object FullName) {
    if ($folder.FullName -eq $unusedScrcpy -or $folder.FullName.StartsWith("$unusedScrcpy\")) { continue }
    $relative = [IO.Path]::GetRelativePath($payload, $folder.FullName)
    $hash = [Security.Cryptography.SHA256]::HashData([Text.Encoding]::UTF8.GetBytes($relative.ToUpperInvariant()))
    $id = 'Dir_' + [Convert]::ToHexString($hash[0..15])
    $directories[$folder.FullName] = Add-WixElement $directories[$folder.Parent.FullName] 'Directory' @{
        Id = $id
        Name = $folder.Name
    }
}

# Per-user MSI components use HKCU key paths. Keep IDs stable across builds.
foreach ($file in Get-ChildItem -LiteralPath $payload -File -Recurse | Sort-Object FullName) {
    $relative = [IO.Path]::GetRelativePath($payload, $file.FullName)
    $hash = [Security.Cryptography.SHA256]::HashData(
        [Text.Encoding]::UTF8.GetBytes("StreamQuest MSI/$($relative.ToUpperInvariant())")
    )
    $suffix = [Convert]::ToHexString($hash[0..15])
    $id = "Cmp_$suffix"
    $fileId = $shortcutFiles[$relative] ?? "File_$suffix"
    $component = Add-WixElement $directories[$file.DirectoryName] 'Component' @{
        Id = $id
        Guid = ([guid]::new([byte[]]$hash[0..15])).ToString('B')
    }
    [void](Add-WixElement $component 'File' @{ Id = $fileId; Source = $relative })
    [void](Add-WixElement $component 'RegistryValue' @{
        Root = 'HKCU'
        Key = 'Software\Stream Quest\Installer\Files'
        Name = $id
        Type = 'integer'
        Value = '1'
        KeyPath = 'yes'
    })
    if ($hasRemoval.Add($file.DirectoryName)) {
        [void](Add-WixElement $component 'RemoveFolder' @{ Id = "Rm_$suffix"; On = 'uninstall' })
    }
    [void](Add-WixElement $group 'ComponentRef' @{ Id = $id })
}

$fileManifest = Join-Path $build 'Payload.wxs'
$manifest.Save($fileManifest)
$msi = Join-Path $output "Stream-Quest-Setup-$Version-x64.msi"
& $wixCommand build (Join-Path $PSScriptRoot 'StreamQuest.wxs') $fileManifest -arch x64 `
    -d "Version=$Version" -b $payload -intermediateFolder $build -pdb (Join-Path $build 'StreamQuest.wixpdb') -o $msi
if ($LASTEXITCODE -ne 0) { throw 'No se pudo compilar el instalador MSI.' }
Get-Item -LiteralPath $msi
