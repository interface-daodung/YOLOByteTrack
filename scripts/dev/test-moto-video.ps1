# Smoke-test models/yoloSmoto.onnx on data/paint_conveyor.mp4 with the C# app
# (headless, no dashboard) and print the counted parts after a few seconds.
#
# Usage:
#   scripts/dev/test-moto-video.ps1
#   scripts/dev/test-moto-video.ps1 -Model models\yoloSmoto.onnx -Seconds 90 -Conf 0.3
param(
    [string]$Model = 'models\yoloSmoto.onnx',
    [string]$Video = 'data\paint_conveyor.mp4',
    [int]$Seconds = 60,
    [double]$Conf = 0.3
)

$ErrorActionPreference = 'Stop'
. "$PSScriptRoot\_common.ps1"

$classNames = @(
    'COVER_HANDLE_FRONT', 'OVER_HEAD_LIGHT', 'COVER_MASK', 'COVER_FRONT_SHIELD', 'FENDER_FRONT',
    'COVER_SIDE_UPR_LH', 'COVER_SIDE_UPR_RH', 'COVER_BODY_LH', 'COVER_BODY_RH', 'COVER_CENTER', 'COVER_TAIL_LIGHT'
)

$modelPath = if ([System.IO.Path]::IsPathRooted($Model)) { $Model } else { Join-Path $Root $Model }
$videoPath = if ([System.IO.Path]::IsPathRooted($Video)) { $Video } else { Join-Path $Root $Video }
if (-not (Test-Path $modelPath)) { throw "Missing model: $modelPath (run: make train-moto)" }
if (-not (Test-Path $videoPath)) { throw "Missing video: $videoPath (run: make paintline-render)" }

Push-Location $Root
try {
    Write-Step 'Building the .NET app'
    & dotnet build 'src\YOLOByteTrack.App\YOLOByteTrack.App.csproj' -c Debug -v q --nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed" }

    $exe = Join-Path $Root 'src\YOLOByteTrack.App\bin\Debug\net8.0\YOLOByteTrack.App.exe'
    $exeDir = Split-Path $exe
    $rtspStore = Join-Path $exeDir 'rtsp-source.json'
    $rtspBackup = "$rtspStore.bak"
    if (Test-Path $rtspStore) { Move-Item -Force $rtspStore $rtspBackup }

    $outLog = Join-Path $Root '.run\moto-video-test.out.log'
    $errLog = Join-Path $Root '.run\moto-video-test.err.log'
    New-Item -ItemType Directory -Force (Join-Path $Root '.run') | Out-Null
    New-Item -ItemType Directory -Force (Join-Path $Root 'data\logs') | Out-Null
    Remove-Item -Force $outLog, $errLog -ErrorAction SilentlyContinue

    $env:VideoSource__Type = 'VideoFile'
    $env:VideoSource__FilePath = $videoPath
    $env:VideoSource__LoopVideo = 'true'
    $env:Model__OnnxPath = $modelPath
    $env:Model__ConfidenceThreshold = "$Conf"
    $env:Display__ShowWindow = 'false'
    $env:Dashboard__Enabled = 'false'
    $env:Counter__LogCsvPath = (Join-Path $Root 'data\logs\counts_moto.csv')
    for ($i = 0; $i -lt $classNames.Count; $i++) {
        Set-Item -Path "env:Model__ClassNames__$i" -Value $classNames[$i]
    }

    Write-Step "Running $Seconds s on $([System.IO.Path]::GetFileName($videoPath)) (conf=$Conf)"
    $proc = Start-Process -FilePath $exe -ArgumentList '--no-window' -PassThru -NoNewWindow `
        -RedirectStandardOutput $outLog -RedirectStandardError $errLog
    try {
        Start-Sleep -Seconds $Seconds
    } finally {
        if (-not $proc.HasExited) { Stop-Process -Id $proc.Id -Force }
        if (Test-Path $rtspBackup) { Move-Item -Force $rtspBackup $rtspStore }
    }

    $lines = @(Get-Content $outLog -ErrorAction SilentlyContinue)
    $counts = @($lines | Where-Object { $_ -like '*[COUNT]*' })
    $errors = @(Get-Content $errLog -ErrorAction SilentlyContinue)

    Write-Host ''
    Write-Host "COUNT events: $($counts.Count)"
    $counts | Select-Object -First 12 | ForEach-Object { Write-Host "  $_" }
    if ($errors.Count) {
        Write-Host 'stderr:' -ForegroundColor Yellow
        $errors | Select-Object -First 12 | ForEach-Object { Write-Host "  $_" }
    }
    $totalLine = $counts | Select-Object -Last 1
    if ($counts.Count -eq 0) {
        Write-Warning 'No part crossed the counting line. Check the model or lower -Conf.'
    } else {
        Write-Step "OK - last event: $totalLine"
    }
} finally {
    Pop-Location
}
