# Create a temporary public HTTPS tunnel to the local dashboard only.
#   https://<random>.trycloudflare.com  ->  http://127.0.0.1:8090/
# RTSP (port 554) is NOT exposed: other machines watch the web dashboard,
# whose MJPEG endpoints pull the RTSP stream locally on this PC.
param(
    [string]$DashboardUrl = 'http://127.0.0.1:8090/'
)

. "$PSScriptRoot\_common.ps1"

Initialize-RunDirs

$uri = [Uri]$DashboardUrl
if (-not $uri.IsAbsoluteUri) { throw "Invalid DashboardUrl: $DashboardUrl" }
$port = if ($uri.Port -gt 0) { $uri.Port } else { 80 }
$localUrl = "http://127.0.0.1:$port"

if (-not (Test-IsYoloDashboard $localUrl)) {
    throw "Dashboard is not running at $localUrl. Start it first with: make up"
}

if (Stop-SavedProcess 'onl') {
    Write-Note 'Stopped previous tunnel'
    Start-Sleep -Milliseconds 300
}

& "$PSScriptRoot\get-cloudflared.ps1"
$exePath = Join-Path $Root 'tools\cloudflared\cloudflared.exe'

$stdoutLog = Join-Path $LogDir 'cloudflared.out.log'
$stderrLog = Join-Path $LogDir 'cloudflared.err.log'
Remove-Item $stdoutLog, $stderrLog -Force -ErrorAction SilentlyContinue

Write-Step "Opening public tunnel to $localUrl (RTSP stays private)"
$proc = Start-Process -FilePath $exePath -WindowStyle Hidden -PassThru `
    -ArgumentList @('tunnel', '--no-autoupdate', '--url', $localUrl) `
    -RedirectStandardOutput $stdoutLog -RedirectStandardError $stderrLog
Set-StateValue 'onlPid' $proc.Id

$publicUrl = $null
$deadline = (Get-Date).AddSeconds(40)
while ((Get-Date) -lt $deadline) {
    if ($proc.HasExited) { break }
    foreach ($log in @($stderrLog, $stdoutLog)) {
        if (-not (Test-Path $log)) { continue }
        $text = Get-Content $log -Raw -ErrorAction SilentlyContinue
        if ($text -match 'https://[a-z0-9-]+\.trycloudflare\.com') {
            $publicUrl = $Matches[0]
            break
        }
    }
    if ($publicUrl) { break }
    Start-Sleep -Milliseconds 400
}

if (-not $publicUrl) {
    $tail = ''
    if (Test-Path $stderrLog) {
        $tail = (Get-Content $stderrLog -Tail 15 -ErrorAction SilentlyContinue) -join "`n"
    }
    Stop-SavedProcess 'onl' | Out-Null
    throw "Could not get a public tunnel URL from cloudflared.`n$tail"
}

Set-StateValue 'onlUrl' $publicUrl

Write-Host ''
Write-Host '  ============================================================' -ForegroundColor DarkCyan
Write-Host '   Public dashboard tunnel is live' -ForegroundColor Cyan
Write-Host '  ============================================================' -ForegroundColor DarkCyan
Write-Host "   Public : $publicUrl" -ForegroundColor Green
Write-Host "   Local  : $localUrl (RTSP :554 is NOT exposed)" -ForegroundColor White
Write-Host '   Stop   : make down   (or Ctrl+C is not needed; tunnel runs in background)' -ForegroundColor DarkGray
Write-Host ''
Write-Warn 'Anyone with this URL can open the dashboard and call its APIs (change RTSP/config). Share it carefully.'
