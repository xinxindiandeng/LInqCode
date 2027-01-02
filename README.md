# LinqCode

[![Release](https://img.shields.io/github/v/release/xinxindiandeng/LInqCode)](https://github.com/xinxindiandeng/LInqCode/releases)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

LINQPad 风格的 .NET 10 查询工作台：C#/SQL 脚本、结果可视化、调试、插件、诊断与 AI 助手。
当前架构为「内核 + 组合 + 插件/模块」：契约在 `LinqCode.Abstractions`，模块内核在 `LinqCode.Modularity`，组合根只做模块清单与容器装配。

> 参考 LINQPad 的产品形态自行实现；仓库不包含 LINQPad 的安装文件与商业控件。

## 界面

WPF 前端（`LinqCode.App`）：

<img src="docs/screenshots/wpf-main.png" width="960" alt="WPF 前端：脚本编辑区、连接树与结果区" />

Avalonia 前端（`LinqCode.Arc`）：结果表格、图表与导出、调试面板。

<img src="docs/screenshots/arc-main.png" width="960" alt="Avalonia 前端：LINQ 查询结果表格" />

<img src="docs/screenshots/arc-chart.png" width="960" alt="图表结果与 SVG/PNG 导出" />

<img src="docs/screenshots/arc-debug.png" width="960" alt="调试面板：断点、调用堆栈、局部变量与监视" />

## 环境

- .NET 10 SDK（`global.json` 锁定）
- Windows 10/11：WPF 前端（`LinqCode.App`）+ Avalonia 前端（`LinqCode.Arc`）
- Linux / macOS：Avalonia 前端（`LinqCode.Arc`）与 CLI（`lprun`）；运行框架依赖包需 .NET 10 运行时
- 首次构建需联网还原 NuGet（仓库使用锁文件）

## 下载

发布页 <https://github.com/xinxindiandeng/LInqCode/releases> 提供：

| 平台 | 包 | 说明 |
|---|---|---|
| Windows | `LinqCode-<ver>-win-x64.zip` | WPF 前端（框架依赖） |
| Windows | `LinqCode.Arc-<ver>-win-x64.zip` | Avalonia 前端（框架依赖） |
| Linux | `LinqCode.Arc-<ver>-linux-x64.tar.gz` / `linux-arm64` | Avalonia 前端（框架依赖）；用 tar 解压以保留执行位 |
| macOS | `LinqCode.Arc-<ver>-osx-arm64.tar.gz` | Avalonia 前端（框架依赖，Apple Silicon） |

三个平台的包都自带对应的 netcoredbg 调试适配器（Windows 用 `netcoredbg.exe` + `dbgshim.dll`，
Linux 用 `netcoredbg` + `libdbgshim.so`，macOS 用 `netcoredbg` + `libdbgshim.dylib`）。
**Intel Mac（`osx-x64`）上游没有适配器构建**，该平台的调试功能会如实提示不可用，其余功能正常。
Linux / macOS 包出 `.tar.gz` 而不是 zip：zip 不携带可信的 Unix 权限位，解压出来 apphost 是 0644
就只会在启动时报 `Permission denied`。跨平台包只做静态门禁（含归档执行位校验），
功能冒烟在目标平台本机执行 —— `pwsh scripts/package-arc.ps1 -Runtime linux-x64` 在 Linux 上会跑冒烟。

## 构建与测试

先取调试适配器（首次构建前必须做，否则 `Directory.Build.targets` 会因缺 `third-party/netcoredbg/<rid>/` 报错；默认只取宿主平台，交叉发布再取目标平台）：

```powershell
pwsh scripts/fetch-netcoredbg.ps1                 # 只取宿主平台
pwsh scripts/fetch-netcoredbg.ps1 -Runtime all    # win-x64 + linux-x64 + linux-arm64 + osx-arm64
```

然后还原、构建、测试：

```powershell
dotnet restore LinqCode.sln --locked-mode
dotnet build LinqCode.sln -c Release -warnaserror
dotnet test LinqCode.sln -c Release --no-build
```

改完代码后一键复刻 CI 的 Windows 全量 job（锁定还原 → Release 构建 → 全量测试 → 覆盖率 48% / 可测层 73% 门槛，任一步失败即非零退出）：

```powershell
pwsh scripts/ci-local.ps1                  # 完整门禁（与 ci.yml 同序同参数同门槛）
pwsh scripts/ci-local.ps1 -SkipRestore     # 已还原过，省掉锁定还原
pwsh scripts/ci-local.ps1 -SkipCoverage    # 只跑全量测试，不采覆盖率
```

程序输出（含发布目录）不生成 `*.deps.json`，由 `Directory.Build.targets` 统一控制；**自包含发布例外** —— apphost 靠它才知道运行时随包自带，删了整包起不来。测试项目保留该文件供 VSTest 发现适配器。缺少清单时宿主按程序目录探测，因此构建会把**目标 RID**（显式 `-r`，否则宿主 RID）的 `runtimes/<rid>/native` 原生库平铺到输出根目录；`runtimes/` 下只保留该 RID 与它所属的族目录（Windows `win`、Unix `unix`）。

### 持续集成（`.github/workflows/ci.yml`）

| 任务 | 平台 | 覆盖 |
|---|---|---|
| 构建 + 全量测试 | `windows-latest` | 整套解决方案（含 WPF / Arc 界面测试），2,113 例 |
| 构建 + 测试 + 打包 | `ubuntu-latest`（linux-x64）、`macos-15`（osx-arm64） | 8 个跨平台测试工程（1,375 例）+ Arc 打包**静态**门禁 |

`Category=Soak` 的浸泡用例不在常规 CI 里跑（同程序集并行会污染堆数字），由夜间工作流专跑：

| 任务 | 平台 | 覆盖 |
|---|---|---|
| 浸泡（`.github/workflows/soak.yml`，每天 02:00 北京时间 + 可手动触发） | `windows-latest`、`ubuntu-latest` | 单进程反复「编译 → 执行」300 次，判定堆增长 < 64 MB、末段单次耗时 ≤ 首段 3 倍；实测值写入 trx 留档 |

CI **不跑** `--smoke` / `--shot`：两者都要图形会话，托管 runner 上没有。功能冒烟仍是发布前在目标平台执行的本地门禁；`scripts/release.ps1` 会把 `smokeChecked=false` 判为不可发布，这条底线没有被 CI 绕过。非 Windows 上的打包用 `-SkipSmoke`，静态门禁（体积、文件数、必需文件、包内适配器、`tar.gz` 的 0755）仍然全跑。

## 发布

一条命令出全套：

```powershell
pwsh scripts/release.ps1                                  # 两个前端 + 示例库包 + 发布清单 + 更新清单
pwsh scripts/release.ps1 -App arc                         # 只发 Avalonia
pwsh scripts/release.ps1 -App wpf -IncludeSampleLibrary    # WPF 完整包（内嵌示例库）
pwsh scripts/release.ps1 -UpdateBaseUrl https://dl.example.com/lp   # 清单里写真实下载地址
```

| 前端 | 单独命令 | 基线（框架依赖） |
|---|---|---|
| WPF（`LinqCode.App`） | `pwsh scripts/package-release.ps1` | 51.6 MB / 120 文件（门禁 ≤ 55 MB / 125，含 netcoredbg 适配器） |
| Avalonia（`LinqCode.Arc`） | `pwsh scripts/package-arc.ps1` | 96.79 MB / 163 文件（门禁 ≤ 100 MB / 170） |
| Avalonia 离线包 | `pwsh scripts/package-arc.ps1 -SelfContained` | 164.43 MB / 343 文件（门禁 ≤ 210 MB / 400） |
| Arc Linux / macOS | `pwsh scripts/package-arc.ps1 -Runtime linux-x64`（`linux-arm64` / `osx-arm64` 同理） | linux-x64 90.7 MB / 160 文件、osx-arm64 96.5 MB / 161 文件（门禁 ≤ 110 MB / 180）；出 `.tar.gz`，宿主同 RID 时照跑冒烟 |

Linux / macOS 包里的 netcoredbg 由 `Directory.Build.targets` 按目标 RID 从
`third-party/netcoredbg/<rid>/` 取，交叉打包也能拿到正确平台的二进制（先跑
`pwsh scripts/fetch-netcoredbg.ps1 -Runtime <rid>`）。`osx-x64` 没有上游构建，该包如实不含适配器。

产物都在 `artifacts/`：`publish/<前端>/release_win-x64`（目录）、`portable/*.zip`（便携包与示例库包）、
`update/manifest-<前端>-<通道>.json`（更新清单）、`symbols/<ver>/`（符号）、
`compliance/`（NOTICE、SBOM、门禁报告）、`release/`（发布清单与摘要）。
清单带每个包的 SHA-256，可直接贴进发布说明。

门禁不只看体积：`package-arc.ps1` 会跑一次发布态冒烟，要求退出码 0、原生反汇编条数 > 0 ——
**体积缩小不能靠丢功能换来**。打包只在门禁全绿后发生，失败构建不会留下能冒充发布包的 zip。
更新清单同样过门禁：用发布产物自己的 `--update-check` 验签，再把清单改一个字符重跑，必须失败。

清单格式、签名负载、公钥分发与门禁细节见
[发布与运维手册第 2/4 节](docs/LINQCode-发布与运维手册.md)。
`release.ps1` 没有 `-SkipSmoke`：发布入口不允许跳过功能门禁。

体积口径、AOT/裁剪/单文件的实测结论见 [Arc 发布体积预研](docs/LINQCode-Arc发布体积预研.md)。

## 运行

```powershell
# GUI
dotnet run --project src/LinqCode.App -c Release

# CLI（等价 lprun）
dotnet run --project src/LinqCode.Cli -c Release -- samples/00-hello.linq
```

## 项目结构

| 层 | 项目 |
|---|---|
| 内核/契约 | `LinqCode.Core`、`LinqCode.Abstractions`、`LinqCode.Protocol` |
| 运行时 | `LinqCode.Runtime`、`LinqCode.Host`、`LinqCode.Debugger`、`LinqCode.Drivers.EFCore` |
| 模块内核 | `LinqCode.Modularity`（内置模块注册、懒激活、租约、卸载策略） |
| 应用/外壳 | `LinqCode.UI`（WPF）、`LinqCode.Cli`、`LinqCode.App`（组合根） |
| 扩展 | `LinqCode.Extensibility`、`LinqCode.PluginHost`、`samples/plugins` |
| AI | `LinqCode.AI`（MEAI `IChatClient`、16 工具、流式时间线、技能、长期记忆、审批、diff、SSRF/脱敏） |
| 工具 | `LinqCode.InstructionAssistant`（独立 EXE，经工具栏外部工具目录启动） |

依赖方向由 `LinqCode.Architecture.Tests` 强制：`LinqCode.AI` 只引用 `LinqCode.Abstractions`；`LinqCode.UI` 不引用 `LinqCode.AI`、Runtime、Host、Modularity、Diagnostics。

## AI 助手

独立窗口（`Ctrl+Alt+A`），支持流式文本、推理内容、工具调用时间线与 Markdown 渲染。脚本写入只生成待确认提案，接受时校验文档版本与内容哈希；脚本运行走既有执行通道并逐次审批。

| 能力 | 说明 |
|---|---|
| 工具 | 16 个只读/受控工具：脚本读写、选区替换、编译错误、Schema、运行摘要、示例检索、技能加载、记忆读写 |
| 技能 | 内置 `sql-analysis`、`linq-csharp`、`efcore`；用户技能位于 `%LOCALAPPDATA%/LinqCode/ai/skills/<id>/`，仅提供提示词，默认禁用 |
| 记忆 | Markdown 文件位于 `%LOCALAPPDATA%/LinqCode/ai/memory/`；追加写入自动执行，覆盖非空内容需审批；活动记忆以“不受信任”标注注入 |
| 上下文 | 脚本、选区、连接名、最近运行摘要按需注入；历史超预算时从最旧消息开始裁剪 |
| 设置 | 助手工具栏「设置」管理多套 Profile、端点、模型、温度、重试与超时，并可测试连接 |

### AI 配置

| 配置 | 来源 | 默认 |
|---|---|---|
| 端点 | 设置页 Profile / `LINQCODE_AI_ENDPOINT` | `https://api.openai.com/v1` |
| 模型 | 设置页 Profile / `LINQCODE_AI_MODEL` | `gpt-4o-mini` |
| 密钥引用 | 设置页 Profile / `LINQCODE_AI_KEY_REFERENCE` | `ai.api-key` |
| 数据目录 | 固定（当前不可配置） | `%LOCALAPPDATA%/LinqCode/ai` |

环境变量只用于生成默认 Profile；保存设置后以 `settings.json` 为准。密钥正文只从 `ISecretStore`（Windows 为 DPAPI 文件）读取，不写入设置、日志或对话；未配置时请求返回 `AI002`。

## 文档

- [架构优化方案](docs/LINQCode-内核组合插件优化方案.md)
- [架构优化验收报告](docs/LINQCode-架构优化验收报告.md)
- [编程与架构规范](docs/LINQCode-编程与架构规范.md)
- [阶段功能与验收标准](docs/LINQCode-阶段功能与验收标准.md)
- [插件规范](docs/LINQCode-插件规范.md)
- [依赖与许可证台账](docs/LINQCode-依赖与许可证台账.md)
- [发布与运维手册](docs/LINQCode-发布与运维手册.md)
- [Arc 发布体积预研](docs/LINQCode-Arc发布体积预研.md)

## 许可证

[MIT](LICENSE)。第三方组件与许可证清单见 [依赖与许可证台账](docs/LINQCode-依赖与许可证台账.md) 与发布包内的 `NOTICE.txt`。