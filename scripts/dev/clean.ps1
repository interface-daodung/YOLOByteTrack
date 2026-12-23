# Stop the demo and remove build output + runtime state.
. "$PSScriptRoot\_common.ps1"

& "$PSScriptRoot\down.ps1"

$targets = @(
    (Join-Path $Root 'src\YOLOByteTrack.App\bin'),
    (Join-Path $Root 'src\YOLOByteTrack.App\obj'),
    (Join-Path $Root '.run'),
    (Join-Path $Root 'tools\paintline3d\out\frames')
)

foreach ($target in $targets) {
    if (Test-Path $target) {
        Remove-Item $target -Recurse -Force -ErrorAction SilentlyContinue
        Write-Note "Removed $target"
    }
}

Write-Step 'Clean complete (models, data and dataset are kept).'
