<#
.SYNOPSIS
    跑全部测试工程并汇总覆盖率（coverlet.collector + cobertura）。

.DESCRIPTION
    覆盖率不是「跑一次看看」的数字，得能重复。这个脚本把三件事固定下来：
      1. 采集范围：tests/*.Tests 全部 14 个工程（不写死列表，新增测试工程自动纳入）；
      2. 合并口径：同一行被多个工程覆盖时按「任一次命中即算命中」去重，
         而不是把各工程的行数相加 —— 那样 Runtime 被 Runtime.Tests 与 AI.Tests
         同时加载时会重复计数，算出超过 100% 的行覆盖率；
      3. 门槛：-MinLineRate 给 CI 用，低于阈值直接以非零码退出。

    排除规则在 tests/coverlet.runsettings，不在这里：XAML 生成代码属于「什么算被测代码」
    的定义，应该和测试配置放一起，而不是藏在某个命令行参数里。

.PARAMETER MinLineRate
    总行覆盖率下限（0-100，全仓口径 = 所有程序集合并）。0 表示不设门槛。
    设成当前基线即可防回退，但别一次设太高 —— 一个长期红的门禁等于没有门禁，大家会习惯性忽略它。

.PARAMETER MinLayerRate
    可测层行覆盖率下限（0-100）。可测层 = 全仓去掉界面壳（WPF 的 LinqCode/LinqCode.UI、
    Avalonia 的 LinqCode.Arc）与平台层（Host、Platform.Abstractions、Platform.Windows）——
    这几块不在覆盖采集口径内（无头测试不驱动视图、宿主是独立进程、平台层只有 Win32 调用），
    放在分母里会把「可测代码」的覆盖率一路拉低。0 表示不设门槛。

.PARAMETER ReportOnly
    不跑测试、不清空目录，只汇总 <OutDir>/raw 下已有的 cobertura 报告（CI 复用
    `dotnet test --collect` 的产物，避免再跑一遍测试）。与 -MinLineRate 配合做纯门槛判定。

.EXAMPLE
    pwsh scripts/coverage.ps1
    pwsh scripts/coverage.ps1 -MinLineRate 48 -MinLayerRate 73 -Configuration Release
    pwsh scripts/coverage.ps1 -ReportOnly -MinLineRate 48 -MinLayerRate 73
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [string]$OutDir = 'artifacts/coverage',
    [string[]]$Projects,
    [double]$MinLineRate = 0,
    [double]$MinLayerRate = 0,
    [switch]$NoBuild,
    [switch]$ReportOnly
)

$ErrorActionPreference = 'Stop'

# dotnet test 的输出里有中文（"已通过!"），Windows 控制台默认按 ACP（GBK）编码，
# 经管道转发到 UTF-8 终端会变成乱码。CI 的 pwsh 是 UTF-8，本地是 GBK，
# 只有显式统一成 UTF-8 才能两边都可读。
try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
} catch {
    # 某些重定向场景下 Console 是只读的，编码设不上不影响采集本身。
}

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot

if ($ReportOnly) {
    # 只汇总已有报告：不清目录（raw 就是输入），也不跑 dotnet test。
    $rawDir = Join-Path $OutDir 'raw'
    if (-not (Test-Path $rawDir)) {
        Write-Host "ReportOnly 需要已有报告目录：$rawDir" -ForegroundColor Red
        Pop-Location
        exit 1
    }
    $failed = @()
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
} else {
    # 结果目录要清空：上次残留的 cobertura 会被一起解析，算出「覆盖率突然变高」的假象。
    if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
    New-Item -ItemType Directory -Path $OutDir -Force | Out-Null

    if (-not $Projects -or $Projects.Count -eq 0) {
        # 按目录发现而不是写死 14 个名字：新增测试工程不用回来改脚本。
        $Projects = Get-ChildItem -Path 'tests' -Directory -Filter '*.Tests' |
            Sort-Object Name |
            ForEach-Object { "tests/$($_.Name)" }
    }

    $settings = 'tests/coverlet.runsettings'
    $failed = @()
    $sw = [System.Diagnostics.Stopwatch]::StartNew()

    foreach ($project in $Projects) {
        $name = Split-Path -Leaf $project
        Write-Host "── $name" -ForegroundColor Cyan
        # 不叫 $args：那是 PowerShell 的自动变量（脚本参数数组），赋值会直接报只读。
        $testArgs = @('test', $project, '-c', $Configuration, '--nologo', '-v', 'q',
            '--collect:XPlat Code Coverage', '--settings', $settings,
            '--results-directory', (Join-Path $OutDir 'raw'))
        if ($NoBuild) { $testArgs += '--no-build' }

        & dotnet @testArgs
        if ($LASTEXITCODE -ne 0) {
            # 不在这里 throw：一个工程红掉时，其它工程的覆盖率数据仍然有价值，
            # 全部跑完再统一报错（CI 上能一次看到全部问题，不用来回改一轮看一轮）。
            $failed += $name
        }
    }
}

$sw.Stop()

# ─────────────────────────── 解析与合并 ───────────────────────────
# key 用「程序集 + 源文件 + 行号」：方法级的 key 会漏掉「同一行被两个方法共用」
# （表达式体成员很常见），行级才是覆盖率报告真正的口径。
$lines = @{}
$branches = @{}

foreach ($xmlFile in Get-ChildItem -Path (Join-Path $OutDir 'raw') -Filter 'coverage.cobertura.xml' -Recurse) {
    try { [xml]$doc = Get-Content -LiteralPath $xmlFile.FullName -Raw }
    catch { Write-Warning "跳过无法解析的报告 $($xmlFile.FullName): $_"; continue }

    foreach ($package in $doc.coverage.packages.package) {
        $asm = $package.name
        foreach ($class in $package.classes.class) {
            $file = [string]$class.filename
            foreach ($line in $class.lines.line) {
                $key = "$asm|$file|$($line.number)"
                $hits = [int]$line.hits
                # 多份报告合并：任一份跑到就算覆盖，取最大命中数只是为了好看。
                if (-not $lines.ContainsKey($key) -or $hits -gt $lines[$key]) { $lines[$key] = $hits }
                if ([string]$line.branch -eq 'True') { $branches[$key] = $true }
            }
        }
    }
}

# ─────────────────────────── 按程序集汇总 ───────────────────────────
$rows = foreach ($group in ($lines.Keys | ForEach-Object { $_.Split('|')[0] } | Sort-Object -Unique)) {
    $keys = $lines.Keys | Where-Object { $_.StartsWith("$group|") }
    $valid = @($keys).Count
    $covered = @($keys | Where-Object { $lines[$_] -gt 0 }).Count
    $branchKeys = @($keys | Where-Object { $branches.ContainsKey($_) })
    $branchCovered = @($branchKeys | Where-Object { $lines[$_] -gt 0 }).Count

    [pscustomobject]@{
        程序集   = $group
        有效行   = $valid
        命中行   = $covered
        行覆盖率 = if ($valid -gt 0) { [math]::Round(100 * $covered / $valid, 2) } else { 0 }
        分支数   = $branchKeys.Count
        分支覆盖 = if ($branchKeys.Count -gt 0) { [math]::Round(100 * $branchCovered / $branchKeys.Count, 2) } else { $null }
    }
}

$rows = $rows | Sort-Object -Property 行覆盖率 -Descending
$totalValid = ($rows | Measure-Object -Property 有效行 -Sum).Sum
$totalCovered = ($rows | Measure-Object -Property 命中行 -Sum).Sum
$totalBranch = ($rows | Measure-Object -Property 分支数 -Sum).Sum
$totalLineRate = if ($totalValid -gt 0) { [math]::Round(100 * $totalCovered / $totalValid, 2) } else { 0 }

# 可测层口径：排除界面壳与平台层（见 -MinLayerRate 说明）。清单写死而不是按阈值过滤：
# 一个程序集算不算「可测」是架构决定，不该随覆盖率高低漂移。
$layerExcluded = @('LinqCode.UI', 'LinqCode', 'LinqCode.Arc', 'LinqCode.Host',
    'LinqCode.Platform.Abstractions', 'LinqCode.Platform.Windows')
$layerRows = @($rows | Where-Object { $_.程序集 -notin $layerExcluded })
$layerValid = ($layerRows | Measure-Object -Property 有效行 -Sum).Sum
$layerCovered = ($layerRows | Measure-Object -Property 命中行 -Sum).Sum
$layerRate = if ($layerValid -gt 0) { [math]::Round(100 * $layerCovered / $layerValid, 2) } else { 0 }

# ─────────────────────────── 输出 ───────────────────────────
$rows | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
Write-Host ("总计：{0} / {1} 行 = {2}%（分支 {3} 条）" -f $totalCovered, $totalValid, $totalLineRate, $totalBranch) -ForegroundColor Green
Write-Host ("可测层：{0} / {1} 行 = {2}%（已排除 {3}）" -f $layerCovered, $layerValid, $layerRate, ($layerExcluded -join ', ')) -ForegroundColor Green
Write-Host ("耗时 {0:N1}s，报告在 {1}" -f $sw.Elapsed.TotalSeconds, (Join-Path $OutDir 'raw'))

$md = New-Object System.Text.StringBuilder
[void]$md.AppendLine('# 覆盖率基线')
[void]$md.AppendLine()
[void]$md.AppendLine('由 `scripts/coverage.ps1` 生成。口径：coverlet.collector 的 cobertura 报告，')
[void]$md.AppendLine('排除 `[GeneratedCode]` / `[CompilerGenerated]` / `obj/` 下的 XAML 编译产物；')
[void]$md.AppendLine('同一行被多个测试工程覆盖时按一次计（不是各工程相加）。')
[void]$md.AppendLine()
[void]$md.AppendLine('| 程序集 | 有效行 | 命中行 | 行覆盖率 | 分支覆盖 |')
[void]$md.AppendLine('| --- | ---: | ---: | ---: | ---: |')
foreach ($row in $rows) {
    $branchText = if ($null -eq $row.分支覆盖) { '—' } else { "$($row.分支覆盖)%" }
    [void]$md.AppendLine("| $($row.程序集) | $($row.有效行) | $($row.命中行) | $($row.行覆盖率)% | $branchText |")
}
[void]$md.AppendLine("| **合计（全仓）** | **$totalValid** | **$totalCovered** | **$totalLineRate%** | — |")
[void]$md.AppendLine("| **合计（可测层）** | **$layerValid** | **$layerCovered** | **$layerRate%** | — |")
[void]$md.AppendLine()
[void]$md.AppendLine("可测层口径 = 全仓排除界面壳（LinqCode.UI / LinqCode / LinqCode.Arc）与平台层（LinqCode.Host / LinqCode.Platform.Abstractions / LinqCode.Platform.Windows）。")
$summaryPath = Join-Path $OutDir 'summary.md'
Set-Content -LiteralPath $summaryPath -Value $md.ToString() -Encoding utf8
Write-Host "摘要已写入 $summaryPath"

Pop-Location

if ($failed.Count -gt 0) {
    # 不用 Write-Error：$ErrorActionPreference='Stop' 会把它变成异常，堆栈把真正的
    # 失败工程名淹掉；这里只要一行可读的结论 + 非零退出码。
    Write-Host "失败：以下测试工程未通过 —— $($failed -join ', ')" -ForegroundColor Red
    exit 1
}

# 门槛判定放在最后：测试都跑完、数据都落盘了才判，避免「一半没采到」时给出误导性结论。
if ($MinLineRate -gt 0 -and $totalLineRate -lt $MinLineRate) {
    Write-Host "总行覆盖率 $totalLineRate% 低于门槛 $MinLineRate%" -ForegroundColor Red
    exit 1
}

if ($MinLayerRate -gt 0 -and $layerRate -lt $MinLayerRate) {
    Write-Host "可测层行覆盖率 $layerRate% 低于门槛 $MinLayerRate%" -ForegroundColor Red
    exit 1
}

exit 0
