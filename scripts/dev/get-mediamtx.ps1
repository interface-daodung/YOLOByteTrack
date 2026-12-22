# Download the MediaMTX RTSP server (Windows amd64) into tools/mediamtx if missing.
param(
    [switch]$Force
)

. "$PSScriptRoot\_common.ps1"

$targetDir = Join-Path $Root 'tools\mediamtx'
$exePath = Join-Path $targetDir 'mediamtx.exe'

if ((Test-Path $exePath) -and -not $Force) {
    Write-Note "MediaMTX already present: $exePath"
    return
}
if ($Force -and (Test-Path $exePath)) {
    Remove-Item $exePath -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path $targetDir)) { New-Item -ItemType Directory -Force -Path $targetDir | Out-Null }

$version = 'v1.22.1'
try {
    $release = Invoke-RestMethod -Uri 'https://api.github.com/repos/bluenviron/mediamtx/releases/latest' `
        -Headers @{ 'User-Agent' = 'yolobytetrack-dev' } -TimeoutSec 30
    if ($release.tag_name) { $version = $release.tag_name }
} catch {
    Write-Warn "GitHub API unavailable, using pinned version $version"
}

$cleanVersion = $version.TrimStart('v')
$zipName = "mediamtx_${version}_windows_amd64.zip"
$url = "https://github.com/bluenviron/mediamtx/releases/download/$version/$zipName"
$zipPath = Join-Path $env:TEMP $zipName
$extractDir = Join-Path $env:TEMP ("mediamtx_" + [guid]::NewGuid().ToString('N'))

Write-Step "Downloading MediaMTX $version"
Invoke-WebRequest -Uri $url -OutFile $zipPath -UseBasicParsing
Expand-Archive -Path $zipPath -DestinationPath $extractDir -Force

Copy-Item (Join-Path $extractDir 'mediamtx.exe') $exePath -Force
Copy-Item (Join-Path $extractDir 'LICENSE') (Join-Path $targetDir 'LICENSE') -Force

if (-not (Test-Path (Join-Path $targetDir 'mediamtx.yml'))) {
    Copy-Item (Join-Path $extractDir 'mediamtx.yml') (Join-Path $targetDir 'mediamtx.yml') -Force
}

Remove-Item $zipPath -Force -ErrorAction SilentlyContinue
Remove-Item $extractDir -Recurse -Force -ErrorAction SilentlyContinue

Write-Step "MediaMTX ready: $exePath"
