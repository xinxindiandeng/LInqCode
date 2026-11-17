<#
.SYNOPSIS
Publishes the Avalonia front end (Lp.Arc), gates it, and produces the release artifacts.

.DESCRIPTION
The WPF front end has package-release.ps1; the Avalonia one had nothing, and two real
defects slipped through as a result:
  * 100 MB of native PDBs (SkiaSharp/HarfBuzzSharp) shipped inside the package;
  * Lp.Host.exe never reached the publish folder, so the native disassembly column was
    always blank in released builds.

This script is the gate that would have caught both, and it now also produces the same
release outputs as the WPF pipeline (portable zip, symbols, NOTICE, SBOM, SHA-256), so
"release" means the same thing for both front ends:

  static gates
  * no *.pdb / *.xml anywhere in the payload
  * payload is not larger than -MaxMegabytes (default 90) nor more files than -MaxFiles (160)
  * Lp.Arc.exe and Lp.Host.exe are both present (the host is what the inspection page spawns)

  functional gate
  * `<exe> --smoke` exits 0, reports a non-zero native instruction count, and never says
    "找不到检查宿主"

The smoke check is the important one: a package can get smaller by losing a feature, and
that is exactly what happened before. Size and function are gated together on purpose.

Packaging runs only after every gate is green -- a failed build must not leave a zip that
someone could mistake for a release.

.PARAMETER SkipPublish
Verify an already published folder (-PublishDir) instead of building one. Useful in CI when
the payload comes from a previous stage, and for proving the gate can actually fail.

.PARAMETER SkipSmoke
Only run the static checks. Refuse to call this in a release: the whole point is the smoke.

.PARAMETER Channel
Update channel written into the manifest (stable / beta).

.PARAMETER UpdateBaseUrl
Where the portable zip will be hosted. The manifest URL is `<base>/<channel>/<zip name>`.
The default is a reserved `.invalid` host on purpose: a placeholder must not look reachable.

.PARAMETER MinVersion
Lowest version the client may keep running. Empty means "no forced upgrade".

.PARAMETER Notes
One-line release note written into the manifest.

.PARAMETER SelfContained
Ship the .NET runtime inside the package (offline fallback). The inspection host is
rebuilt for the same RID so the native disassembly column keeps working; the size
limits switch to the self-contained baseline automatically.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$Version,
    [string]$PublishDir,
    [int]$MaxMegabytes = 0,
    [int]$MaxFiles = 0,
    [ValidateSet('stable', 'beta')][string]$Channel = 'stable',
    [string]$UpdateBaseUrl = 'https://updates.example.invalid/lp',
    [string]$MinVersion,
    [string]$Notes = '',
    [switch]$SelfContained,
    [switch]$SkipPublish,
    [switch]$SkipSmoke
)

# 体积口径按形态分开：自包含自带运行时，拿框架依赖的上限去卡它没有意义。
# 框架依赖的 100 MB / 170 文件已含随包调试器 netcoredbg（约 8.6 MB / 7 文件，官方 win64 zip）；
# 不含它时实测 85.9 MB / 154 文件。上限不能再往回压，否则调试功能会被体积门禁逼掉。
if ($MaxMegabytes -le 0) { $MaxMegabytes = if ($SelfContained) { 210 } else { 100 } }
if ($MaxFiles -le 0) { $MaxFiles = if ($SelfContained) { 400 } else { 170 } }

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release-common.ps1')

$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$Version = Resolve-LpVersion -RepoRoot $repoRoot -Version $Version

if (-not $PublishDir) {
    # 两种形态各有自己的 pivot：自包含包和框架依赖包不能落在同一目录，否则后一次发布会覆盖前一次。
    $pivot = if ($SelfContained) { "release_${Runtime}_selfcontained" } else { "release_$Runtime" }
    $PublishDir = Join-Path $artifactsRoot "publish\Lp.Arc\$pivot"
}
$PublishDir = [System.IO.Path]::GetFullPath($PublishDir)

$errors = [System.Collections.Generic.List[string]]::new()
$deliverables = [System.Collections.Generic.List[object]]::new()

if (-not $SkipPublish) {
    if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
    $selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }
    Write-Host "Publishing Lp.Arc $Version ($Configuration, $Runtime, self-contained=$selfContainedValue)..." -ForegroundColor Cyan

    if ($SelfContained) {
        # 自包含发布时 Arc 会让检查宿主跟着走同一 RID，宿主的资产文件必须先带上 RID 目标，
        # 否则子构建报 NETSDK1004（找不到 project.assets.json 里的 win-x64 目标）。
        & dotnet restore (Join-Path $repoRoot 'src\Lp.Host\Lp.Host.csproj') -r $Runtime -p:SelfContained=true
        if ($LASTEXITCODE -ne 0) { throw "dotnet restore (Lp.Host, $Runtime) failed with exit code $LASTEXITCODE." }
    }

    & dotnet publish (Join-Path $repoRoot 'src\Lp.Arc\Lp.Arc.csproj') `
        -c $Configuration -r $Runtime --self-contained $selfContainedValue `
        -p:Version=$Version -p:NuGetAudit=false --nologo -o $PublishDir
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
}

if (-not (Test-Path $PublishDir)) { throw "Publish directory not found: $PublishDir" }

# 更新公钥随包分发：客户端默认从程序目录读 update-public-key.pem，没有它就验不了清单。
# 先写公钥再量体积，否则体积门禁漏掉这个文件。
$updateKeys = Get-UpdateSigningKey -KeysDir (Join-Path $artifactsRoot 'update\keys')
$publicKeyPath = Write-UpdatePublicKey -PublicKeyPem $updateKeys.PublicKeyPem -TargetDirectory $PublishDir

$metrics = Get-PayloadMetrics -Path $PublishDir
$files = $metrics.Files

# 静态检查：符号与文档不该出现在用户包里（SkiaSharp/HarfBuzzSharp 的原生 pdb 是最大单项）。
Add-SymbolFindings -Files $files -Errors $errors

# 关键运行期文件：主程序 + 检查宿主（缺失时原生反汇编栏必然空白）+ 调试适配器（缺失时调试直接失败）。
foreach ($required in 'Lp.Arc.exe', 'Lp.Arc.dll', 'Lp.Host.exe', 'Lp.Host.dll', 'netcoredbg\netcoredbg.exe') {
    if (-not (Test-Path (Join-Path $PublishDir $required))) {
        $errors.Add("Runtime payload missing: $required")
    }
}

if ($metrics.SizeMb -gt $MaxMegabytes) { $errors.Add("Payload is $($metrics.SizeMb) MB (limit $MaxMegabytes MB).") }
if ($metrics.FileCount -gt $MaxFiles) { $errors.Add("Payload has $($metrics.FileCount) files (limit $MaxFiles).") }

# 功能门禁：体积缩小不能靠丢功能换来。跑一次发布态的冒烟。
# 静态检查已经红的时候不再跑：缺文件的包跑冒烟只会多一条误导性的失败。
$smokePath = Join-Path $artifactsRoot "smoke\arc-$Runtime-smoke.txt"
if (-not $SkipSmoke -and $errors.Count -eq 0) {
    New-Item (Split-Path -Parent $smokePath) -ItemType Directory -Force | Out-Null
    if (Test-Path $smokePath) { Remove-Item $smokePath -Force }

    $process = Start-Process -FilePath (Join-Path $PublishDir 'Lp.Arc.exe') `
        -ArgumentList '--smoke', '--out', $smokePath `
        -Wait -PassThru -NoNewWindow
    if ($process.ExitCode -ne 0) {
        $errors.Add("Smoke exited with code $($process.ExitCode); see $smokePath")
    }
    if (-not (Test-Path $smokePath)) {
        $errors.Add("Smoke produced no report at $smokePath")
    }
    else {
        $smoke = Get-Content $smokePath -Raw
        # 宿主缺失/起不来时冒烟会写下这句，实际表现是原生栏 0 条。
        if ($smoke -match '找不到检查宿主') {
            $errors.Add('Native inspection host is not reachable from the published payload (Lp.Host.exe).')
        }
        if ($smoke -notmatch '原生\s+[1-9]\d*\s+条') {
            $errors.Add('Smoke reports no native instructions; the inspection page would be blank.')
        }
        if ($smoke -notmatch '状态：完成') {
            $errors.Add('Smoke reports no completed document; the compile/execute chain is broken.')
        }
    }
}

# 打包：只在全部门禁通过后产出，避免失败产物被当成发布包。
# 自包含的符号/合规/报告也要与框架依赖分开命名，否则后跑的一次会覆盖前一次的结论。
$variant = if ($SelfContained) { '-selfcontained' } else { '' }
$noticePath = Join-Path $artifactsRoot "compliance\NOTICE.arc$variant.txt"
$sbomPath = Join-Path $artifactsRoot "compliance\sbom.arc$variant.spdx.json"

$zip = $null
$updateManifest = $null
# 自包含包是离线兜底，不进更新通道：它不该有自己的清单，否则用户按清单可能下到两倍体积的包。
$shipsManifest = -not $SelfContained
$zipName = if ($SelfContained) { "Lp.Arc-$Version-$Runtime-selfcontained.zip" } else { "Lp.Arc-$Version-$Runtime.zip" }

if ($errors.Count -eq 0) {
    $zip = New-PortableZip -SourceDir $PublishDir `
        -ZipPath (Join-Path $artifactsRoot "portable\$zipName")

    if ($shipsManifest) {
        # 清单的 sha256 必须对应刚打好的 zip：先打包再签，顺序不能反。
        # 文件名带前端前缀：两个前端同通道各有一份清单，共用一个名字会互相覆盖。
        $manifestPath = Join-Path $artifactsRoot "update\manifest-arc-$Channel.json"
        $updateManifest = New-UpdateManifest -Version $Version -Channel $Channel `
            -PackagePath $zip.Path -UpdateBaseUrl $UpdateBaseUrl -PrivateKeyPem $updateKeys.PrivateKeyPem `
            -OutFile $manifestPath -Notes $Notes -MinVersion $MinVersion

        # 清单门禁：用**发布产物自己的** --update-check 验一遍，并证明篡改后会红。
        $updateFindings = Test-UpdateManifestGate -ExePath (Join-Path $PublishDir 'Lp.Arc.exe') `
            -ManifestPath $updateManifest.Path -PackagePath $zip.Path -PublicKeyPath $publicKeyPath `
            -CurrentVersion $Version -Channel $Channel -WorkDir (Join-Path $artifactsRoot "smoke\update-$Runtime")
        foreach ($finding in $updateFindings) { $errors.Add($finding) }
    }

    if ($errors.Count -gt 0) {
        # 清单或包不可信：都删掉，别留下一个能冒充发布包的 zip。
        $toRemove = @($zip.Path)
        if ($updateManifest) { $toRemove += $updateManifest.Path }
        foreach ($path in $toRemove) {
            if ($path -and (Test-Path $path)) { Remove-Item $path -Force }
        }
        $zip = $null
        $updateManifest = $null
    }
}

if ($errors.Count -eq 0) {
    $deliverables.Add($zip)
    if ($updateManifest) { $deliverables.Add($updateManifest) }

    $symbols = New-SymbolBundle -PayloadDir $metrics.Path -RepoRoot $repoRoot -Configuration $Configuration `
        -OutDir (Join-Path $artifactsRoot "symbols\$Version\Lp.Arc$variant")
    if ($symbols) { $deliverables.Add($symbols) }

    New-Item (Split-Path -Parent $noticePath) -ItemType Directory -Force | Out-Null
    Write-NoticeFile -Path $noticePath -Product 'Lp Query Workbench (Avalonia front end)' -Version $Version `
        -Components @(
        '  - Avalonia / Avalonia.Themes.Fluent / Avalonia.Controls.DataGrid - MIT',
        '  - AvaloniaEdit (Avalonia.AvaloniaEdit) - MIT',
        '  - SkiaSharp / HarfBuzzSharp - MIT',
        '  - TKCode.Arc / TextMateSharp - MIT',
        '  - Microsoft.CodeAnalysis (Roslyn) - MIT',
        '  - Microsoft.Extensions.* - MIT',
        '  - xunit (test-only, not shipped) - Apache-2.0'
    ) -Footer @'
Upstream sample exports are NOT part of this package.
The converted sample library (samples/示例库) is distributed separately as
Lp-<version>-sample-library.zip; extract it next to Lp.Arc.exe to enable it.
'@
    $deliverables.Add([pscustomobject]@{ Kind = 'notice'; Path = $noticePath })

    $sbomCount = Write-SpdxSbom -Version $Version -Name 'Lp.Arc' -OutFile $sbomPath `
        -AssetsPath (Resolve-ProjectAssets -RepoRoot $repoRoot -Project 'Lp.Arc')
    $deliverables.Add([pscustomobject]@{ Kind = 'sbom'; Path = $sbomPath; Packages = $sbomCount })
}

$mode = if ($SelfContained) { 'self-contained' } else { 'framework-dependent' }
$report = @(
    "Lp.Arc $Version $Runtime ($Configuration, $mode)",
    "Publish: $PublishDir",
    "Size: $($metrics.SizeMb) MB",
    "Files: $($metrics.FileCount)",
    "Channel: $Channel",
    "Gates: size <= $MaxMegabytes MB, files <= $MaxFiles, no PDB/XML, host present, smoke native > 0$(if ($shipsManifest) { ', update manifest verified' })"
)
foreach ($item in $deliverables) {
    $line = "$($item.Kind): $($item.Path)"
    if ($item.PSObject.Properties['Sha256']) { $line += " (sha256 $($item.Sha256))" }
    if ($item.PSObject.Properties['Files']) { $line += " ($($item.Files) files)" }
    if ($item.PSObject.Properties['Url']) { $line += " (url $($item.Url))" }
    $report += $line
}

$compliance = Join-Path $artifactsRoot 'compliance'
New-Item $compliance -ItemType Directory -Force | Out-Null
$reportPath = Join-Path $compliance "arc$variant-size-report.txt"
$report | Set-Content $reportPath -Encoding UTF8

# 机器可读描述：release.ps1 用它聚合总清单，CI 也可直接读。
# 自包含的描述符单独一份，否则它会顶替 release.ps1 读的框架依赖描述符。
Write-ReleaseDescriptor -Path (Join-Path $artifactsRoot "release\Lp.Arc-$Runtime$variant.json") -Descriptor ([ordered]@{
        app            = 'Lp.Arc'
        frontend       = 'Avalonia'
        product        = 'Lp Query Workbench'
        version        = $Version
        configuration  = $Configuration
        runtime        = $Runtime
        selfContained  = [bool]$SelfContained
        mode           = $mode
        channel        = $Channel
        shipsManifest  = $shipsManifest
        publishDir     = $PublishDir
        publicKeyPath  = $publicKeyPath
        updateManifest = $(if ($updateManifest) { $updateManifest.Path } else { $null })
        sizeMb         = $metrics.SizeMb
        files          = $metrics.FileCount
        limits         = [ordered]@{ megabytes = $MaxMegabytes; files = $MaxFiles }
        smokeChecked   = (-not $SkipSmoke)
        status         = $(if ($errors.Count -eq 0) { 'passed' } else { 'failed' })
        artifacts      = @($deliverables)
        errors         = @($errors)
        report         = $reportPath
        generatedAt    = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
    })

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "ERROR: $_" -ForegroundColor Red }
    $errors | Add-Content $reportPath -Encoding UTF8
    throw "Lp.Arc publish verification failed: $($errors.Count) gate(s). Report: $reportPath"
}

$report | ForEach-Object { Write-Host $_ }
Write-Host 'PASSED: size and function gates are green.' -ForegroundColor Green
