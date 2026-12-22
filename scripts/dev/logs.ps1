# Follow the runtime logs (Ctrl+C to stop).
. "$PSScriptRoot\_common.ps1"

Initialize-RunDirs

$files = @('app.log', 'app.err.log', 'mediamtx.log', 'mediamtx.err.log', 'ffmpeg.err.log') |
    ForEach-Object { Join-Path $LogDir $_ } |
    Where-Object { Test-Path $_ }

if (-not $files) {
    Write-Note 'No log files yet. Start the demo with: make up'
    return
}

Write-Step 'Following logs (Ctrl+C to stop)'
Get-Content -Path $files -Wait -Tail 10
