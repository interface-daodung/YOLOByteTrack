# Download cloudflared (Windows amd64) into tools/cloudflared if missing.
param(
    [switch]$Force
)

. "$PSScriptRoot\_common.ps1"

$targetDir = Join-Path $Root 'tools\cloudflared'
$exePath = Join-Path $targetDir 'cloudflared.exe'

if ((Test-Path $exePath) -and -not $Force) {
    Write-Note "cloudflared already present: $exePath"
    return
}
if ($Force -and (Test-Path $exePath)) {
    Remove-Item $exePath -Force -ErrorAction SilentlyContinue
}

if (-not (Test-Path $targetDir)) { New-Item -ItemType Directory -Force -Path $targetDir | Out-Null }

$url = 'https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe'
Write-Step 'Downloading cloudflared'
Invoke-WebRequest -Uri $url -OutFile $exePath -UseBasicParsing

Write-Step "cloudflared ready: $exePath"
