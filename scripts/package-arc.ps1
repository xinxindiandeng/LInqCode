<#
.SYNOPSIS
Publishes the Avalonia front end (LinqCode.Arc), gates it, and produces the release artifacts.

.DESCRIPTION
The WPF front end has package-release.ps1; the Avalonia one had nothing, and two real
defects slipped through as a result:
  * 100 MB of native PDBs (SkiaSharp/HarfBuzzSharp) shipped inside the package;
  * LinqCode.Host.exe never reached the publish folder, so the native disassembly column was
    always blank in released builds.

This script is the gate that would have caught both, and it now also produces the same
release outputs as the WPF pipeline (portable zip, symbols, NOTICE, SBOM, SHA-256), so
"release" means the same thing for both front ends:

  static gates
  * no *.pdb / *.xml anywhere in the payload
  * payload is not larger than -MaxMegabytes (default 90) nor more files than -MaxFiles (160)
  * LinqCode.Arc.exe and LinqCode.Host.exe are both present (the host is what the inspection page spawns)
  * the debug adapter netcoredbg/<rid> is present (win-x64 / linux-x64 / linux-arm64 / osx-arm64;
    upstream ships no osx-x64 build, so that package honestly ships without one)

  unix gates (runtime is linux-*/osx-*)
  * the artifact is a .tar.gz with 0755 on apphost, inspection host and netcoredbg;
    zip cannot carry Unix modes, and a 0644 apphost fails with "Permission denied"

  functional gate
  * `<exe> --smoke` exits 0, reports a non-zero native instruction count, and never says
    "找不到检查宿主" -- only when the build host itself can execute -Runtime (same RID);
    cross-publishing falls back to the static gates and says so in the report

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
    [string]$GitHubRepo,
    [string]$MinVersion,
    [string]$Notes = '',
    [switch]$SelfContained,
    [switch]$SkipPublish,
    [switch]$SkipSmoke
)

# 体积口径按形态分开：自包含自带运行时，拿框架依赖的上限去卡它没有意义。
# 框架依赖的 100 MB / 170 文件已含随包调试器 netcoredbg（约 8.4 MB / 8 文件）；
# 不含它时实测 85.9 MB / 154 文件。上限不能再往回压，否则调试功能会被体积门禁逼掉。
#
# Linux/macOS 另外放宽 10 MB / 10 文件：SkiaSharp 与 HarfBuzzSharp 的 macOS 原生库是
# universal 二进制（libSkiaSharp.dylib 15.2 MB vs Linux .so 11.2 MB），不是我们的代码变胖。
# 实测框架依赖：linux-x64 90.7 MB / 160 文件，osx-arm64 96.5 MB / 161 文件。
$isWindowsRuntime = $Runtime.StartsWith('win', [System.StringComparison]::OrdinalIgnoreCase)
if ($MaxMegabytes -le 0) {
    $MaxMegabytes = if ($SelfContained) { if ($isWindowsRuntime) { 210 } else { 225 } } else { if ($isWindowsRuntime) { 100 } else { 110 } }
}
if ($MaxFiles -le 0) {
    $MaxFiles = if ($SelfContained) { if ($isWindowsRuntime) { 400 } else { 420 } } else { if ($isWindowsRuntime) { 170 } else { 180 } }
}

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release-common.ps1')

$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$Version = Resolve-LpVersion -RepoRoot $repoRoot -Version $Version

if (-not $PublishDir) {
    # 两种形态各有自己的 pivot：自包含包和框架依赖包不能落在同一目录，否则后一次发布会覆盖前一次。
    $pivot = if ($SelfContained) { "release_${Runtime}_selfcontained" } else { "release_$Runtime" }
    $PublishDir = Join-Path $artifactsRoot "publish\LinqCode.Arc\$pivot"
}
$PublishDir = [System.IO.Path]::GetFullPath($PublishDir)

$errors = [System.Collections.Generic.List[string]]::new()
$deliverables = [System.Collections.Generic.List[object]]::new()

# 主机自身能不能跑目标平台的包：能跑就对**同一个** RID 跑功能冒烟（Linux 上打 Linux 包、
# macOS 上打 macOS 包都算），跨平台交叉打包才降级成静态门禁。
$hostRuntime = [System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier
$hostIsWindows = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT
$canRunHere = $hostRuntime -eq $Runtime

if (-not $SkipPublish) {
    if (Test-Path $PublishDir) { Remove-Item $PublishDir -Recurse -Force }
    $selfContainedValue = if ($SelfContained) { 'true' } else { 'false' }
    Write-Host "Publishing LinqCode.Arc $Version ($Configuration, $Runtime, self-contained=$selfContainedValue)..." -ForegroundColor Cyan

    # 检查宿主跟随 Arc 的 RID 构建（见 LinqCode.Arc.csproj）。宿主的资产文件必须先带上
    # 目标 RID，否则子构建报 NETSDK1004/NETSDK1047。跨平台发布与自包含一样都要还原。
    $restoreArgs = @((Join-Path $repoRoot 'src\LinqCode.Host\LinqCode.Host.csproj'), '-r', $Runtime)
    if ($SelfContained) { $restoreArgs += '-p:SelfContained=true' }
    & dotnet restore @restoreArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet restore (LinqCode.Host, $Runtime) failed with exit code $LASTEXITCODE." }

    & dotnet publish (Join-Path $repoRoot 'src\LinqCode.Arc\LinqCode.Arc.csproj') `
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

# 非 Windows 的 apphost 没有 .exe；把名字写死会让 linux/osx 包永远缺主程序。
$exeName = if ($isWindowsRuntime) { 'LinqCode.Arc.exe' } else { 'LinqCode.Arc' }
$hostName = if ($isWindowsRuntime) { 'LinqCode.Host.exe' } else { 'LinqCode.Host' }

# 调试适配器按目标 RID 随包：上游 3.2.0-1092 只有这四个构建。
# osx-x64（Intel Mac）没有官方产物，那个包如实不含适配器——塞一份 arm64 进去只会在启动时报架构错误。
$adapterSupported = $Runtime -in @('win-x64', 'linux-x64', 'linux-arm64', 'osx-arm64')
$adapterName = if ($isWindowsRuntime) { 'netcoredbg.exe' } else { 'netcoredbg' }
$adapterRelative = "netcoredbg/$adapterName"

# 在 Unix 上补一次执行位：交叉发布（Windows 上打 Linux 包）时源文件根本没有 x 位，
# 归档虽然按白名单写 0755，但 -SkipPublish 验证已有目录时同样需要对得上。
if (-not $hostIsWindows) {
    foreach ($relative in @($exeName, $hostName, $adapterRelative)) {
        $path = Join-Path $PublishDir $relative
        if (Test-Path $path) { & chmod 755 $path }
    }
}

# 静态检查：符号与文档不该出现在用户包里（SkiaSharp/HarfBuzzSharp 的原生 pdb 是最大单项）。
Add-SymbolFindings -Files $files -Errors $errors

# 关键运行期文件：主程序 + 检查宿主（缺失时原生反汇编栏必然空白）+ 调试适配器。
$required = @($exeName, 'LinqCode.Arc.dll', $hostName, 'LinqCode.Host.dll')
if ($adapterSupported) { $required += $adapterRelative }
foreach ($requiredFile in $required) {
    if (-not (Test-Path (Join-Path $PublishDir $requiredFile))) {
        $errors.Add("Runtime payload missing: $requiredFile")
    }
}

if ($metrics.SizeMb -gt $MaxMegabytes) { $errors.Add("Payload is $($metrics.SizeMb) MB (limit $MaxMegabytes MB).") }
if ($metrics.FileCount -gt $MaxFiles) { $errors.Add("Payload has $($metrics.FileCount) files (limit $MaxFiles).") }

# 功能门禁：体积缩小不能靠丢功能换来。跑一次发布态的冒烟。
# 静态检查已经红的时候不再跑：缺文件的包跑冒烟只会多一条误导性的失败。
$smokePath = Join-Path $artifactsRoot "smoke\arc-$Runtime-smoke.txt"
if (-not $SkipSmoke -and -not $canRunHere) {
    # 交叉打包（Windows 上打 linux/osx 包）无法执行目标平台的 apphost：如实说明是静态门禁，
    # 而不是把「没跑冒烟」伪装成「冒烟通过」。正式发布应在目标平台各跑一遍。
    Write-Host "Skipping smoke: $Runtime payload cannot run on this $hostRuntime host (static gates only)." -ForegroundColor Yellow
}
if (-not $SkipSmoke -and $canRunHere -and $errors.Count -eq 0) {
    New-Item (Split-Path -Parent $smokePath) -ItemType Directory -Force | Out-Null
    if (Test-Path $smokePath) { Remove-Item $smokePath -Force }

    $process = Start-Process -FilePath (Join-Path $PublishDir $exeName) `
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
            $errors.Add("Native inspection host is not reachable from the published payload ($hostName).")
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
# 更新清单按「前端」一份，指向 Windows 的更新包；跨平台包不参与自动更新，避免清单被别的 RID 覆盖。
$shipsManifest = -not $SelfContained -and $Runtime -eq 'win-x64'
# Windows 出 zip（资源管理器双击可用），Linux/macOS 出 tar.gz：只有 tar 能可靠表达执行位。
$archiveExtension = if ($isWindowsRuntime) { '.zip' } else { '.tar.gz' }
$archiveSuffix = if ($SelfContained) { "-$Runtime-selfcontained" } else { "-$Runtime" }
$zipName = "LinqCode.Arc-$Version$archiveSuffix$archiveExtension"

# Unix 包里必须带执行位的文件：apphost、检查宿主、调试适配器。
$archiveExecutables = @($exeName, $hostName)
if ($adapterSupported) { $archiveExecutables += $adapterRelative }

if ($errors.Count -eq 0) {
    $archivePath = Join-Path $artifactsRoot "portable\$zipName"
    if ($isWindowsRuntime) {
        $zip = New-PortableZip -SourceDir $PublishDir -ZipPath $archivePath
    }
    else {
        $zip = New-PortableTarGz -SourceDir $PublishDir -ArchivePath $archivePath -Executables $archiveExecutables
        # 归档里的执行位是 Unix 包唯一「产物存在也证明不了」的东西：解压出来是 0644 就等于报废。
        Test-UnixArchiveModes -ArchivePath $zip.Path -Required $archiveExecutables -Errors $errors
    }

    if ($shipsManifest) {
        # 清单的 sha256 必须对应刚打好的 zip：先打包再签，顺序不能反。
        # 文件名带前端前缀：两个前端同通道各有一份清单，共用一个名字会互相覆盖。
        $manifestPath = Join-Path $artifactsRoot "update\manifest-arc-$Channel.json"
        $updateManifest = New-UpdateManifest -Version $Version -Channel $Channel `
            -PackagePath $zip.Path -UpdateBaseUrl $UpdateBaseUrl -GitHubRepo $GitHubRepo `
            -PrivateKeyPem $updateKeys.PrivateKeyPem `
            -OutFile $manifestPath -Notes $Notes -MinVersion $MinVersion

        # 清单门禁：用**发布产物自己的** --update-check 验一遍，并证明篡改后会红。
        $updateFindings = Test-UpdateManifestGate -ExePath (Join-Path $PublishDir $exeName) `
            -ManifestPath $updateManifest.Path -PackagePath $zip.Path -PublicKeyPath $publicKeyPath `
            -CurrentVersion $Version -Channel $Channel -WorkDir (Join-Path $artifactsRoot "smoke\update-$Runtime")
        foreach ($finding in $updateFindings) { $errors.Add($finding) }
    }

    if ($errors.Count -gt 0) {
        # 清单或包不可信：都删掉，别留下一个能冒充发布包的归档。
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
        -OutDir (Join-Path $artifactsRoot "symbols\$Version\LinqCode.Arc$variant")
    if ($symbols) { $deliverables.Add($symbols) }

    New-Item (Split-Path -Parent $noticePath) -ItemType Directory -Force | Out-Null
    Write-NoticeFile -Path $noticePath -Product 'LinqCode (Avalonia front end)' -Version $Version `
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
LinqCode-<version>-sample-library.zip; extract it next to LinqCode.Arc.exe to enable it.
'@
    $deliverables.Add([pscustomobject]@{ Kind = 'notice'; Path = $noticePath })

    $sbomCount = Write-SpdxSbom -Version $Version -Name 'LinqCode.Arc' -OutFile $sbomPath `
        -AssetsPath (Resolve-ProjectAssets -RepoRoot $repoRoot -Project 'LinqCode.Arc')
    $deliverables.Add([pscustomobject]@{ Kind = 'sbom'; Path = $sbomPath; Packages = $sbomCount })
}

$mode = if ($SelfContained) { 'self-contained' } else { 'framework-dependent' }
$report = @(
    "LinqCode.Arc $Version $Runtime ($Configuration, $mode)",
    "Publish: $PublishDir",
    "Size: $($metrics.SizeMb) MB",
    "Files: $($metrics.FileCount)",
    "Channel: $Channel",
    "Adapter: $(if ($adapterSupported) { $adapterRelative } else { "none (upstream has no $Runtime build)" })",
    # 冒烟没跑就不能在报告里写「smoke native > 0」：一条没执行的门禁说自己绿了，比不写更糟。
    "Gates: size <= $MaxMegabytes MB, files <= $MaxFiles, no PDB/XML, host present$(if ($adapterSupported) { ', debug adapter present' } else { '' })$(if ($isWindowsRuntime) { '' } else { ', unix exec bits in archive' })$(if ($SkipSmoke) { ', static-only (smoke skipped)' } elseif ($canRunHere) { ', smoke native > 0' } else { ', static-only (payload cannot run on this host)' })$(if ($shipsManifest) { ', update manifest verified' })"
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
Write-ReleaseDescriptor -Path (Join-Path $artifactsRoot "release\LinqCode.Arc-$Runtime$variant.json") -Descriptor ([ordered]@{
        app            = 'LinqCode.Arc'
        frontend       = 'Avalonia'
        product        = 'LinqCode'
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
        adapter        = $(if ($adapterSupported) { $adapterRelative } else { $null })
        archive        = $archiveExtension
        hostRuntime    = $hostRuntime
        sizeMb         = $metrics.SizeMb
        files          = $metrics.FileCount
        limits         = [ordered]@{ megabytes = $MaxMegabytes; files = $MaxFiles }
        smokeChecked   = ($canRunHere -and -not $SkipSmoke)
        status         = $(if ($errors.Count -eq 0) { 'passed' } else { 'failed' })
        artifacts      = @($deliverables)
        errors         = @($errors)
        report         = $reportPath
        generatedAt    = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
    })

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "ERROR: $_" -ForegroundColor Red }
    $errors | Add-Content $reportPath -Encoding UTF8
    throw "LinqCode.Arc publish verification failed: $($errors.Count) gate(s). Report: $reportPath"
}

$report | ForEach-Object { Write-Host $_ }
if ($SkipSmoke) {
    # 只跑了静态检查就别说「function gates」，否则 CI 的绿会被当成发布门槛已过。
    Write-Host 'PASSED: static gates are green (smoke skipped -- not a release-ready package).' -ForegroundColor Yellow
}
else {
    Write-Host 'PASSED: size and function gates are green.' -ForegroundColor Green
}
