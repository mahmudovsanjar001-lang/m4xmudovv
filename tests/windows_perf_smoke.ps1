<#
.SYNOPSIS
    Real Windows smoke/performance test for m4xmudovv.

.DESCRIPTION
    Launches a published m4xmudovv.exe, waits until the main window is ready, then samples
    startup time, working set, private memory, CPU usage, threads and handles for a while.
    It reads the app's own "Startup phase:" log lines and writes report.json + report.md.

    Run this on a real Windows 10/11 machine (or a windows-latest GitHub runner), not on Linux.

.PARAMETER ExePath
    Path to m4xmudovv.exe. Defaults to publish\m4xmudovv.exe relative to the repository.

.PARAMETER StartupMode
    Launch with --startup (the "Start with Windows" scenario, hidden to tray).

.PARAMETER IdleSeconds
    How long to sample after the app is ready. Default 30.

.PARAMETER OutputDir
    Where report.json / report.md are written. Default artifacts\perf.

.PARAMETER LaunchTimeoutSeconds
    How long to wait for the window/log before giving up. Default 60.

.EXAMPLE
    powershell -ExecutionPolicy Bypass -File tests\windows_perf_smoke.ps1 -ExePath publish\m4xmudovv.exe
#>
[CmdletBinding()]
param(
    [string]$ExePath = "",
    [switch]$StartupMode,
    [int]$IdleSeconds = 30,
    [string]$OutputDir = "",
    [int]$LaunchTimeoutSeconds = 60,
    [switch]$StopExisting
)

$ErrorActionPreference = "Stop"

function Resolve-RepoRoot {
    if ($PSScriptRoot) { return (Split-Path -Parent $PSScriptRoot) }
    return (Get-Location).Path
}

$repoRoot = Resolve-RepoRoot
if ([string]::IsNullOrWhiteSpace($ExePath)) {
    $candidates = @(
        (Join-Path $repoRoot "publish\m4xmudovv.exe"),
        (Join-Path $repoRoot "src\m4xmudovv\bin\Release\net8.0-windows10.0.19041.0\win-x64\m4xmudovv.exe"),
        (Join-Path $repoRoot "dist\m4xmudovv\m4xmudovv.exe")
    )
    $ExePath = $candidates | Where-Object { Test-Path $_ } | Select-Object -First 1
}
if ([string]::IsNullOrWhiteSpace($ExePath) -or -not (Test-Path $ExePath)) {
    throw "m4xmudovv.exe was not found. Publish first or pass -ExePath."
}
$ExePath = (Resolve-Path $ExePath).Path

if ([string]::IsNullOrWhiteSpace($OutputDir)) { $OutputDir = Join-Path $repoRoot "artifacts\perf" }
New-Item -ItemType Directory -Force -Path $OutputDir | Out-Null

$dataRoot = Join-Path $env:LOCALAPPDATA "m4xmudovv"
$logPath = Join-Path $dataRoot "logs\m4xmudovv.log"

$existing = @(Get-Process -Name "m4xmudovv" -ErrorAction SilentlyContinue)
if ($existing.Count -gt 0) {
    if (-not $StopExisting) {
        throw "m4xmudovv is already running (single-instance). Close it first or pass -StopExisting."
    }
    $existing | ForEach-Object { try { $_.Kill(); $_.WaitForExit(5000) | Out-Null } catch { } }
    Start-Sleep -Milliseconds 500
}

$logStartLength = 0
if (Test-Path $logPath) { $logStartLength = (Get-Item $logPath).Length }

$cpuCount = [Environment]::ProcessorCount
$arguments = @()
if ($StartupMode) { $arguments += "--startup" }

$startedAt = Get-Date
$sw = [System.Diagnostics.Stopwatch]::StartNew()
$proc = Start-Process -FilePath $ExePath -ArgumentList $arguments -PassThru
$proc.Refresh()

$readyAt = $null
$windowSeenAt = $null
$readySource = "timeout"
$logLines = @()

while ($sw.Elapsed.TotalSeconds -lt $LaunchTimeoutSeconds) {
    Start-Sleep -Milliseconds 250
    if ($proc.HasExited) { break }

    if ($null -eq $windowSeenAt) {
        try {
            $proc.Refresh()
            if ($proc.MainWindowHandle -ne [IntPtr]::Zero) {
                $windowSeenAt = $sw.Elapsed.TotalMilliseconds
            }
        } catch { }
    }

    if (Test-Path $logPath) {
        try {
            $lines = @(Get-Content -Path $logPath -Encoding UTF8 -Tail 80)
            $ready = $lines | Where-Object { $_ -match "Startup phase: main window ready" } | Select-Object -Last 1
            if ($ready) {
                $logLines = $lines
                $readyAt = $sw.Elapsed.TotalMilliseconds
                $readySource = "log"
                break
            }
        } catch { }
    }

    if ($null -ne $windowSeenAt -and $StartupMode) {
        $readyAt = $windowSeenAt
        $readySource = "window"
        break
    }
    if ($null -ne $windowSeenAt -and $sw.Elapsed.TotalSeconds -ge 5) {
        $readyAt = $windowSeenAt
        $readySource = "window"
        break
    }
}

$exitedEarly = $proc.HasExited

if ([string]::IsNullOrWhiteSpace($readyAt)) {
    $readyAt = $sw.Elapsed.TotalMilliseconds
    if (-not $StartupMode -and $null -ne $windowSeenAt) { $readySource = "window" }
}

# Give the UI a moment to settle before the first sample.
Start-Sleep -Milliseconds 500

$samples = @()
$sampleCount = [Math]::Max(1, [Math]::Ceiling($IdleSeconds / 2.0))
for ($i = 0; $i -lt $sampleCount; $i++) {
    Start-Sleep -Seconds 2
    try {
        $proc.Refresh()
        $cpuSeconds = $proc.TotalProcessorTime.TotalSeconds
        $samples += [pscustomobject]@{
            t = [Math]::Round($sw.Elapsed.TotalSeconds, 1)
            workingSetMB = [Math]::Round($proc.WorkingSet64 / 1MB, 1)
            privateMB = [Math]::Round($proc.PrivateMemorySize64 / 1MB, 1)
            cpuSeconds = [Math]::Round($cpuSeconds, 2)
            threads = $proc.Threads.Count
            handles = $proc.HandleCount
        }
    } catch { break }
    if ($proc.HasExited) { break }
}

$lastSample = $samples | Select-Object -Last 1
$firstSample = $samples | Select-Object -First 1
$cpuPercent = $null
if ($firstSample -and $lastSample -and $lastSample.t -gt $firstSample.t) {
    $cpuPercent = [Math]::Round(
        (($lastSample.cpuSeconds - $firstSample.cpuSeconds) / ($lastSample.t - $firstSample.t)) / $cpuCount * 100.0, 2)
}

$phaseLog = @()
if (Test-Path $logPath) {
    try {
        $all = @(Get-Content -Path $logPath -Encoding UTF8 -Tail 400)
        $phaseLog = @($all | Where-Object { $_ -match "Startup phase:|Gaming mode:|Idle mode:" })
    } catch { }
}

$closedGracefully = $false
if (-not $proc.HasExited) {
    try {
        $closedGracefully = $proc.CloseMainWindow()
        if ($closedGracefully) { $proc.WaitForExit(10000) | Out-Null }
        if (-not $proc.HasExited) { $proc.Kill(); $proc.WaitForExit(5000) | Out-Null }
    } catch {
        try { $proc.Kill() } catch { }
    }
}

$appVersion = ""
try {
    $appVersion = (Get-Item $ExePath).VersionInfo.ProductVersion
} catch { }

$report = [pscustomobject]@{
    generatedAt = (Get-Date).ToString("o")
    machine = [pscustomobject]@{
        computer = $env:COMPUTERNAME
        os = [System.Environment]::OSVersion.VersionString
        logicalProcessors = $cpuCount
        dotnetEnvironment = $env:DOTNET_VERSION
    }
    app = [pscustomobject]@{
        exe = $ExePath
        version = $appVersion
        startupMode = [bool]$StartupMode
    }
    result = [pscustomobject]@{
        startedAt = $startedAt.ToString("o")
        readyMs = [Math]::Round($readyAt, 0)
        readySource = $readySource
        windowSeenMs = if ($null -ne $windowSeenAt) { [Math]::Round($windowSeenAt, 0) } else { $null }
        exitedEarly = $exitedEarly
        closedGracefully = $closedGracefully
        workingSetMB = if ($lastSample) { $lastSample.workingSetMB } else { $null }
        privateMB = if ($lastSample) { $lastSample.privateMB } else { $null }
        cpuPercentOfOneCore = $cpuPercent
        threads = if ($lastSample) { $lastSample.threads } else { $null }
        handles = if ($lastSample) { $lastSample.handles } else { $null }
        idleSeconds = $IdleSeconds
    }
    samples = $samples
    startupLog = $phaseLog
}

$jsonPath = Join-Path $OutputDir "report.json"
$mdPath = Join-Path $OutputDir "report.md"
$report | ConvertTo-Json -Depth 8 | Set-Content -Path $jsonPath -Encoding UTF8

$lines = @()
$lines += "# m4xmudovv performance smoke report"
$lines += ""
$lines += "- Generated: $($report.generatedAt)"
$lines += "- Machine: $($env:COMPUTERNAME) / $([System.Environment]::OSVersion.VersionString) / $cpuCount logical CPUs"
$lines += "- Build: $appVersion ($ExePath)"
$lines += "- Mode: $(if ($StartupMode) { 'start with Windows (--startup, tray)' } else { 'normal launch' })"
$lines += ""
$lines += "| Metric | Value |"
$lines += "| --- | --- |"
$lines += "| Ready (window/log) | $($report.result.readyMs) ms (source: $readySource) |"
$lines += "| Working set | $($report.result.workingSetMB) MB |"
$lines += "| Private memory | $($report.result.privateMB) MB |"
$lines += "| CPU (one core) | $($report.result.cpuPercentOfOneCore) % |"
$lines += "| Threads / handles | $($report.result.threads) / $($report.result.handles) |"
$lines += "| Exited early | $($report.result.exitedEarly) |"
$lines += "| Closed gracefully | $($report.result.closedGracefully) |"
$lines += ""
if ($samples.Count -gt 0) {
    $lines += "## Samples"
    $lines += ""
    $lines += "| t (s) | Working set (MB) | Private (MB) | CPU (s) | Threads | Handles |"
    $lines += "| --- | --- | --- | --- | --- | --- |"
    foreach ($s in $samples) {
        $lines += "| $($s.t) | $($s.workingSetMB) | $($s.privateMB) | $($s.cpuSeconds) | $($s.threads) | $($s.handles) |"
    }
    $lines += ""
}
if ($phaseLog.Count -gt 0) {
    $lines += "## Startup log"
    $lines += ""
    $lines += '```'
    $lines += $phaseLog
    $lines += '```'
    $lines += ""
}
$lines += "Report JSON: $jsonPath"
$lines | Set-Content -Path $mdPath -Encoding UTF8

Write-Host ""
Write-Host "Ready:      $($report.result.readyMs) ms ($readySource)"
Write-Host "WorkingSet: $($report.result.workingSetMB) MB"
Write-Host "Private:    $($report.result.privateMB) MB"
Write-Host "CPU:        $($report.result.cpuPercentOfOneCore) % of one core"
Write-Host "Report:     $mdPath"
Write-Host ""

if ($exitedEarly) { exit 2 }
exit 0
