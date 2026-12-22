# Fine-tune YOLO11n on the synthetic conveyor dataset and export models/conveyor.onnx.
param(
    [int]$Epochs = 30,
    [int]$ImgSize = 512,
    [int]$Batch = 16,
    [string]$Device = 'cpu'
)

. "$PSScriptRoot\_common.ps1"

$python = Get-RepoPython
$datasetYaml = Join-Path $Root 'scripts\dataset.yaml'
$trainImages = Join-Path $Root 'data\dataset\images\train'

if (-not (Test-Path $datasetYaml)) { throw "Missing $datasetYaml" }
if (-not (Test-Path $trainImages)) {
    throw "Dataset not found. Run: make train-dataset"
}

$baseModel = Join-Path $Root 'scripts\yolo11n.pt'
if (-not (Test-Path $baseModel)) { $baseModel = 'yolo11n.pt' }

$env:PYTHONIOENCODING = 'utf-8'
# Đừng để ultralytics tự pip install (venv này dùng Python 3.15, onnxruntime chưa có wheel).
$env:YOLO_AUTOINSTALL = 'False'
Push-Location (Join-Path $Root 'scripts')
try {
    Write-Step "Training YOLO11n: epochs=$Epochs imgsz=$ImgSize batch=$Batch device=$Device"
    Write-Note "Dataset: $trainImages"

    & $python 'train.py' --model $baseModel --data 'dataset.yaml' `
        --epochs $Epochs --imgsz $ImgSize --batch $Batch --device $Device
    if ($LASTEXITCODE -ne 0) { throw "Training failed (exit code $LASTEXITCODE)" }

    $weights = Join-Path $Root 'scripts\runs\detect\conveyor_train\weights\best.pt'
    if (-not (Test-Path $weights)) { throw "Training finished but weights not found: $weights" }

    $output = Join-Path $Root 'models\conveyor.onnx'
    Write-Step 'Exporting ONNX for the C# app'
    & $python 'export_onnx.py' --weights $weights --imgsz 640 --output $output
    if ($LASTEXITCODE -ne 0) { throw "ONNX export failed (exit code $LASTEXITCODE)" }

    $size = [math]::Round((Get-Item $output).Length / 1MB, 2)
    Write-Step "Model ready: $output ($size MB)"
    Write-Note 'Restart the demo (make down / make up) to load the new model.'
} finally {
    Pop-Location
}
