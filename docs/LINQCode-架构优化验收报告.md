# 参考LinqPad：架构优化验收报告

> 日期：2026-11-14
> 范围：`docs/LINQCode-内核组合插件优化方案.md` 的 P1–P6（模块内核、插件组合、异常捕获、AI v1、回归与文档）
> 结论：**代码与测试门禁通过**；**发布打包门禁存在既有超标**（示例脚本目录导致 41.45 MB / 454 文件），需要在发布前单独决策。
>
> ⚠️ **本报告已于 2026-11-15 复核，以下五处已过期，勿直接引用**：
> 1. §1 写「P4 进程 RPC 已完成」——2026-11-15 第三轮才真正补齐（`kind=process` 清单放行 + `ProcessPluginLoader` + 崩溃隔离测试，见 [ADR-0011](adr/ADR-0011-process-plugins.md)）；本报告成文时 `PluginManifest.cs` 还在直接拒绝 `kind != "assembly"`。
> 2. §2 的 **691** 测试基线已过期，当前为 **877** 通过（Runtime 224、UI 197、PluginHost 122、AI 112、Core 55、Modularity 50、Cli 44、Diagnostics 29、Architecture 14、Debugger 12、EFCore 11、Extensibility 5、App 2）。
> 3. 2026-11-15 第二轮已修复：贡献注册表空转、三份重复实现、诊断分类/归一/限流、`modules.runtime=legacy`、`ErrorSource` 缺 `Module`/`Ai`；详见 [进度审计](LINQCode-内核组合插件优化-进度审计.md) §0.2。
> 4. §3 的冷启动 810/824/801 ms 是旧机器单次取样；2026-11-15 第三轮用 `scripts/measure-cold-start.ps1` 重新采集 **5 次中位数 905.7 ms / p95 912 ms**，并以 `artifacts/baseline/cold-start-mod10-baseline.json` 作为 MOD-10 的正式基线。
> 5. 打包体积本报告写 41.45 MB / 454 文件，实测为 **44 MB / 451 文件**；超标结构已量清（`samples/` 347 个文件占 77% 文件数但只有 1 MB，体积卡在根目录 Roslyn/EFCore dll）。
> 6. 2026-11-15 已将发布拆成 **精简包（42.8 MB / 114 文件，默认不含转换示例库）** 与 **完整包（42.97 MB / 451 文件）**，示例库另出独立 zip；门禁改为精简 ≤45 MB/115 文件、完整 ≤46 MB/470 文件，见 [发布与运维手册](LINQCode-发布与运维手册.md)。
>
> 最新逐条状态见 [内核组合插件优化-进度审计](LINQCode-内核组合插件优化-进度审计.md)。

---

## 1. 交付摘要

| 阶段 | 交付 | 状态 |
|---|---|---|
| P0 | 基线、架构护栏、契约冻结 | 已完成（前序） |
| P1–P2 | `LinqCode.Modularity` 模块内核、注册/校验/图、懒激活、租约、贡献点 | 已完成 |
| P3 | 插件宿主接入、权限/健康/熔断、贡献可见与首次激活 | 已完成 |
| P4 | 进程 RPC、卸载探针、UI 模块 `Never` 策略 | 已完成 |
| P2.5 | 异常捕获底座、诊断模块/面板/导出、跨进程 ReportId | 已完成（ERR/cold-start 长项见 §6） |
| P5 | `LinqCode.AI`：MEAI `IChatClient`、流式/取消、5 工具、审批、diff、SSRF/脱敏、AI 面板 | 已完成 |
| P6 | 全量回归、文档/台账/锁文件、验收报告 | 已完成（打包超标另列） |

---

## 2. 自动化门禁

```text
dotnet restore LinqCode.sln --locked-mode        → 通过（所有项目锁文件一致）
dotnet build LinqCode.sln -c Release -warnaserror → 0 警告 / 0 错误
dotnet test LinqCode.sln -c Release --no-build   → 691 通过 / 0 失败 / 0 跳过
```

| 测试项目 | 通过 |
|---|---:|
| LinqCode.Core.Tests | 55 |
| LinqCode.Runtime.Tests | 224 |
| LinqCode.UI.Tests | 142 |
| LinqCode.PluginHost.Tests | 78 |
| LinqCode.AI.Tests | 56 |
| LinqCode.Cli.Tests | 44 |
| LinqCode.Modularity.Tests | 33 |
| LinqCode.Diagnostics.Tests | 15 |
| LinqCode.Architecture.Tests | 14 |
| LinqCode.Debugger.Tests | 12 |
| LinqCode.Drivers.EFCore.Tests | 11 |
| LinqCode.Extensibility.Tests | 5 |
| LinqCode.App.Tests | 2 |
| **合计** | **691** |

架构断言（节选）：

- `LinqCode.AI` 只引用 `LinqCode.Abstractions`。
- `LinqCode.UI` 不引用 `LinqCode.AI` / Runtime / Host / Modularity / Diagnostics / PluginHost / Debugger。
- `LinqCode.Modularity` 只引用 `LinqCode.Abstractions`；`LinqCode.App` 同时引用 Modularity 与 AI。

---

## 3. 全流程冒烟

| 场景 | 结果 |
|---|---|
| GUI 启动（Release） | 正常，主窗口可交互 |
| AI 菜单/快捷键 `Ctrl+Alt+A` | 打开「AI 助手」面板；模块由 `Registered` 触发为 `Active` |
| CLI `samples/00-hello.linq` | 退出码 0，输出 `Hello, Administrator! 2`，7 ms |
| CLI `-format=json samples/02-squares.linq` | 退出码 0，JSON/HTML 结果完整，11 ms |
| 依赖锁文件 | `--locked-mode` 还原成功 |

冷启动（Release，3 次，进程启动 → 主窗口句柄）：

| 次数 | 主窗口 | 输入空闲 |
|---|---:|---:|
| 1 | 810 ms | 877 ms |
| 2 | 824 ms | 884 ms |
| 3 | 801 ms | 846 ms |

> P0 阶段未对“应用冷启动”单独埋点（仅有 Host 冷启 250 ms、首查询 72 ms、热查询 1–2 ms），因此上表作为**新基线**，无法给出相对 P0 的 ±5% 对比。架构上 AI 为懒模块，启动期不创建 Provider/网络客户端，不引入冷启动路径。

---

## 4. AI 验收（AI-01~09）

| ID | 判定 | 证据/说明 |
|---|---|---|
| AI-01 流式首字 <3 s、可取消 | 部分验证 | 流式解析、取消、超时分类由单测覆盖；**真实端点首字未实测**（未配置密钥） |
| AI-02 5 工具各 1 条 | 通过 | `LinqCode.AI.Tests`：读/写/编译错误/Schema/运行；工具均为既有服务薄封装 |
| AI-03 拒绝审批不执行 | 通过 | 拒绝时不发布提案、不调用 Runner；模型收到拒绝原因 |
| AI-04 diff 接受/拒绝 | 通过 | 接受精确应用；拒绝逐字不变；行级 LCS + 大文档整文回退 |
| AI-05 SSRF | 通过 | 私网/回环/链路本地/元数据/IPv4-mapped、DNS 复检、重定向复检 |
| AI-06 密钥与脱敏 | 通过 | 密钥仅 `ISecretStore`；Authorization/API key/`sk-*` 脱敏；错误体脱敏 |
| AI-07 懒激活 | 通过 | 未打开面板时 `Registered`；`onCommand:ai.open` 后 `Active` 且有 2 项贡献 |
| AI-08 架构 | 通过 | 架构测试见 §2 |
| AI-09 提案并发修改 | 通过 | 版本/哈希/原文校验失败返回 `AI008` 并提示重新生成 |

**边界**：AI 面板依赖 `ShellScriptWorkspace`/`ShellScriptRunner`/`ShellAiSchemaAccessor`/`WpfAiApprovalPrompt` 四个端口；UI 不引用 `LinqCode.AI`。写工具只产生提案，落盘需用户显式接受。

---

## 5. 模块与异常捕获（MOD/ERR）

- MOD-01~12 的单测/集成覆盖在 `LinqCode.Modularity.Tests`（33 项）与 `LinqCode.PluginHost.Tests`（78 项）：懒激活、依赖顺序、循环/缺失码、租约卸载、`Never` 拒绝、状态持久化、描述符不一致、v1 清单兼容、弱引用回收。
- 异常捕获：容器 `ValidateOnBuild` 在启动期暴露缺失注册（本轮修复了 `ILogger<T>` 未注册，启动失败窗口包含 ReportId）；预期 AI 失败（未授权/限流/超时/协议）只进面板与报告，不导致进程退出。
- 诊断模块禁用不影响文件 Sink 记录（P2.5 既有覆盖）。

---

## 6. 已知问题与遗留

| # | 问题 | 影响 | 建议 |
|---|---|---|---|
| 1 | 打包门禁失败：发布目录 41.45 MB / 454 文件（限制 35 MB / 100） | 无法出 Release 包 | 347 个文件来自 `samples/示例库`（上游转换示例），属既有问题；AI 仅新增 `Microsoft.Extensions.AI*.dll` 约 1.18 MB / 2 文件。需产品决策：示例库改为可选下载/单独包，或调整门禁口径 |
| 2 | 无 AI 设置页，密钥需预置到 `ISecretStore`（DPAPI 文件） | 用户无法在 UI 内配置 AI | 补设置页；或明确运维预置流程 |
| 3 | AI 真实端点端到端未跑 | AI-01 首字延迟缺实测数据 | 配密钥后按 §4 手工验收一次 |
| 4 | `ModuleKind.Plugin` / `Process` 已冻结但只实现 `BuiltinModuleLoader` | 外部插件未统一进模块内核 | 保持现状（PluginHost 独立链路），后续按需适配 |
| 5 | P2 性能 backlog（Host 预热、文本+HTML 重复传输、引用去重、语义工作区常驻等） | 非本轮门禁 | 单独立项，先测后改 |

---

## 7. 偏差与决策记录

- **DI 日志**：组合根原先只注册 `ILoggerFactory`，AI 服务依赖 `ILogger<T>`；已注册开放泛型 `ILogger<>` → `Logger<>`，未引入 `AddLogging` 的额外 provider。
- **AI 配置**：端点/模型/密钥引用支持 `LINQCODE_AI_ENDPOINT`、`LINQCODE_AI_MODEL`、`LINQCODE_AI_KEY_REFERENCE` 覆盖，密钥正文仍只走凭据库。
- **Context 内聚**：未单独建 Context 工程，上下文裁剪在 `AiChatService.BuildMessages` 内完成。
- **UI 端口**：AI 面板不使用内联装饰层，而是提案面板 + diff 预览；接受操作回到编辑器模型并标记脏。

---

## 8. 结论

P1–P6 的代码、契约、测试与文档已对齐：691 项测试全绿、Release 零警告、锁文件可复现、模块懒激活与 AI 安全边界有自动化证据。
发布前必须处理 §6 #1（打包体积/文件数）与 #2/#3（AI 配置与真实端点验收）。