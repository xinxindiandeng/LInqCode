<#
.SYNOPSIS
Builds the framework-dependent win-x64 package, verifies the size budget and
produces portable zip, symbols, NOTICE and SPDX package inventory.

.DESCRIPTION
Two package shapes share one pipeline:
  * slim (default): app + built-in samples + sample plugin + tools, no 示例库
  * full (-IncludeSampleLibrary): additionally embeds samples/示例库
The converted sample library is always shipped as a separate zip so slim users
can opt in by extracting it next to LinqCode.exe.

The publish output is checked against the release gates:
  * no PDB/XML files
  * no upstream sample archive or notes (samples/示例库导出.zip, 示例整理.md)
  * no stray plugin.json in the package root
  * plugins/<id>/<assembly.dll> + plugin.json present
  * only LinqCode localization satellite kept
  * runtime payload present (LinqCode.Host.exe, WebView2Loader.dll, Roslyn, EF Core,
    SqlClient, decompiler, sample plugin, instruction assistant tool)
  * samples/示例库 present only in full mode
  * slim: size <= 55 MB, files <= 125; full: size <= 56 MB, files <= 480
    (the slim envelope includes the bundled netcoredbg adapter, ~8.4 MB / 8 files)

Packaging runs only after every gate is green; a failed build must not leave a
zip that someone could mistake for a release.

The update manifest (version/channel/url/sha256/signature) is produced after the zip
exists, because its sha256 must describe that exact file. The signature is verified
twice: once here in PowerShell, once by the tamper self-check that must fail.

.PARAMETER SkipPublish
Verify and package an already published folder instead of building one (same contract as
package-arc.ps1). Debugging aid: a stale payload would be published under a new version.
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$Runtime = 'win-x64',
    [string]$Version,
    [int]$MaxMegabytes = 0,
    [int]$MaxFiles = 0,
    [ValidateSet('stable', 'beta')][string]$Channel = 'stable',
    [string]$UpdateBaseUrl = 'https://updates.example.invalid/lp',
    [string]$GitHubRepo,
    [string]$MinVersion,
    [string]$Notes = '',
    [switch]$IncludeSampleLibrary,
    [switch]$SkipPublish
)

$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'release-common.ps1')

$repoRoot = Split-Path -Parent $PSScriptRoot
$artifactsRoot = Join-Path $repoRoot 'artifacts'
$mode = if ($IncludeSampleLibrary) { 'full' } else { 'slim' }
if ($MaxMegabytes -le 0) { $MaxMegabytes = if ($IncludeSampleLibrary) { 56 } else { 55 } }
if ($MaxFiles -le 0) { $MaxFiles = if ($IncludeSampleLibrary) { 480 } else { 125 } }

$Version = Resolve-LpVersion -RepoRoot $repoRoot -Version $Version
$publishDir = Join-Path $artifactsRoot "publish\LinqCode.App\release_$Runtime"

if (-not $SkipPublish) {
    if (Test-Path $publishDir) { Remove-Item $publishDir -Recurse -Force }

    Write-Host "Publishing LinqCode $Version ($Runtime, framework-dependent, $mode)..." -ForegroundColor Cyan
    $publishArgs = @(
        (Join-Path $repoRoot 'src\LinqCode.App\LinqCode.App.csproj'),
        '-c', $Configuration,
        '-r', $Runtime,
        '--self-contained', 'false',
        "-p:Version=$Version",
        '-p:NuGetAudit=false',
        '--nologo'
    )
    if ($IncludeSampleLibrary) { $publishArgs += '-p:IncludeSampleLibrary=true' }
    & dotnet publish @publishArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE." }
}

if (-not (Test-Path $publishDir)) { throw "Publish directory not found: $publishDir" }

# 更新公钥随包分发，放在量体积之前，否则门禁漏掉这个文件。
$updateKeys = Get-UpdateSigningKey -KeysDir (Join-Path $artifactsRoot 'update\keys')
$publicKeyPath = Write-UpdatePublicKey -PublicKeyPem $updateKeys.PublicKeyPem -TargetDirectory $publishDir

$metrics = Get-PayloadMetrics -Path $publishDir
$files = $metrics.Files

$errors = [System.Collections.Generic.List[string]]::new()
Add-SymbolFindings -Files $files -Errors $errors

foreach ($file in $files) {
    if ($file.Name -in '示例库导出.zip', '示例整理.md') { $errors.Add("Upstream sample leaked into package: $($file.FullName)") }
    if ($file.FullName -eq (Join-Path $publishDir 'plugin.json')) { $errors.Add('Stray plugin.json in package root.') }
    if ($file.DirectoryName -eq (Join-Path $publishDir 'zh-Hans') -and $file.Name -ne 'LinqCode.Localization.resources.dll') {
        $errors.Add("Unexpected satellite resource: $($file.FullName)")
    }
}

$pluginDir = Join-Path $publishDir 'plugins\Sample.InsertTemplate'
foreach ($required in 'Sample.InsertTemplate.dll', 'plugin.json') {
    if (-not (Test-Path (Join-Path $pluginDir $required))) {
        $errors.Add("Sample plugin file missing: $required")
    }
}

# 关键运行期文件：进程插件宿主、WebView2、Roslyn/EF/SqlClient/反编译器和独立工具。
$runtimeFiles = @(
    'LinqCode.exe',
    'LinqCode.dll',
    'LinqCode.Host.exe',
    'LinqCode.Host.dll',
    'WebView2Loader.dll',
    'Microsoft.CodeAnalysis.CSharp.dll',
    'Microsoft.CodeAnalysis.Workspaces.dll',
    'Microsoft.EntityFrameworkCore.dll',
    'Microsoft.Data.SqlClient.dll',
    'ICSharpCode.Decompiler.dll',
    'LinqCode.AI.dll',
    'LinqCode.PluginHost.dll',
    'tools\LinqCode.InstructionAssistant\LinqCode.InstructionAssistant.exe'
)
foreach ($required in $runtimeFiles) {
    if (-not (Test-Path (Join-Path $publishDir $required))) {
        $errors.Add("Runtime payload missing: $required")
    }
}

# 示例库以 samples/<分类> 的扁平结构发布，用一个分类目录作为模式标记。
$sampleLibrary = Join-Path $publishDir "samples\20 What's New in C#"
if ($IncludeSampleLibrary -and -not (Test-Path $sampleLibrary)) {
    $errors.Add('Full package must contain the converted sample library under samples/.')
}
if (-not $IncludeSampleLibrary -and (Test-Path $sampleLibrary)) {
    $errors.Add('Slim package must not contain the converted sample library; use -IncludeSampleLibrary for the full package.')
}

if ($metrics.SizeMb -gt $MaxMegabytes) { $errors.Add("Package size $($metrics.SizeMb) MB exceeds $MaxMegabytes MB ($mode mode).") }
if ($metrics.FileCount -gt $MaxFiles) { $errors.Add("Package contains $($metrics.FileCount) files (limit $MaxFiles, $mode mode).") }

$deliverables = [System.Collections.Generic.List[object]]::new()
$compliance = Join-Path $artifactsRoot 'compliance'
New-Item $compliance -ItemType Directory -Force | Out-Null
$noticePath = Join-Path $compliance 'NOTICE.txt'
$sbomPath = Join-Path $compliance 'sbom.spdx.json'
$reportPath = Join-Path $compliance 'size-report.txt'
$descriptorPath = Join-Path $artifactsRoot "release\LinqCode.App-$Runtime.json"

$zip = $null
$updateManifest = $null
if ($errors.Count -eq 0) {
    $zip = New-PortableZip -SourceDir $publishDir `
        -ZipPath (Join-Path $artifactsRoot "portable\LinqCode-$Version-$Runtime.zip")

    $manifestPath = Join-Path $artifactsRoot "update\manifest-wpf-$Channel.json"
    $updateManifest = New-UpdateManifest -Version $Version -Channel $Channel `
        -PackagePath $zip.Path -UpdateBaseUrl $UpdateBaseUrl -GitHubRepo $GitHubRepo `
        -PrivateKeyPem $updateKeys.PrivateKeyPem `
        -OutFile $manifestPath -Notes $Notes -MinVersion $MinVersion

    $manifestError = Assert-UpdateManifestSignature -ManifestPath $updateManifest.Path -PublicKeyPath $publicKeyPath
    if ($manifestError) {
        $errors.Add($manifestError)
        foreach ($path in @($zip.Path, $updateManifest.Path)) {
            if (Test-Path $path) { Remove-Item $path -Force }
        }
        $zip = $null
        $updateManifest = $null
    }
}

if ($errors.Count -eq 0) {
    $deliverables.Add($zip)
    $deliverables.Add($updateManifest)

    $symbols = New-SymbolBundle -PayloadDir $metrics.Path -RepoRoot $repoRoot -Configuration $Configuration `
        -OutDir (Join-Path $artifactsRoot "symbols\$Version\LinqCode.App")
    if ($symbols) { $deliverables.Add($symbols) }

    # 示例库独立成包：精简包用户解压到安装根目录即可获得 samples/示例库。
    $samples = New-SampleLibraryZip -RepoRoot $repoRoot -Version $Version -OutRoot (Join-Path $artifactsRoot 'portable')
    if ($samples) { $deliverables.Add($samples) }

    Write-NoticeFile -Path $noticePath -Product 'LinqCode' -Version $Version `
        -Components @(
        '  - Microsoft.CodeAnalysis (Roslyn) - MIT',
        '  - Microsoft.Web.WebView2 SDK - MIT (WebView2 Runtime is distributed by Microsoft)',
        '  - ICSharpCode.Decompiler - MIT',
        '  - Mono.Cecil - MIT',
        '  - Iced - MIT',
        '  - AvalonEdit - MIT',
        '  - StreamJsonRpc / Nerdbank.MessagePack - MIT',
        '  - Microsoft.Data.SqlClient / Microsoft.Data.Sqlite / SQLitePCLRaw - MIT',
        '  - Microsoft.Extensions.* - MIT',
        '  - xunit (test-only, not shipped) - Apache-2.0'
    ) -Footer @'
Upstream sample exports are NOT part of this package.
The converted sample library (samples/示例库) is distributed separately as
LinqCode-<version>-sample-library.zip; the full package embeds it for offline use.
'@
    $deliverables.Add([pscustomobject]@{ Kind = 'notice'; Path = $noticePath })

    $sbomCount = Write-SpdxSbom -Version $Version -Name 'LinqCode.App' -OutFile $sbomPath `
        -AssetsPath (Resolve-ProjectAssets -RepoRoot $repoRoot -Project 'LinqCode.App')
    $deliverables.Add([pscustomobject]@{ Kind = 'sbom'; Path = $sbomPath; Packages = $sbomCount })
}

$report = @(
    "LinqCode $Version ($Runtime, framework-dependent, $mode)",
    "Publish: $publishDir",
    "Size: $($metrics.SizeMb) MB",
    "Files: $($metrics.FileCount)",
    "Channel: $Channel",
    "Gates: size <= $MaxMegabytes MB, files <= $MaxFiles, no PDB/XML, no upstream samples, runtime payload complete, update manifest signed"
)
foreach ($item in $deliverables) {
    $line = "$($item.Kind): $($item.Path)"
    if ($item.PSObject.Properties['Sha256']) { $line += " (sha256 $($item.Sha256))" }
    if ($item.PSObject.Properties['Files']) { $line += " ($($item.Files) files)" }
    if ($item.PSObject.Properties['Url']) { $line += " (url $($item.Url))" }
    $report += $line
}

$report | Set-Content $reportPath -Encoding UTF8

Write-ReleaseDescriptor -Path $descriptorPath -Descriptor ([ordered]@{
        app            = 'LinqCode.App'
        frontend       = 'WPF'
        product        = 'LinqCode'
        version        = $Version
        configuration  = $Configuration
        runtime        = $Runtime
        selfContained  = $false
        mode           = $mode
        channel        = $Channel
        publishDir     = $publishDir
        publicKeyPath  = $publicKeyPath
        updateManifest = $(if ($updateManifest) { $updateManifest.Path } else { $null })
        sizeMb         = $metrics.SizeMb
        files          = $metrics.FileCount
        limits         = [ordered]@{ megabytes = $MaxMegabytes; files = $MaxFiles }
        status         = $(if ($errors.Count -eq 0) { 'passed' } else { 'failed' })
        artifacts      = @($deliverables)
        errors         = @($errors)
        report         = $reportPath
        generatedAt    = (Get-Date).ToString('yyyy-MM-ddTHH:mm:sszzz')
    })

if ($errors.Count -gt 0) {
    $errors | ForEach-Object { Write-Host "ERROR: $_" -ForegroundColor Red }
    $errors | Add-Content $reportPath -Encoding UTF8
    throw "Publish verification failed: $($errors.Count) gate(s). Report: $reportPath"
}

$report | ForEach-Object { Write-Host $_ }
Write-Host 'PASSED: release gates are green.' -ForegroundColor Green
