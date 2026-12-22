# Open the dashboard in the default browser.
. "$PSScriptRoot\_common.ps1"

$url = Get-StateValue 'dashboardUrl'
if (-not $url) { $url = 'http://127.0.0.1:8090/' }
Start-Process $url
Write-Note "Opened $url"
