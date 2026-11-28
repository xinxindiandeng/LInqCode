<#
.SYNOPSIS
Measures application cold start (process start → main window handle) from the
outside and writes a JSON baseline so MOD-10 ("cold start must not exceed the
P0 baseline by more than 5%") can actually be judged.

.DESCRIPTION
The measurement is deliberately outside the app: no instrumentation is compiled
into the product, so what is measured is exactly what a user waits for.

  * every run starts a fresh process, waits for MainWindowHandle != 0, then
    optionally waits for input idle ("可输入"), records working set, closes it
  * the single-instance guard means only one LinqCode may run at a time, so the script
    refuses to start when a LinqCode process is already running instead of silently
    measuring the wrong process
  * -ModulesRuntime legacy replays the same runs with LINQCODE_MODULES_RUNTIME=legacy,
    which isolates the new kernel's startup cost from everything else
  * -Baseline compares the median against a previous baseline; the gate fails
    (exit 1) when median > baseline * 1.05

.PARAMETER Baseline
Path to a previous baseline JSON (cold-start-latest.json works). Enables the
MOD-10 gate.

.EXAMPLE
pwsh scripts/measure-cold-start.ps1 -Runs 5

.EXAMPLE
pwsh scripts/measure-cold-start.ps1 -Runs 5 -ModulesRuntime legacy

.EXAMPLE
pwsh scripts/measure-cold-start.ps1 -Runs 5 -Baseline artifacts/baseline/cold-start-latest.json
#>
[CmdletBinding()]
param(
    [string]$ExePath,
    [int]$Runs = 5,
    [int]$Warmup = 1,
    [int]$TimeoutSeconds = 60,
    [ValidateSet('v2', 'legacy', 'inherit')]
    [string]$ModulesRuntime = 'inherit',
    [string]$Baseline,
    [string]$OutputPath,
    [switch]$NoLatest,
    [switch]$KeepWindowsOpen
)

$ErrorActionPreference = 'Stop'
$repoRoot = Split-Path -Parent $PSScriptRoot
$artifacts = Join-Path $repoRoot 'artifacts'

function Resolve-Exe {
    param([string]$Explicit)
    if ($Explicit) {
        if (-not (Test-Path $Explicit)) { throw "Executable not found: $Explicit" }
        return (Resolve-Path $Explicit).Path
    }

    $candidates = @(
        (Join-Path $artifacts 'publish\LinqCode.App\release_win-x64\LinqCode.exe'),
        (Join-Path $artifacts 'bin\LinqCode.App\release\LinqCode.exe'),
        (Join-Path $artifacts 'bin\LinqCode.App\debug\LinqCode.exe')
    )
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return (Resolve-Path $candidate).Path }
    }

    throw "No LinqCode.exe found. Run scripts/package-release.ps1 or dotnet build first, or pass -ExePath."
}

function Get-RunningLp {
    # LinqCode.exe 单实例：已有的实例会让新进程立刻退出，测到的就不是冷启动。
    return @(Get-Process -Name 'LinqCode' -ErrorAction SilentlyContinue)
}

function Measure-One {
    param(
        [string]$Exe,
        [int]$TimeoutSeconds,
        [string]$RuntimeMode
    )

    $startInfo = [System.Diagnostics.ProcessStartInfo]::new($Exe)
    $startInfo.UseShellExecute = $false
    $startInfo.WorkingDirectory = Split-Path -Parent $Exe
    if ($RuntimeMode -ne 'inherit') {
        $startInfo.Environment['LINQCODE_MODULES_RUNTIME'] = $RuntimeMode
    }

    $watch = [System.Diagnostics.Stopwatch]::StartNew()
    $process = [System.Diagnostics.Process]::Start($startInfo)
    try {
        $deadline = $watch.Elapsed.TotalSeconds + $TimeoutSeconds
        while ($watch.Elapsed.TotalSeconds -lt $deadline) {
            $process.Refresh()
            if ($process.HasExited) {
                return [pscustomobject]@{
                    Ok          = $false
                    WindowMs    = $null
                    InputIdleMs = $null
                    WorkingSet  = $null
                    Error       = "process exited before showing a window (exit=$($process.ExitCode))"
                }
            }

            if ($process.MainWindowHandle -ne [IntPtr]::Zero) { break }
            Start-Sleep -Milliseconds 10
        }

        $process.Refresh()
        if ($process.MainWindowHandle -eq [IntPtr]::Zero) {
            return [pscustomobject]@{
                Ok          = $false
                WindowMs    = $null
                InputIdleMs = $null
                WorkingSet  = $null
                Error       = "no main window within $TimeoutSeconds s"
            }
        }

        $windowMs = [Math]::Round($watch.Elapsed.TotalMilliseconds, 1)
        $inputIdleMs = $null
        try {
            if ($process.WaitForInputIdle(5000)) {
                $inputIdleMs = [Math]::Round($watch.Elapsed.TotalMilliseconds, 1)
            }
        }
        catch [System.InvalidOperationException] {
            # 已退出或没有消息循环；保留窗口时间即可。
        }

        $process.Refresh()
        $workingSet = if ($process.HasExited) { $null } else { $process.WorkingSet64 }

        return [pscustomobject]@{
            Ok          = $true
            WindowMs    = $windowMs
            InputIdleMs = $inputIdleMs
            WorkingSet  = $workingSet
            Error       = $null
        }
    }
    finally {
        if (-not $process.HasExited) {
            if ($KeepWindowsOpen) {
                Write-Host "  (left running: pid $($process.Id))" -ForegroundColor DarkGray
            }
            else {
                $null = $process.CloseMainWindow()
                if (-not $process.WaitForExit(5000)) {
                    try { $process.Kill($true) } catch { }
                    $null = $process.WaitForExit(5000)
                }
            }
        }

        $process.Dispose()
    }
}

function Measure-Batch {
    param(
        [string]$Exe,
        [int]$Total,
        [int]$WarmupCount,
        [int]$TimeoutSeconds,
        [string]$RuntimeMode
    )

    $samples = [System.Collections.Generic.List[double]]::new()
    $inputSamples = [System.Collections.Generic.List[double]]::new()
    $workingSets = [System.Collections.Generic.List[long]]::new()
    $failures = [System.Collections.Generic.List[string]]::new()

    for ($index = 1; $index -le ($Total + $WarmupCount); $index++) {
        $isWarmup = $index -le $WarmupCount
        $label = if ($isWarmup) { "warmup $index/$WarmupCount" } else { "run $($index - $WarmupCount)/$Total" }
        $result = Measure-One -Exe $Exe -TimeoutSeconds $TimeoutSeconds -RuntimeMode $RuntimeMode

        if (-not $result.Ok) {
            Write-Host "  $label : FAILED — $($result.Error)" -ForegroundColor Red
            $failures.Add($result.Error)
            Start-Sleep -Milliseconds 500
            continue
        }

        if ($isWarmup) {
            Write-Host "  $label : $($result.WindowMs) ms (discarded)" -ForegroundColor DarkGray
            Start-Sleep -Milliseconds 300
            continue
        }

        $samples.Add($result.WindowMs)
        if ($null -ne $result.InputIdleMs) { $inputSamples.Add($result.InputIdleMs) }
        if ($null -ne $result.WorkingSet) { $workingSets.Add($result.WorkingSet) }
        Write-Host "  $label : $($result.WindowMs) ms (input idle: $($result.InputIdleMs) ms)"
        Start-Sleep -Milliseconds 300
    }

    return [pscustomobject]@{
        Samples      = $samples
        InputSamples = $inputSamples
        WorkingSets  = $workingSets
        Failures     = $failures
    }
}

function Get-Median {
    param([System.Collections.Generic.List[double]]$Values)
    if ($Values.Count -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    $middle = [int][Math]::Floor($sorted.Count / 2)
    if ($sorted.Count % 2 -eq 1) { return [Math]::Round($sorted[$middle], 1) }
    return [Math]::Round(($sorted[$middle - 1] + $sorted[$middle]) / 2, 1)
}

function Get-Percentile {
    param([System.Collections.Generic.List[double]]$Values, [double]$Percentile)
    if ($Values.Count -eq 0) { return $null }
    $sorted = @($Values | Sort-Object)
    $index = [int][Math]::Ceiling(($Percentile / 100) * $sorted.Count) - 1
    if ($index -lt 0) { $index = 0 }
    if ($index -ge $sorted.Count) { $index = $sorted.Count - 1 }
    return [Math]::Round($sorted[$index], 1)
}

function ConvertTo-BatchResult {
    param($Batch)
    return [ordered]@{
        count       = $Batch.Samples.Count
        samplesMs   = @($Batch.Samples | ForEach-Object { [Math]::Round($_, 1) })
        medianMs    = Get-Median $Batch.Samples
        minMs       = if ($Batch.Samples.Count) { ($Batch.Samples | Measure-Object -Minimum).Minimum } else { $null }
        maxMs       = if ($Batch.Samples.Count) { ($Batch.Samples | Measure-Object -Maximum).Maximum } else { $null }
        p95Ms       = Get-Percentile -Values $Batch.Samples -Percentile 95
        inputMedian = Get-Median $Batch.InputSamples
        workingSetMb = if ($Batch.WorkingSets.Count) {
            [Math]::Round((($Batch.WorkingSets | Measure-Object -Average).Average / 1MB), 1)
        }
        else { $null }
        failures    = @($Batch.Failures)
    }
}

$exe = Resolve-Exe -Explicit $ExePath
$running = Get-RunningLp
if ($running.Count -gt 0) {
    throw ("LinqCode is already running (pid {0}). Close it first — the app is single-instance, " +
        "so a second launch exits immediately and the measurement would be meaningless.") -f
        (($running | ForEach-Object { $_.Id }) -join ', ')
}

Write-Host "Cold start baseline" -ForegroundColor Cyan
Write-Host "  executable : $exe"
Write-Host "  runs       : $Runs (+$Warmup warmup)"
Write-Host "  runtime    : $ModulesRuntime"
Write-Host ""

$primary = Measure-Batch -Exe $exe -Total $Runs -WarmupCount $Warmup -TimeoutSeconds $TimeoutSeconds -RuntimeMode $ModulesRuntime
$primaryResult = ConvertTo-BatchResult -Batch $primary

$comparison = $null
if ($ModulesRuntime -ne 'legacy') {
    Write-Host "Same runs with LINQCODE_MODULES_RUNTIME=legacy (isolates kernel startup cost)..." -ForegroundColor Cyan
    $legacy = Measure-Batch -Exe $exe -Total $Runs -WarmupCount $Warmup -TimeoutSeconds $TimeoutSeconds -RuntimeMode 'legacy'
    $comparison = [ordered]@{
        mode   = 'legacy'
        result = ConvertTo-BatchResult -Batch $legacy
        deltaMs = if ($null -ne $primaryResult.medianMs -and $null -ne (Get-Median $legacy.Samples)) {
            [Math]::Round($primaryResult.medianMs - (Get-Median $legacy.Samples), 1)
        }
        else { $null }
    }
}

$gate = $null
if ($Baseline) {
    if (-not (Test-Path $Baseline)) { throw "Baseline not found: $Baseline" }
    $previous = Get-Content $Baseline -Raw | ConvertFrom-Json
    $previousMedian = $previous.coldStart.medianMs
    if ($null -eq $previousMedian) {
        $previousMedian = $previous.medianMs
    }

    if ($null -eq $previousMedian) {
        throw "Baseline has no medianMs: $Baseline"
    }

    $limit = [Math]::Round([double]$previousMedian * 1.05, 1)
    $current = $primaryResult.medianMs
    $passed = ($null -ne $current) -and ($current -le $limit)
    $gate = [ordered]@{
        baselinePath   = (Resolve-Path $Baseline).Path
        baselineMedian = [double]$previousMedian
        limitMs        = $limit
        currentMedian  = $current
        deltaPercent   = if ($null -ne $current) {
            [Math]::Round((($current - [double]$previousMedian) / [double]$previousMedian) * 100, 1)
        }
        else { $null }
        passed         = $passed
    }
}

$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$report = [ordered]@{
    kind        = 'cold-start'
    generatedAt = (Get-Date).ToUniversalTime().ToString('o')
    executable  = $exe
    runtime     = $ModulesRuntime
    warmup      = $Warmup
    coldStart   = $primaryResult
    legacy      = $comparison
    gate        = $gate
}

$baselineDir = Join-Path $artifacts 'baseline'
New-Item -ItemType Directory -Path $baselineDir -Force | Out-Null
$target = if ($OutputPath) { $OutputPath } else { Join-Path $baselineDir "cold-start-$stamp.json" }
$report | ConvertTo-Json -Depth 8 | Set-Content -Path $target -Encoding utf8
$latest = Join-Path $baselineDir 'cold-start-latest.json'
if (-not $NoLatest) {
    # -NoLatest 用于"只跑门禁比对"的复测，避免把正式基线覆盖成小样本。
    $report | ConvertTo-Json -Depth 8 | Set-Content -Path $latest -Encoding utf8
}

$report | ConvertTo-Json -Depth 8

Write-Host ""
Write-Host "  median : $($primaryResult.medianMs) ms   p95: $($primaryResult.p95Ms) ms   min/max: $($primaryResult.minMs)/$($primaryResult.maxMs) ms"
if ($comparison) {
    Write-Host "  legacy : $($comparison.result.medianMs) ms (kernel cost $($comparison.deltaMs) ms)"
}
Write-Host "  written: $target"
Write-Host "  latest : $latest"

if ($primaryResult.count -eq 0) {
    Write-Host "No successful run; nothing to compare." -ForegroundColor Red
    exit 2
}

if ($gate) {
    if ($gate.passed) {
        Write-Host "MOD-10 gate: PASS ($($gate.currentMedian) ms <= $($gate.limitMs) ms)" -ForegroundColor Green
    }
    else {
        Write-Host "MOD-10 gate: FAIL ($($gate.currentMedian) ms > $($gate.limitMs) ms)" -ForegroundColor Red
        exit 1
    }
}

exit 0
