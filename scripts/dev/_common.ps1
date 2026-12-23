# Shared helpers for the dev scripts (dot-source this file).
$ErrorActionPreference = 'Stop'

$script:Root = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$script:RunDir = Join-Path $Root '.run'
$script:LogDir = Join-Path $RunDir 'logs'
$script:StateFile = Join-Path $RunDir 'state.json'

function Initialize-RunDirs {
    if (-not (Test-Path $RunDir)) { New-Item -ItemType Directory -Force -Path $RunDir | Out-Null }
    if (-not (Test-Path $LogDir)) { New-Item -ItemType Directory -Force -Path $LogDir | Out-Null }
}

function Write-Step([string]$Message) {
    Write-Host "[dev] $Message" -ForegroundColor Cyan
}

function Write-Note([string]$Message) {
    Write-Host "[dev] $Message" -ForegroundColor DarkGray
}

function Write-Warn([string]$Message) {
    Write-Host "[dev] $Message" -ForegroundColor Yellow
}

function Write-Fail([string]$Message) {
    Write-Host "[dev] $Message" -ForegroundColor Red
}

function Get-State {
    if (Test-Path $StateFile) {
        try { return Get-Content $StateFile -Raw | ConvertFrom-Json } catch { }
    }
    return [pscustomobject]@{}
}

function Set-StateValue([string]$Name, $Value) {
    $state = Get-State
    $state | Add-Member -NotePropertyName $Name -NotePropertyValue $Value -Force
    $state | ConvertTo-Json -Depth 5 | Set-Content -Path $StateFile -Encoding utf8
}

function Get-StateValue([string]$Name) {
    $state = Get-State
    $prop = $state.PSObject.Properties[$Name]
    if ($null -eq $prop) { return $null }
    return $prop.Value
}

function Get-SavedPid([string]$Name) {
    $value = Get-StateValue $Name
    if ($null -eq $value) { $value = Get-StateValue ($Name + 'Pid') }
    if ($null -eq $value) { return $null }
    return [int]$value
}

function Stop-ProcessTree([int]$ProcessId) {
    try {
        & taskkill /PID $ProcessId /T /F 2>$null | Out-Null
        return ($LASTEXITCODE -eq 0)
    } catch {
        return $false
    }
}

function Stop-SavedProcess([string]$Name) {
    $saved = Get-SavedPid $Name
    if ($null -eq $saved) { return $false }
    $proc = Get-Process -Id $saved -ErrorAction SilentlyContinue
    if ($null -ne $proc) {
        $ok = Stop-ProcessTree $saved
        Start-Sleep -Milliseconds 150
        if (-not $ok -and (Get-Process -Id $saved -ErrorAction SilentlyContinue)) {
            Write-Warn "Cannot stop $Name (PID $saved) - likely running as Administrator. Close it from an Admin PowerShell or Task Manager."
            return $false
        }
        return $true
    }
    return $false
}

# Stop every instance of an executable that belongs to this repo, even when it was
# started outside the scripts or state.json lost its PID (a leftover app keeps the
# dashboard port busy and the next 'make up' would fail).
function Stop-RepoProcesses([string]$ProcessName, [string]$PathPrefix = $script:Root) {
    $stopped = 0
    $procs = Get-CimInstance Win32_Process -Filter "Name='$ProcessName'" -ErrorAction SilentlyContinue |
        Where-Object { $_.ExecutablePath -and $_.ExecutablePath.StartsWith($PathPrefix, [StringComparison]::OrdinalIgnoreCase) }
    foreach ($proc in $procs) {
        if (Stop-ProcessTree $proc.ProcessId) {
            $stopped++
        }
    }
    return $stopped
}

function Test-TcpPort([int]$Port, [string]$HostName = '127.0.0.1', [int]$TimeoutMs = 800) {
    $client = New-Object System.Net.Sockets.TcpClient
    try {
        $async = $client.BeginConnect($HostName, $Port, $null, $null)
        if (-not $async.AsyncWaitHandle.WaitOne($TimeoutMs)) { return $false }
        $client.EndConnect($async)
        return $true
    } catch {
        return $false
    } finally {
        $client.Dispose()
    }
}

function Wait-HttpOk([string]$Url, [int]$TimeoutSeconds = 30) {
    $deadline = (Get-Date).AddSeconds($TimeoutSeconds)
    while ((Get-Date) -lt $deadline) {
        try {
            $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2
            if ($response.StatusCode -eq 200) { return $true }
        } catch { }
        Start-Sleep -Milliseconds 400
    }
    return $false
}

# Header do DashboardServer gắn vào mọi response, dùng để phân biệt dashboard của app
# này với một server khác đang chiếm cùng cổng (vd llama.cpp server mặc định :8080).
$script:DashboardHeader = 'X-YOLOByteTrack-Dashboard'

function Get-ServerIdentity([string]$Url) {
    # 'yolobyte-track' | 'other' | 'none'
    try {
        $response = Invoke-WebRequest -Uri $Url -UseBasicParsing -TimeoutSec 2
        if ($response.Headers[$script:DashboardHeader]) { return 'yolobyte-track' }
        return 'other'
    } catch {
        return 'none'
    }
}

function Test-IsYoloDashboard([string]$BaseUrl) {
    return (Get-ServerIdentity ($BaseUrl.TrimEnd('/') + '/healthz')) -eq 'yolobyte-track'
}

function Get-RepoPython {
    $venv = Join-Path $Root 'scripts\.venv\Scripts\python.exe'
    if (Test-Path $venv) { return $venv }
    return 'python'
}
