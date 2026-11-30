<#
.SYNOPSIS
One command for the whole release: publish both front ends, gate them, and write the
release manifest.

.DESCRIPTION
There were two independent packaging scripts and no single entry point, so "release"
meant "remember to run both, then eyeball two different report files". This script is
that entry point:

  * runs package-release.ps1 (WPF) and/or package-arc.ps1 (Avalonia),
  * collects their per-app descriptors (artifacts/release/<app>-<rid>.json),
  * makes sure the shared sample-library zip exists,
  * writes artifacts/release/RELEASE-<version>-<rid>.json and a readable .md summary
    with sizes, file counts, gate status and SHA-256 of every artifact.

Exit code is non-zero if any front end fails a gate, so CI can use it directly.

.PARAMETER App
all (default), wpf or arc. For a non-Windows -Runtime, 'all' silently means Avalonia only
(WPF is Windows-only); -App wpf with such a RID is an error instead of a pretend release.

.PARAMETER Runtime
Target RID (default win-x64): win-x64 / linux-x64 / linux-arm64 / osx-arm64.
A package must be released on its own platform: the functional smoke gate runs the payload
itself, so cross-building here produces a static-gate-only result that this script refuses
to call a release.

.PARAMETER IncludeSampleLibrary
Also embed the converted sample library in the WPF package (full mode). The library is
always shipped as a separate zip; this only affects whether it is baked into the payload.

.PARAMETER Channel
Update channel for both manifests (stable / beta). Each front end gets its own manifest
(manifest-wpf-<channel>.json / manifest-arc-<channel>.json) so they never overwrite each other.

.PARAMETER UpdateBaseUrl
Hosting root of the portable zips; the manifest URL becomes `<base>/<channel>/<zip name>`.
The default is a reserved `.invalid` host: the release must pass -UpdateBaseUrl explicitly
before it can point at a real download location.

.PARAMETER MinVersion
Lowest version allowed to keep running (empty = no forced upgrade).

.PARAMETER Notes
Release note written into the manifests.

.NOTE
There is deliberately no -SkipSmoke here. The Arc functional gate ("native instructions > 0")
is what stops a package from getting smaller by losing a feature, so the release entry point
refuses to skip it; call package-arc.ps1 directly if you only want the static checks.

Self-contained is not offered here on purpose: it multiplies the payload by ~2x and is only
needed as an offline fallback, so it stays an explicit choice:
`pwsh scripts/package-arc.ps1 -SelfContained`.
#>
[CmdletBinding()]
param(
    [ValidateSet('all', 'wpf', 'arc')]
    [string]$App = 'all',
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$Version,
    [ValidateSet('stable', 'beta')][string]$Channel = 'stable',
    [string]$UpdateBaseUrl = 'https://updates.example.invalid/lp',
    [string]$GitHubRepo,
    [string]$MinVersion,
    [string]$Notes = '',
    [switch]$IncludeSampleLibrary
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release-common.ps1')

$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$Version = Resolve-LpVersion -RepoRoot $repoRoot -Version $Version

$descriptors = [System.Collections.Generic.List[object]]::new()
$failures = [System.Collections.Generic.List[string]]::new()
$missingFrontends = [System.Collections.Generic.List[string]]::new()

function Invoke-Frontend {
    param(
        [Parameter(Mandatory)][string]$Label,
        [Parameter(Mandatory)][string]$Script,
        [Parameter(Mandatory)][string]$DescriptorPath,
        [hashtable]$Parameters
    )

    Write-Host ''
    Write-Host "=== $Label ===" -ForegroundColor Cyan

    # 先删旧描述符：脚本可能在写描述符之前就失败（发布目录清理失败、publish 退出码非 0），
    # 那样描述符还是上一次的 passed —— 摘要会显示「✅ 通过」，而本次其实什么都没做。
    if (Test-Path $DescriptorPath) { Remove-Item $DescriptorPath -Force }

    try {
        & (Join-Path $PSScriptRoot $Script) @Parameters
    }
    catch {
        # 打包脚本内部已经写过完整报告；这里只留一行摘要，避免把整份错误清单刷两遍。
        $failures.Add("$Label : $($_.Exception.Message)")
    }

    # 失败路径也会写描述符（status=failed + errors），所以总是尝试读。
    if (Test-Path $DescriptorPath) {
        $descriptors.Add((Get-Content $DescriptorPath -Raw | ConvertFrom-Json))
    }
    else {
        $missingFrontends.Add($Label)
    }
}

$baseParameters = @{
    Configuration = $Configuration
    Runtime       = $Runtime
    Version       = $Version
    Channel       = $Channel
    UpdateBaseUrl = $UpdateBaseUrl
    Notes         = $Notes
}
if ($GitHubRepo) { $baseParameters['GitHubRepo'] = $GitHubRepo }
if ($MinVersion) { $baseParameters['MinVersion'] = $MinVersion }

# WPF 只有 Windows 目标：LinqCode.App 是 net10.0-windows + WPF 专用 API。
# 非 win RID 时跳过它而不是让它失败——但显式 -App wpf 要报错，别让人以为发了 WPF 包。
$isWindowsRuntime = $Runtime.StartsWith('win', [System.StringComparison]::OrdinalIgnoreCase)
if ($App -in 'all', 'wpf') {
    if (-not $isWindowsRuntime) {
        if ($App -eq 'wpf') {
            throw "The WPF front end only publishes Windows payloads; use -App arc for $Runtime."
        }
        Write-Host "Skipping WPF front end: $Runtime is not a Windows RID (Avalonia only)." -ForegroundColor Yellow
    }
    else {
        $wpfParameters = $baseParameters.Clone()
        if ($IncludeSampleLibrary) { $wpfParameters['IncludeSampleLibrary'] = $true }
        Invoke-Frontend -Label 'WPF front end (LinqCode.App)' -Script 'package-release.ps1' `
            -DescriptorPath (Join-Path $artifactsRoot "release\LinqCode.App-$Runtime.json") `
            -Parameters $wpfParameters
    }
}

if ($App -in 'all', 'arc') {
    Invoke-Frontend -Label 'Avalonia front end (LinqCode.Arc)' -Script 'package-arc.ps1' `
        -DescriptorPath (Join-Path $artifactsRoot "release\LinqCode.Arc-$Runtime.json") `
        -Parameters $baseParameters.Clone()
}

# 示例库是共享产物（两个前端读同一个 samples/），谁先跑谁产出；缺了就补一份。
$sampleZipPath = Join-Path $artifactsRoot "portable\LinqCode-$Version-sample-library.zip"
$sampleLibrary = $null
if (Test-Path $sampleZipPath) {
    $sampleLibrary = [pscustomobject]@{
        Kind   = 'sample-library-zip'
        Path   = $sampleZipPath
        Bytes  = (Get-Item $sampleZipPath).Length
        Sha256 = Get-FileSha256 $sampleZipPath
    }
}
else {
    $sampleLibrary = New-SampleLibraryZip -RepoRoot $repoRoot -Version $Version -OutRoot (Join-Path $artifactsRoot 'portable')
}

# 每个描述符自带 status；任何一处 failed，或脚本本身抛过异常，整体即失败。
# smokeChecked=false 说明包是用 -SkipSmoke 产出的，静态门禁全绿也不能算发布。
# 交叉打包（宿主 RID ≠ 目标 RID）同样落在这里：目标平台的包没在本机跑过功能冒烟，
# 静态门禁再绿也只是「看着对」。正式发布请在目标平台执行（Linux/macOS 上跑同一条命令）。
foreach ($descriptor in $descriptors) {
    if ($descriptor.PSObject.Properties['smokeChecked'] -and -not $descriptor.smokeChecked) {
        $hostRuntime = if ($descriptor.PSObject.Properties['hostRuntime']) { $descriptor.hostRuntime } else { 'unknown' }
        $failures.Add("$($descriptor.app) : functional smoke never ran (built on $hostRuntime for $($descriptor.runtime)); publish this RID on its own platform.")
    }
}
$failedApps = @($descriptors | Where-Object { $_.status -ne 'passed' })
if ($missingFrontends.Count -gt 0) {
    foreach ($label in $missingFrontends) {
        $failures.Add("$label : no descriptor was produced, the front end failed before packaging.")
    }
}

$status = if ($failures.Count -eq 0 -and $failedApps.Count -eq 0) { 'passed' } else { 'failed' }

$generatedAt = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
$releaseDir = Join-Path $artifactsRoot 'release'
$manifestPath = Join-Path $releaseDir "RELEASE-$Version-$Runtime.json"
$summaryPath = Join-Path $releaseDir "RELEASE-$Version-$Runtime.md"

# 更新清单也要进总清单：发布后要往托管位置传的就是这几个文件。
$updateManifests = @($descriptors | Where-Object { $_.PSObject.Properties['updateManifest'] -and $_.updateManifest } |
    ForEach-Object {
        [pscustomobject]@{
            app     = $_.app
            channel = $_.channel
            path    = $_.updateManifest
            sha256  = Get-FileSha256 $_.updateManifest
        }
    })

$manifest = [ordered]@{
    product         = 'LinqCode'
    version         = $Version
    runtime         = $Runtime
    configuration   = $Configuration
    channel         = $Channel
    status          = $status
    generatedAt     = $generatedAt
    apps            = @($descriptors)
    sampleLibrary   = $sampleLibrary
    updateManifests = $updateManifests
    failures        = @($failures)
}
Write-ReleaseDescriptor -Path $manifestPath -Descriptor $manifest

# 人读的摘要：一张表看完两个前端的体积/文件数/门禁，产物按类型列路径与哈希。
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add("# LinqCode $Version ($Runtime)")
$lines.Add('')
$lines.Add("生成时间：$generatedAt")
$lines.Add('')
$lines.Add("更新通道：$Channel")
$lines.Add('')
$lines.Add('| 前端 | 形态 | 体积 | 文件数 | 门禁 | 发布目录 |')
$lines.Add('|---|---|---|---|---|---|')
foreach ($descriptor in $descriptors) {
    $shape = if ($descriptor.selfContained) { 'self-contained' } else { 'framework-dependent' }
    # Arc 的描述符里 mode 在框架依赖时与 shape 同义，别在表里写成「framework-dependent / framework-dependent」。
    if ($descriptor.PSObject.Properties['mode'] -and $descriptor.mode -and $descriptor.mode -ne $shape) {
        $shape += " / $($descriptor.mode)"
    }
    $gate = if ($descriptor.status -eq 'passed') { '✅ 通过' } else { '❌ 未通过' }
    $lines.Add("| $($descriptor.frontend)（$($descriptor.app)） | $shape | $($descriptor.sizeMb) MB | $($descriptor.files) | $gate | ``$($descriptor.publishDir)`` |")
}
# 一个前端在写描述符前就失败时，表格里必须有一行「未产出」：空着会被读成「本次只发了一个前端」。
foreach ($label in $missingFrontends) {
    $lines.Add("| $label | — | — | — | ❌ 未产出 | — |")
}
$lines.Add('')
$lines.Add('## 产物')
$lines.Add('')
$lines.Add('| 类型 | 路径 | 大小 | SHA-256 |')
$lines.Add('|---|---|---|---|')

# 示例库 zip 会同时出现在 WPF 描述符与顶层条目里，按路径去重，别在摘要里列两遍。
$seenPaths = @{}
$allArtifacts = @($descriptors | ForEach-Object { $_.artifacts }) + @($sampleLibrary)
foreach ($item in $allArtifacts) {
    if (-not $item) { continue }
    $key = $item.Path.ToLowerInvariant()
    if ($seenPaths.ContainsKey($key)) { continue }
    $seenPaths[$key] = $true

    $size = ''
    if ($item.PSObject.Properties['Bytes']) {
        $size = '{0:N2} MB' -f ($item.Bytes / 1MB)
    }
    elseif (Test-Path -LiteralPath $item.Path -PathType Container) {
        $size = "$($item.Files) 个文件"
    }
    elseif (Test-Path -LiteralPath $item.Path) {
        $size = '{0:N2} MB' -f ((Get-Item -LiteralPath $item.Path).Length / 1MB)
    }

    $hash = if ($item.PSObject.Properties['Sha256']) { "``$($item.Sha256)``" } else { '' }
    $lines.Add("| $($item.Kind) | ``$($item.Path)`` | $size | $hash |")
}

# 要上传到托管位置的清单单独列一段：发布后照这张表传，别漏传或传错通道。
if ($updateManifests.Count -gt 0) {
    $lines.Add('')
    $lines.Add('## 更新清单（需上传到托管位置）')
    $lines.Add('')
    $lines.Add('| 前端 | 通道 | 文件 | SHA-256 |')
    $lines.Add('|---|---|---|---|')
    foreach ($entry in $updateManifests) {
        $lines.Add("| $($entry.app) | $($entry.channel) | ``$($entry.path)`` | ``$($entry.sha256)`` |")
    }
}

if ($failures.Count -gt 0) {
    $lines.Add('')
    $lines.Add('## 失败项')
    $lines.Add('')
    foreach ($failure in $failures) { $lines.Add("- $failure") }
}foreach ($descriptor in $failedApps) {
    $lines.Add('')
    $lines.Add("## $($descriptor.app) 门禁错误")
    $lines.Add('')
    foreach ($errorItem in $descriptor.errors) { $lines.Add("- $errorItem") }
}

New-Item $releaseDir -ItemType Directory -Force | Out-Null
$lines | Set-Content $summaryPath -Encoding UTF8

Write-Host ''
Write-Host "Release manifest: $manifestPath" -ForegroundColor Cyan
Write-Host "Release summary:  $summaryPath" -ForegroundColor Cyan

if ($status -ne 'passed') {
    foreach ($failure in $failures) { Write-Host "ERROR: $failure" -ForegroundColor Red }
    foreach ($descriptor in $failedApps) {
        foreach ($errorItem in $descriptor.errors) {
            Write-Host "ERROR: $($descriptor.app): $errorItem" -ForegroundColor Red
        }
    }
    throw "Release failed. See $summaryPath"
}

Write-Host "PASSED: $($descriptors.Count) front end(s) released as $Version ($Runtime)." -ForegroundColor Green
