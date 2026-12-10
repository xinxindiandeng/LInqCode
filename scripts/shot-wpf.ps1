<#
.SYNOPSIS
Runs the WPF offscreen gate: builds the WPF front end and renders its real result area to PNG.

.DESCRIPTION
The Avalonia front end has `--shot`; WPF had no equivalent, so a change to the result area
(for example how `Control.Render` writes attributes) could only be checked by opening the UI
by hand. The audit listed "no WPF offscreen gate" as the remaining blind spot; this is it.

How it stays headless:
  * the main window is shown at (-32000, -32000), out of every monitor's work area,
    with ShowInTaskbar=false -- it has a real HWND (ResultsView only initialises its
    WebView2/DataGrid after Loaded) but the user never sees or clicks it;
  * pane pixels come from RenderTargetBitmap, so no screen capture or desktop session
    interaction is involved.

Gates (all three must pass; a PNG file existing proves nothing on its own -- a blank PNG
is still a valid PNG):
  * exit code 0
  * `wpf-shot.log` has exactly one final line `done`
  * the product list: main.png plus one results-<scenario>.png per scenario,
    and every results-<scenario>.json reports a non-empty chunk with the script's needle
    (the Needle check lives in the app itself; a mismatch fails the run, not this script)

WebView2 note: in sessions without a usable GPU the browser process exits on startup. The
result area then degrades to plain text (this was a real defect: the fallback used to be
empty for HTML-only results). The log records `core=crashed` so a text screenshot is never
mistaken for a rendered-HTML one.

.PARAMETER OutDir
Where the PNG/log/json files go. Defaults to artifacts/wpf-shots.

.PARAMETER SkipBuild
Render from whatever is already in artifacts/bin. Use it when the build came from an earlier
stage -- but remember the gate consumes the built exe, not the sources.

.EXAMPLE
pwsh scripts/shot-wpf.ps1
#>
param(
    [string]$OutDir = "artifacts/wpf-shots",
    [switch]$SkipBuild
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

if (-not $SkipBuild) {
    dotnet build "$root/src/LinqCode.App" -v q --nologo
    if ($LASTEXITCODE -ne 0) { throw "LinqCode.App 构建失败。" }
}

$exe = Join-Path $root "artifacts/bin/LinqCode.App/debug/LinqCode.exe"
if (-not (Test-Path $exe)) { throw "找不到 $exe。先构建 LinqCode.App（不要加 -SkipBuild）。" }

$out = Join-Path $root $OutDir
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

# LinqCode.exe 是 WinExe：直接用 & 调用时 PowerShell 不等待进程结束，
# 读到的 $LASTEXITCODE 是上一行 dotnet build 的退出码，日志也还没落盘。
# Start-Process -Wait 才拿得到真实退出码，WorkingDirectory 决定 samples/ 的相对路径。
$process = Start-Process -FilePath $exe `
    -ArgumentList @("--shot", "--out-dir", $out) `
    -WorkingDirectory $root `
    -PassThru -Wait
$code = $process.ExitCode

$log = Join-Path $out "wpf-shot.log"
if (-not (Test-Path $log)) { throw "门禁没有写出 wpf-shot.log（exit=$code）。" }

$lines = Get-Content $log
# 每行前面有时间戳（"01:36:46.983 done"），判据是「末行以 done 结尾」而不是整行等于 done。
if ($lines[-1] -notmatch "\bdone\s*$") {
    throw "wpf-shot.log 末行不是 done：$($lines[-1])"
}

$png = @(Get-ChildItem $out -Filter *.png)
$json = @(Get-ChildItem $out -Filter results-*.json)
if ($png.Count -lt 4) { throw "产物不足：期望 main.png + 3 张结果图，实际 $($png.Count) 张。" }
if ($json.Count -lt 3) { throw "证据不足：期望 3 份 results-*.json，实际 $($json.Count) 份。" }

foreach ($file in $json) {
    $evidence = Get-Content $file.FullName -Raw | ConvertFrom-Json
    if ($evidence.chunks -lt 1) { throw "$($file.Name)：结果块数为 0。" }
}

if ($code -ne 0) { throw "门禁退出码 $code（日志见 $log）。" }

$crashed = $lines | Where-Object { $_ -match "core=crashed" }
if ($crashed) {
    Write-Warning "WebView2 浏览器进程不可用，结果区已降级为纯文本（$($crashed.Count) 个场景）。"
}

Write-Output "WPF 离屏门禁通过：$($png.Count) 张图、$($json.Count) 份证据。日志：$log"
