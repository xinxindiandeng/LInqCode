<#
.SYNOPSIS
    本地一键复刻 CI（Windows 全量 job）并判覆盖率门槛 —— 改完代码跑这一条。

.DESCRIPTION
    目标不是「跑一遍看看」，而是**本地和 CI 同口径、同顺序、同门槛**：
    GitHub Actions 的 `windows` job 里每一步都按原样搬过来，任何一步非零码立即停：
      1. 还原（--locked-mode）：锁文件与工程图不一致当场 NU1004 变红，绝不改写锁文件；
      2. 构建（Release，--no-restore）：与 CI 一样不带 -warnaserror，保持口径一致；
      3. 测试 + 采集覆盖率：`dotnet test LinqCode.sln` 全量 14 个工程，带 trx 与
         `--collect:"XPlat Code Coverage"`（与 CI 完全同一条命令）；
      4. 覆盖率门槛：把 cobertura 收拢到 artifacts/coverage/raw 后交给 coverage.ps1
         `-ReportOnly` 合并判定，默认门槛 48%（全仓）/ 73%（可测层）—— 与 ci.yml 常量一致。

    为什么门槛数字写死默认值而不是从 ci.yml 里读：读 yml 要么解析 YAML 要么正则行，
    两种都脆弱；这两个数只在「覆盖率基线确实上来了」时才该动，那时 ci.yml 与这里
    一起改（README 的「持续集成」一节也记着）。

    覆盖范围说明：本脚本只复刻 windows job（全量测试 + 覆盖率门槛，唯一采覆盖率的
    任务）。unix job 的跨平台子集测试与 `package-arc.ps1 -SkipSmoke` 打包静态门禁
    依赖目标平台（Linux/macOS 的 tar 权限位、RID 专属二进制），本地只能靠 CI 或
    在对应平台跑，不在这里伪装。

.PARAMETER Configuration
    构建/测试配置，默认 Release（与 CI 一致）。覆盖率数字对配置不敏感，但别混用。

.PARAMETER MinLineRate
    全仓行覆盖率下限（0-100），默认 48；传 0 关闭该项判定（只看数不卡门槛）。

.PARAMETER MinLayerRate
    可测层行覆盖率下限（0-100），默认 73；传 0 关闭该项判定。

.PARAMETER SkipRestore
    跳过 `--locked-mode` 还原（刚才还原过、只改了源码时省十几秒）。
    注意：跳过这一步就等于放弃「锁文件漂移」这道检查，commit 前跑一次完整版更稳。

.PARAMETER SkipCoverage
    不采覆盖率、不跑门槛步骤（只跑全量测试的快速通道）。采覆盖率是插桩形态，
    会拖慢测试，改代码的中间轮次可以用它换速度。

.EXAMPLE
    pwsh scripts/ci-local.ps1                       # 完整门禁：还原 + 构建 + 全量测试 + 覆盖率 48/73
    pwsh scripts/ci-local.ps1 -SkipRestore          # 已还原过，省掉锁定还原
    pwsh scripts/ci-local.ps1 -SkipCoverage         # 只跑全量测试
    pwsh scripts/ci-local.ps1 -MinLineRate 0 -MinLayerRate 0   # 只出覆盖率报告，不判门槛
#>
[CmdletBinding()]
param(
    [string]$Configuration = 'Release',
    [double]$MinLineRate = 48,
    [double]$MinLayerRate = 73,
    [switch]$SkipRestore,
    [switch]$SkipCoverage
)

$ErrorActionPreference = 'Stop'

# 与 coverage.ps1 同样的理由：Windows 控制台默认 GBK，dotnet test 的中文输出
# （「已通过!」）经管道到 UTF-8 终端会乱码。
try {
    [Console]::OutputEncoding = [System.Text.Encoding]::UTF8
    $OutputEncoding = [System.Text.Encoding]::UTF8
} catch {
    # 重定向场景下 Console 只读，设不上不影响判定。
}

# 与 ci.yml 的 env 对齐：RestoreIgnoreFailedSources 必须走环境变量 ——
# dotnet test / publish 的隐式还原不吃命令行的 --ignore-failed-sources。
$env:RestoreIgnoreFailedSources = 'true'
$env:DOTNET_NOLOGO = 'true'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = 'true'
$env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = 'true'

$repoRoot = Split-Path -Parent $PSScriptRoot
Push-Location $repoRoot

$results = New-Object System.Collections.Generic.List[object]
$failed = $false
$total = [System.Diagnostics.Stopwatch]::StartNew()

# 统一步骤包装：打印步骤名、计时、记录结果；失败只置位不 throw，
# 这样后面的汇总表仍能把「哪一步、跑了多久」完整列出来。
function Invoke-Checked {
    param(
        [string]$Name,
        [scriptblock]$Action
    )
    Write-Host ""
    Write-Host "── $Name" -ForegroundColor Cyan
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    & $Action
    $code = $LASTEXITCODE
    $sec = $sw.Elapsed.TotalSeconds
    $ok = ($code -eq 0)
    $script:results.Add([pscustomobject]@{
            步骤 = $Name
            结果 = $(if ($ok) { '通过' } else { '失败' })
            耗时 = ('{0:N1}s' -f $sec)
        }) | Out-Null
    if ($ok) {
        Write-Host ("✓ {0}（{1:N1}s）" -f $Name, $sec) -ForegroundColor Green
    } else {
        Write-Host ("✗ {0} 失败（退出码 {1}，{2:N1}s）" -f $Name, $code, $sec) -ForegroundColor Red
        $script:failed = $true
    }
}

function Show-Summary {
    Write-Host ""
    Write-Host "════════ 门禁汇总 ════════" -ForegroundColor Cyan
    $results | Format-Table -AutoSize | Out-String -Width 200 | Write-Host
    $total.Stop()
    if ($failed) {
        Write-Host ("结果：未通过（总耗时 {0:N1}s）" -f $total.Elapsed.TotalSeconds) -ForegroundColor Red
    } else {
        Write-Host ("结果：全部通过（总耗时 {0:N1}s）" -f $total.Elapsed.TotalSeconds) -ForegroundColor Green
    }
    if (Test-Path 'artifacts/test-results') {
        Write-Host "证据：artifacts/test-results/**.trx（失败用例的堆栈都在里面）"
    }
    if (Test-Path 'artifacts/coverage/summary.md') {
        Write-Host "覆盖率：artifacts/coverage/summary.md"
    }
}

try {
    # ── 1. 还原（锁定模式）──────────────────────────────────────────────
    # 与 ci.yml windows job 同名同参数：锁文件漂移（NU1004）在这一步暴露，
    # 而不是被隐式还原悄悄改掉锁文件、把漂移带进下一次提交。
    if (-not $SkipRestore) {
        Invoke-Checked "还原（--locked-mode）" {
            & dotnet restore LinqCode.sln --locked-mode --ignore-failed-sources
        }
        if ($failed) { Show-Summary; exit 1 }
    }

    # ── 2. 构建（Release）──────────────────────────────────────────────
    # --no-restore：还原结果直接复用上一步，也让「跳过还原」时的 rebuild 只碰编译。
    Invoke-Checked "构建（$Configuration，--no-restore）" {
        & dotnet build LinqCode.sln -c $Configuration --no-restore
    }
    if ($failed) { Show-Summary; exit 1 }

    # ── 3. 测试（全量 14 工程）──────────────────────────────────────────
    # 先清结果目录：上次残留的 trx / cobertura 会被一起统计，算出「覆盖率变高」的假象。
    # CI 每次都是干净 checkout，本地必须自己清，否则口径就不一致了。
    if (Test-Path 'artifacts/test-results') { Remove-Item 'artifacts/test-results' -Recurse -Force }
    if (-not $SkipCoverage -and (Test-Path 'artifacts/coverage')) {
        Remove-Item 'artifacts/coverage' -Recurse -Force
    }

    $testName = if ($SkipCoverage) { '测试（全量，不采覆盖率）' } else { '测试 + 采集覆盖率（全量）' }
    Invoke-Checked $testName {
        # 不写 --logger 的 LogFileName：sln 级测试十几个工程共用一个结果目录，
        # 写死名字会互相覆盖（只剩最后一个工程的 trx）；默认命名带时间戳不会撞。
        $testArgs = @('test', 'LinqCode.sln', '-c', $Configuration, '--no-build',
            '--results-directory', 'artifacts/test-results',
            '--logger', 'trx')
        if (-not $SkipCoverage) {
            # 一个参数里带空格（"XPlat Code Coverage"），必须整体作为一个数组元素传，
            # 拆开会被 dotnet 当成位置参数。
            $testArgs += @('--collect:XPlat Code Coverage', '--settings', 'tests/coverlet.runsettings')
        }
        & dotnet @testArgs
    }
    if ($failed) { Show-Summary; exit 1 }

    # ── 4. 覆盖率门槛 ──────────────────────────────────────────────────
    if (-not $SkipCoverage) {
        Invoke-Checked "覆盖率门槛（全仓 $MinLineRate% / 可测层 $MinLayerRate%）" {
            # 与 ci.yml 同一步同逻辑：把分散在各工程结果目录里的 cobertura 收拢到
            # artifacts/coverage/raw（保留相对路径防同名），再让 coverage.ps1 -ReportOnly
            # 只做合并与判定 —— 不重跑测试，也不重复实现一遍合并口径。
            $raw = Join-Path 'artifacts/coverage' 'raw'
            New-Item -ItemType Directory -Force -Path $raw | Out-Null
            $base = (Resolve-Path 'artifacts/test-results').Path
            Get-ChildItem -Path 'artifacts/test-results' -Recurse -Filter 'coverage.cobertura.xml' |
                ForEach-Object {
                    $rel = [System.IO.Path]::GetRelativePath($base, $_.FullName)
                    $dest = Join-Path $raw $rel
                    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $dest) | Out-Null
                    Copy-Item -LiteralPath $_.FullName -Destination $dest -Force
                }
            # 用子进程调 coverage.ps1：它内部有 exit，直接 & 调用会把本脚本也一起退出，
            # 汇总表和退出码就都丢了。子进程的退出码同样落进 $LASTEXITCODE。
            & pwsh -NoProfile -File (Join-Path $PSScriptRoot 'coverage.ps1') `
                -ReportOnly -OutDir 'artifacts/coverage' `
                -MinLineRate $MinLineRate -MinLayerRate $MinLayerRate
        }
    }

    Show-Summary
} finally {
    Pop-Location
}

if ($failed) { exit 1 }
exit 0
