# LinqCode

[![Release](https://img.shields.io/github/v/release/xinxindiandeng/LInqCode)](https://github.com/xinxindiandeng/LInqCode/releases)
[![License](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

LINQPad 风格的 .NET 10 查询工作台：C#/SQL 脚本、结果可视化、调试、插件、诊断与 AI 助手。
当前架构为「内核 + 组合 + 插件/模块」：契约在 `LinqCode.Abstractions`，模块内核在 `LinqCode.Modularity`，组合根只做模块清单与容器装配。

> 参考 LINQPad 的产品形态自行实现；仓库不包含 LINQPad 的安装文件与商业控件。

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
| Linux | `LinqCode.Arc-<ver>-linux-x64.zip` / `linux-arm64` | Avalonia 前端（框架依赖） |
| macOS | `LinqCode.Arc-<ver>-osx-x64.zip` / `osx-arm64` | Avalonia 前端（框架依赖，分别对应 Intel / Apple Silicon） |

Linux / macOS 包不含 `netcoredbg`（调试器适配器只有 Windows 构建产物），调试页会如实提示不可用；
其余编辑、执行、结果、连接、AI 等功能与 Windows 版共用同一套内核。跨平台包只做静态门禁，
功能冒烟在 Windows 包上执行。

## 构建与测试

```powershell
dotnet restore LinqCode.sln --locked-mode
dotnet build LinqCode.sln -c Release -warnaserror
dotnet test LinqCode.sln -c Release --no-build
```

程序输出（含发布目录）不生成 `*.deps.json`，由 `Directory.Build.targets` 统一控制；**自包含发布例外** —— apphost 靠它才知道运行时随包自带，删了整包起不来。测试项目保留该文件供 VSTest 发现适配器。缺少清单时宿主按程序目录探测，因此构建会把 `runtimes/win-x64/native` 下的原生库平铺到输出根目录，编译查询时也会跳过其中的非托管 DLL。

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
| Avalonia（`LinqCode.Arc`） | `pwsh scripts/package-arc.ps1` | 85.93 MB / 154 文件（门禁 ≤ 90 MB / 160） |
| Avalonia 离线包 | `pwsh scripts/package-arc.ps1 -SelfContained` | 164.43 MB / 343 文件（门禁 ≤ 200 MB / 400） |
| Arc Linux / macOS | `pwsh scripts/package-arc.ps1 -Runtime linux-x64`（`linux-arm64` / `osx-x64` / `osx-arm64` 同理） | 与 win-x64 同口径；只跑静态门禁，宿主按目标 RID 重新构建 |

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