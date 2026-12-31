# Remove generated data and reinstallable dependencies while keeping source assets,
# input videos, and existing model weights.
. "$PSScriptRoot\_common.ps1"

& "$PSScriptRoot\clean.ps1"

$targets = @(
    'scripts\.venv',
    'scripts\runs',
    'tools\paintline3d\node_modules',
    'tools\mediamtx\mediamtx.exe',
    'tools\mediamtx\auto.crt',
    'tools\mediamtx\auto.key',
    'tools\conveyor3d\out',
    'data\bottle_dataset',
    'data\bottle_real_crops',
    'data\bottle_real_cutouts',
    'data\eval_moto',
    'data\moto_parts_dataset',
    'data\yolox_bottle_dataset',
    'data\yolox_moto_dataset',
    'data\logs',
    'data\paint_conveyor.mp4',
    'data\paint_conveyor_cam1.mp4',
    'data\paint_conveyor_cam2.mp4',
    'data\paint_conveyor_cam1_2560x1440.mp4',
    'data\paint_conveyor_cam2_2560x1440.mp4',
    'data\paint_conveyor_real_cam1.mp4',
    'data\paint_conveyor_real_cam2.mp4',
    'data\bottle_conveyor.mp4',
    'data\moto_video_labels.json',
    'data\bottle_video_labels.json'
)

foreach ($relativePath in $targets) {
    $target = Join-Path $Root $relativePath
    if (Test-Path -LiteralPath $target) {
        Remove-Item -LiteralPath $target -Recurse -Force -ErrorAction Stop
        Write-Note "Removed $relativePath"
    }
}

Write-Step 'Recreatable data and dependencies removed. Run make setup to reinstall dependencies.'
