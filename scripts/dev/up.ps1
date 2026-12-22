# Start everything: fake RTSP camera + counting app + web dashboard, then open the browser.
param(
    [switch]$NoBuild,
    [string]$DashboardUrl = 'http://127.0.0.1:8090/',
    [switch]$NoBrowser
)

. "$PSScriptRoot\_common.ps1"
Initialize-RunDirs

& "$PSScriptRoot\start-stream.ps1"
& "$PSScriptRoot\start-serve.ps1" -NoBuild:$NoBuild -DashboardUrl $DashboardUrl

$openUrl = Get-StateValue 'dashboardUrl'
$public = Get-StateValue 'publicRtspUrl'
$actual = Get-StateValue 'rtspUrl'

Write-Host ''
Write-Host '  ============================================================' -ForegroundColor DarkCyan
Write-Host '   YOLOByteTrack - conveyor counting demo is running' -ForegroundColor Cyan
Write-Host '  ============================================================' -ForegroundColor DarkCyan
Write-Host "   Dashboard : $openUrl" -ForegroundColor White
Write-Host "   Camera    : $public" -ForegroundColor White
if ($actual -and $actual -ne $public) {
    Write-Host "   (app uses: $actual because the camera IP alias is not active)" -ForegroundColor Yellow
}
Write-Host "   Stop      : make down" -ForegroundColor DarkGray
Write-Host ''

if (-not $NoBrowser) {
    Start-Process $openUrl
}
