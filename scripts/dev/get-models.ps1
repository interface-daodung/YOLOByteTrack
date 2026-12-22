# Download ONNX models into models/ using the Hugging Face `hf` CLI.
#
# Repo id resolution order: -Repo > $env:HF_REPO > scripts/models.json ("hfRepo").
# Files listed in scripts/models.json are pulled from the repo root; missing files
# already present locally are skipped unless -Force is given.
param(
    [string[]]$Name,
    [string]$Repo,
    [string]$Revision,
    [switch]$Force,
    [switch]$Status
)

. "$PSScriptRoot\_common.ps1"

$manifestPath = Join-Path $Root 'scripts\models.json'
if (-not (Test-Path $manifestPath)) { throw "Missing model manifest: $manifestPath" }
$manifest = Get-Content $manifestPath -Raw -Encoding utf8 | ConvertFrom-Json

$localDir = Join-Path $Root ($(if ($manifest.localDir) { $manifest.localDir } else { 'models' }))
$files = @($manifest.files | Where-Object { $_ })
$required = @($manifest.required | Where-Object { $_ })

if ($Name) {
    $files = @($Name)
} elseif ($files.Count -eq 0) {
    throw "No files listed in $manifestPath"
}

$repoId = if ($Repo) { $Repo }
          elseif ($env:HF_REPO) { $env:HF_REPO }
          elseif ($manifest.hfRepo) { [string]$manifest.hfRepo }
          else { '' }
$rev = if ($Revision) { $Revision }
       elseif ($env:HF_REVISION) { $env:HF_REVISION }
       elseif ($manifest.revision) { [string]$manifest.revision }
       else { 'main' }

function Get-ModelPath([string]$File) {
    return (Join-Path $localDir ($File -replace '/', '\'))
}

if ($Status) {
    if ($repoId) { Write-Step "Hugging Face repo: $repoId (revision $rev)" }
    else { Write-Warn 'Hugging Face repo is not configured (scripts/models.json "hfRepo" or $env:HF_REPO)' }
    foreach ($file in $files) {
        $path = Get-ModelPath $file
        if (Test-Path $path) {
            $mb = [math]::Round((Get-Item $path).Length / 1MB, 1)
            $tag = if ($required -contains $file) { 'required' } else { 'optional' }
            Write-Host ("  [ok]      {0,-24} {1,7} MB  ({2})" -f $file, $mb, $tag)
        } else {
            Write-Host ("  [missing] {0}" -f $file)
        }
    }
    return
}

$missing = @($files | Where-Object { $Force -or -not (Test-Path (Get-ModelPath $_)) })
if ($missing.Count -eq 0) {
    Write-Step "All requested models are already in $localDir"
    return
}

if (-not $repoId) {
    throw "Hugging Face repo is not configured. Set `"hfRepo`" in scripts/models.json (e.g. `"your-name/YOLOByteTrack-models`") or set `$env:HF_REPO, then retry (make models)."
}

$hf = Join-Path $Root 'scripts\.venv\Scripts\hf.exe'
if (-not (Test-Path $hf)) {
    $globalHf = Get-Command hf -ErrorAction SilentlyContinue
    if ($globalHf) { $hf = $globalHf.Source }
    else { throw "hf CLI not found. Run 'make setup' (installs huggingface_hub into scripts/.venv) or install it: pip install -U huggingface_hub." }
}

New-Item -ItemType Directory -Force -Path $localDir | Out-Null
Write-Step "Pulling models from $repoId (revision $rev) into $localDir"

$failed = @()
$authHint = $false
$oldEap = $ErrorActionPreference
$ErrorActionPreference = 'Continue'
try {
    foreach ($file in $missing) {
        $dest = Get-ModelPath $file
        if ($Force -and (Test-Path $dest)) { Remove-Item $dest -Force -ErrorAction SilentlyContinue }
        Write-Step "Downloading $file"
        $output = & $hf download $repoId $file --revision $rev --local-dir $localDir 2>&1
        $code = $LASTEXITCODE
        $text = ($output | Out-String)
        if ($code -ne 0 -or -not (Test-Path $dest)) {
            $failed += $file
            Write-Warn "Failed to download $file (exit $code)"
            $lines = @($output | Where-Object { $_ -match '\S' } | Select-Object -Last 4)
            foreach ($line in $lines) { Write-Note ("  " + $line.ToString().Trim()) }
            if ($text -match '401|403|Unauthorized|Forbidden|token|login|auth') { $authHint = $true }
        } else {
            $mb = [math]::Round((Get-Item $dest).Length / 1MB, 1)
            Write-Note "Saved $dest ($mb MB)"
        }
    }
} finally {
    $ErrorActionPreference = $oldEap
}

if ($authHint) {
    Write-Warn "The repo may be private. Log in once: scripts\.venv\Scripts\hf.exe auth login (or set `$env:HF_TOKEN)."
}

if ($Name) {
    $stillMissing = @($files | Where-Object { -not (Test-Path (Get-ModelPath $_)) })
    if ($stillMissing.Count -gt 0) {
        throw "Failed to download model(s): $($stillMissing -join ', '). Check scripts/models.json (hfRepo/files) and that the files exist in the repo."
    }
} else {
    $stillMissingRequired = @($required | Where-Object { -not (Test-Path (Get-ModelPath $_)) })
    if ($stillMissingRequired.Count -gt 0) {
        throw "Missing required model(s): $($stillMissingRequired -join ', '). Check scripts/models.json (hfRepo/files) and that the files exist in the repo."
    }
}

if ($failed.Count -gt 0) {
    Write-Warn "Some optional model(s) could not be downloaded: $($failed -join ', ')"
}

Write-Step "Models ready in $localDir"
