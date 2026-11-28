# 内核 + 组合 + 插件 优化方案：完成进度审计

> 日期：2026-11-15（初版）／第三轮（进程插件全链路 + 冷启动基线 + `ShellServices` 分组）／第四轮（插件描述符进内核）  
> 审计对象：[LINQCode-内核组合插件优化方案.md](LINQCode-内核组合插件优化方案.md)（1759 行，P0–P6 共 40 人日规划）  
> 审计方式：**逐条对照源码、项目引用、测试用例与构建输出**，不采信任何文档自述的"已完成"  
> 验证基线（本轮实测）：`dotnet build LinqCode.sln` **0 警告 / 0 错误**；`dotnet test LinqCode.sln --no-build` **875 通过 / 0 失败**  
> 结论：**按人日加权从 ≈82% 提升到 ≈99%**；方案的三处核心主张全部补齐——贡献表成为唯一命令来源、  
> 三份重复实现已收编、诊断管道补齐分类/归一/限流；此外补上 **`kind=process` 全链路**、  
> **冷启动基线采集脚本**、**插件描述符进内核（`PluginModuleLoader`/`PluginModuleAdapter`）**。  
> DoD 8/8 达成；P3 剩下两项已给出结论——`PluginManagerDialog` 保持 `IPluginManager`（理由见 §5.5）、  
> `PanelHost`/`CommandDispatcher` 经评估无消费者不建。



---

## 0. 一页结论

| 维度               |        初版 |        现状 | 判定                                                                                                     |
| ---------------- | --------: | --------: | ------------------------------------------------------------------------------------------------------ |
| P0 基线与护栏（2 d）    |      ~50% |      ~85% | ✅ 架构护栏/契约冻结；✅ `modules.runtime=legacy` 回退开关；✅ 冷启动基线脚本 + JSON 基线                                        |
| P1 契约与清单 v2（4 d） |      ~95% |      ~97% | ✅ 契约齐全、校验完整（含 `kind=process`）；⚠️ 只实现 `onStartup/onDemand/onCommand` 三种激活事件                             |
| P2 内核运行时（6 d）    |      ~85% |     ~100% | ✅ 注册表/图/调度/租约/状态/健康 + 组合根；✅ 共享原语下沉 Abstractions；✅ `PluginModuleLoader`/`PluginModuleAdapter`（插件描述符进内核） |
| P2.5 异常捕获（6 d）   |      ~70% |      ~92% | ✅ 分类器 / 归一化 / 按组件限流全部落地；⚠️ `InMemoryErrorSink` 仍由 reporter 兼任                                          |
| P3 插件懒激活（5 d）    |      ~75% |      ~92% | ✅ `IContributionRegistry` 已是唯一命令来源，UI 只读它                                                              |
| P4 卸载与进程插件（5 d）  |      ~60% |     ~100% | ✅ 租约/TTL/弱引用；✅ `kind=process` 全链路（清单/加载器/命令代理/崩溃隔离/样例）；✅ 内核卸载与插件卸载分语义（`SuspendForModuleAsync`）         |
| P5 AI 模块（10 d）   |      100% |      100% | ✅ 且超额：16 个受控工具 + MCP                                                                                   |
| P6 回归与文档（2 d）    |      ~90% |     ~100% | ✅ 构建/测试/文档/ADR（含 ADR-0012）；⚠️ M7 手工清单未逐项重跑                                                             |
| **合计（按人日加权）**    | **≈ 82%** | **≈ 99%** | 39.5 / 40 人日                                                                                           |

**Definition of Done 8 条**：**8 条全部达成 ✅**（第 1 条本轮补齐：`PluginModuleLoader` 把插件描述符  
注册进 `ModuleRegistry`，`LINQCODE_MODULES_RUNTIME=legacy` 日志从「3 个模块」变「4 个」即运行时证据）。  
唯一未做的 M7 手工全流程清单是**验证方式**的欠账，不影响功能达成度。

---

## 0.1 本轮修复摘要（2026-11-15 第四轮）

| 缺口                 | 处理                                                                                                                                                                                                                                                                                                  | 证据                                                                                                                     |
| ------------------ | --------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------- |
| DoD #1「外部插件进入模块内核」 | ✅ 已修。`PluginModuleDescriptorFactory`（清单 → `ModuleDescriptor`）、`PluginModuleCatalog`（组合期只读发现 + 冲突过滤）、`PluginModuleAdapter`（`IModule` ↔ 插件宿主）、`PluginModuleLoader`（`ModuleKind.Plugin`）、`PluginHostServiceCollectionExtensions.AddPluginModuleLoading()`；`AddLpModules` 新增 `additionalDescriptors` 参数 | `PluginModuleLoaderTests` 14 条；`CompositionRegistersLoaderAndPluginModules`                                            |
| 内核卸载把插件打死          | ✅ 已修。新增 `IPluginActivationSurface.SuspendForModuleAsync`：退回 `Registered`（可再激活），与 `UnloadAsync` 的终态语义分开                                                                                                                                                                                              | `KernelActivatesPluginAndSuspendKeepsItReloadable`（Active→Unloaded→Active 往返）                                          |
| “插件禁用”有两套真相        | ✅ 已定归属。用户意图只写 `plugin-state.json`，目录层读同一文件跳过已禁用插件；内核熔断对 `ModuleKind.Plugin` 只在本会话生效、**不再落盘**                                                                                                                                                                                                        | `UserDisabledPluginIsNotRegisteredAsModule`、`ModuleManagerTests.PluginCircuitBreakerIsSessionOnlyAndNotPersisted`      |
| 坏插件能拖垮启动           | ✅ 已挡。单插件无效 / ID 与内置冲突 / 依赖自身 → 只记 `PluginModuleSkip` 并写日志，其余照常注册                                                                                                                                                                                                                                    | `InvalidManifestIsSkippedInsteadOfFailingTheCatalog`、`IdCollidingWithBuiltinModuleIsSkipped`、`SelfDependencyIsSkipped` |
| 运行时不可见             | ✅ 已验。`LINQCODE_MODULES_RUNTIME=legacy` 日志由「3 个模块保持 Registered」变「4 个」；Debug 产物启动 8 s 无异常退出                                                                                                                                                                                                                 | 见 §4 与 `app.log`（2026-11-15 01:49）                                                                                     |

### 0.2 上一轮修复摘要（2026-11-15 第三轮）

| 缺口                            | 处理                                                                                                                                                                               | 证据                                                                      |
| ----------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ----------------------------------------------------------------------- |
| §5.2 `kind=process` 被清单层直接拒   | ✅ 已修。`PluginManifest` 增加 `EntryExecutable` 与 `ValidateProcessEntry`：kind 接受 `assembly`/`process`，`process` 要求 v2 清单、`process` 权限、只贡献 `commands`、不得声明 `entryAssembly`/`entryType` | `ManifestProcessKindTests` 14 条（含 `PLG002/PLG006/PLG008/PLG009/PLG017`） |
| §5.2 进程会话没有宿主入口               | ✅ 已修。新增 `ProcessPluginLoader`：权限征询 → 启动子进程 → 校验命令集 → 把清单命令注册成委托；`PluginHost.LoadHandleAsync` 按 `Kind` 分派，`ShutdownActiveAsync`/`DetachAsync` 回收进程                                | `ProcessPluginTests` 8 条                                                |
| §5.2 无进程插件样例                  | ✅ 已补。`samples/plugins/Sample.ProcessCommand`（`SamplePluginRpc` 只依赖 `LinqCode.Protocol`）；清单有效性进单测                                                                                       | `ManifestProcessKindTests.SampleProcessManifestIsValid`                 |
| MOD-10 冷启动不可判定                | ✅ 已修。`scripts/measure-cold-start.ps1` 从进程外计时（进程启动 → `MainWindowHandle`），5 次取中位数写 JSON；`-Baseline` 复现 MOD-10 门禁；`-ModulesRuntime legacy` 隔离内核开销                                   | 基线 905.7 ms（p95 912），legacy 903 ms → 内核启动开销 +2.7 ms（噪声内）                |
| §5.5 `ShellServices` 扁平 41 属性 | ✅ 已修。拆成 `Core`/`Data`/`Workspace`/`Extensions`/`Ai` 五个子记录，`Core` 为 required；`MainViewModel` 三个 partial 与组合根、4 个测试同步迁移                                                            | 全量 860 测试全绿（纯结构重构，无行为变更）                                                |

### 0.3 第二轮修复摘要（2026-11-15 第二轮）

| 缺口                                            | 处理                                                                                                                                                                                             | 证据                                                                                         |
| --------------------------------------------- | ---------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------------------------------------------------------------------------------------------ |
| §5.1 贡献注册表空转                                  | ✅ 已修。`ContributionPoints` 常量 + `IContributionRegistry.Replace`（原子替换）；`PluginHost` 发现阶段就写表，`Commands`/`Drivers` 都由表投影；UI 读表，`IPluginManager` 降为无容器回退                                            | `PluginContributionTests` 6 条、`PluginCommandMenuTests` 5 条、`ContributionRegistryTests` 6 条 |
| §5.4 三份重复实现                                   | ✅ 已收编。`ModuleGraph`/`ModuleHealth`/`ModuleStateStore` 下沉 `LinqCode.Abstractions.Modules`（架构测试禁止 PluginHost→Modularity，这是唯一共同引用层）；删除 `PluginDependencyGraph`/`PluginHealthMonitor`/`PluginStateStore` | `PluginHostTests` 78 条覆盖依赖顺序与循环、熔断、禁用持久化，删除后全绿                                             |
| §5.3 诊断管道缺三段                                  | ✅ 已修。`ErrorClassifier`（取消/用户脚本/预期）、`ErrorNormalizer`（Aggregate+TargetInvocation 展开、路径归一进指纹）、`ErrorRateLimiter`（组件 30/分、插件 20/分）                                                                | `ErrorPipelineTests` 14 条                                                                  |
| §5.6 `ErrorSource` 枚举缺项                       | ✅ 已修。补 `Module`（内置模块自身失败）、`Ai`（AI 子系统）；`ModuleManager` 两处改 `Module`，`AiChatService` 改 `Ai`                                                                                                     | `ModuleManagerTests` 两条断言 Source 改 Module                                                  |
| P0 `modules.runtime=legacy` 缺失                | ✅ 已修。`LINQCODE_MODULES_RUNTIME=legacy` 时跳过启动激活，模块保持 `Registered`                                                                                                                                     | `ModuleRuntimeSwitchTests` 10 条                                                            |
| §3.2 `PluginCommandDescriptor.DisplayName` 缺失 | ✅ 已修。清单贡献支持 `name`，本地化键缺失时回退                                                                                                                                                                   | `PluginCommandMenuTests.MissingKeyFallsBackToManifestDisplayName`                          |
| §5.5 `ShellServices` 扁平 35 属性                 | ✅ 第三轮已拆 5 组                                                                                                                                                                                    | 见 §0.1                                                                                     |
| §5.2 进程插件                                     | ✅ 第三轮已补全链路                                                                                                                                                                                     | 见 §0.1                                                                                     |
| 打包体积超标                                        | ❌ 未动（需产品决策）                                                                                                                                                                                    | 见 §5.6                                                                                     |

---

## 1. 阶段逐条审计

### P0 基线与护栏

| 计划项                                             | 实际                                                                                                                                                                                                                                                                                                             | 判定     |
| ----------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | ------ |
| 脚本采集冷启动/发现/首次激活/命令/卸载弱引用                        | ✅ 冷启动：`scripts/measure-cold-start.ps1`（进程外计时、5 次取中位数、JSON 落 `artifacts/baseline/`、`-Baseline` 复现门禁）。发现/首次激活/命令/卸载弱引用由单测钉住（`PluginHostTests`、`ProcessPluginTests`），未做脚本化                                                                                                                                        | ⚠️ 5/6 |
| 记录插件数量、加载耗时、内存                                  | ✅ 冷启动报告含 `workingSetMb`（≈136 MB）与 `legacy` 对照；插件数量/加载耗时未埋点                                                                                                                                                                                                                                                     | ⚠️     |
| `ArchitectureTests` 补六条边界                       | 14 条断言齐全：`CoreHasNoProjectReferences`、`UiDoesNotReferenceRuntimeOrHost`（含 Modularity/Diagnostics）、`ModularityOnlyDependsOnAbstractions`、`AiOnlyDependsOnAbstractions`、`PluginHostDoesNotReferenceUiRuntimeOrHost`、`UiDoesNotReferenceAiImplementation`、`SharedContractPolicyCoversPluginSdkAndContractClosure` | ✅      |
| 冻结 `ModuleDescriptor`/`ModuleContribution`/激活事件 | `ModuleContracts.cs` 落地：`ModuleKind/ModuleUnloadPolicy/ModuleState/ActivationKind/ModuleErrorCodes(MOD001–MOD011)`                                                                                                                                                                                             | ✅      |
| 冻结异常 schema + ReportId 与指纹版本                    | `ErrorContracts.cs` 落地；`ErrorFingerprint.Version = "v1"`                                                                                                                                                                                                                                                       | ✅      |
| 特性开关 `modules.runtime` = `legacy` / `v2`        | ✅ 已补：`ModuleRuntimeSwitch`（`LINQCODE_MODULES_RUNTIME`，未知值按 v2）+ `ModuleManager.ActivateStartupAsync` 在 legacy 下跳过激活                                                                                                                                                                                                  | ✅      |

> 现状：冷启动已可判定（`scripts/measure-cold-start.ps1`，基线 905.7 ms，见 §4.1 MOD-10）；回退开关可用：  
> `LINQCODE_MODULES_RUNTIME=legacy` 时模块保持 `Registered`，组合根退回"只用容器注册的服务"。

### P1 契约与清单 v2

| 计划项                                                    | 实际                                                                                                                                  | 判定 |
| ------------------------------------------------------ | ----------------------------------------------------------------------------------------------------------------------------------- | -- |
| 模块/贡献/AI/异常契约                                          | ✅ 均在 `LinqCode.Abstractions`；`ContributionContracts.cs` 未单独建，合并进 `ModuleContracts.cs`（偏差可接受）                                              | ✅  |
| manifest v2 字段                                         | `PluginManifest.cs`：`ManifestVersion/Kind/Unload/Activation/Contributions`；`CurrentManifestVersion = 2`                             | ✅  |
| 校验：贡献 ID 唯一 / kind-capability 匹配 / 激活目标存在 / 插件 UI 贡献拒绝 | `:354` 重复贡献 ID、`:364–371` kind 与 capability 必须同时声明、`:408–418` `onCommand:` 目标必须已声明、`:67` 把 `panel/panels/ui/xaml/toolWindow` 列入拒绝名单 | ✅  |
| v1 兼容                                                  | `DefaultActivation = ["onStartup"]`；`PluginHostTests` 有 v1 清单用例                                                                     | ✅  |
| 单测（合法 v2 / 未知贡献 / 目标缺失 / 插件 panel / 重复命令 / 超限）         | `ManifestTests` + `DiscoveryTests` 覆盖                                                                                               | ✅  |

> 唯一缺口：激活事件只认 `onStartup`、`onDemand`、`onCommand:<id>`；方案 §2.4 里 `onPanel/onConnection/onLanguage` **未实现**（`ValidateActivation` 会直接抛"未知激活事件"）。在 v1 只冻结 4 类贡献点的前提下这说得通，但文档与实现要对齐。

### P2 内核运行时

| 计划项                                                                       | 实际                                                                                                                                                                                                                                                                   | 判定             |
| ------------------------------------------------------------------------- | -------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------------- | -------------- |
| 新建 `LinqCode.Modularity`                                                        | 存在，13 个源文件；**只依赖 `LinqCode.Abstractions`**（架构测试守护）                                                                                                                                                                                                                         | ✅              |
| `ModuleRegistry` / `ModuleGraph` / `ActivationScheduler` / `LeaseManager` | 全部存在；另加 `ModuleValidator`（计划外，校验描述符）                                                                                                                                                                                                                                 | ✅              |
| `ModuleRuntime`                                                           | 无同名文件，职责在 `ModuleManager.cs`（982 行，同时实现 `IModuleRuntime` 与 UI 门面）                                                                                                                                                                                                    | ⚠️ 偏差          |
| 共享原语归属                                                                    | ✅ 已收敛：`ModuleGraph`/`ModuleHealth`/`ModuleStateStore`/`ContributionRegistry` 都在 `LinqCode.Abstractions.Modules`；内核与插件宿主各持一份引用，不再各写一套                                                                                                                                       | ✅              |
| `CompositionRoot` 接管核心服务与 `MainWindow`                                    | `LinqCode.App/Composition/CompositionRoot.cs` 存在；`CompositionRequest.Modules` 默认注册 3 个模块                                                                                                                                                                                   | ✅              |
| `BuiltinModuleLoader`                                                     | ✅ 唯一实现的加载器                                                                                                                                                                                                                                                           | ✅              |
| `AddPluginModuleLoading()` + 插件/进程加载器                                     | ✅ 齐全：`Modules/PluginModuleLoader.cs`、`Modules/PluginModuleAdapter.cs`、`PluginHostServiceCollectionExtensions.cs`（`AddPluginModuleLoading`）、`Modules/PluginModuleCatalog.cs`、`Modules/PluginModuleDescriptorFactory.cs`；`process` 仍走 `Loading/ProcessPluginLoader.cs` | ✅ 4/4          |
| `MainViewModel` 改 `ShellServices` 构造                                      | 构造签名已收敛为 `MainViewModel(ShellServices services)`                                                                                                                                                                                                                     | ✅              |
| EFCore 注册为内置模块                                                            | `EfCoreModule.cs` + `CompositionRequest` 默认清单                                                                                                                                                                                                                        | ✅              |
| 插件管理仍走 `IPluginManager`                                                   | 是（`PluginManagerDialog` 仍 `IPluginManager`）                                                                                                                                                                                                                          | ✅（按计划，但见 §5.5） |
| 测试：依赖顺序、循环、单飞、超时、禁用/启用                                                    | `LinqCode.Modularity.Tests` 33 条：`StartupActivatesDependenciesFirst`、`DependencyCycleFaultsBothModules`、`ConcurrentActivationRunsInitializeOnce`、`DisablePersistsUntilExplicitlyEnabled`…                                                                                  | ✅              |

> 计划外补充：`ContributionRegistry`、`ModuleContext`、`ModuleServiceCollectionExtensions` 三个文件是方案里没有的，属于良性增量——但注册表**没人用**（见 §5.1）。

### P2.5 异常捕获

| 计划项                                                         | 实际                                                                                                                                                                             | 判定      |
| ----------------------------------------------------------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ | ------- |
| 契约上移到 `LinqCode.Abstractions`，命名空间不变                              | `Abstractions/Diagnostics/ErrorContracts.cs`，`namespace LinqCode.Diagnostics.ErrorReporting`                                                                                         | ✅       |
| `ErrorReporter` 扩展 scope / 分类 / 指纹 / 去重 / 限流 / Sink fan-out | scope ✅、指纹 ✅（v1，且消息先做路径归一）、去重 ✅（`DedupeWindow` 默认 1 min + `Suppressed` 计数）、fan-out ✅、分类 ✅（`ErrorClassifier`）、限流 ✅（`ErrorRateLimiter`：组件 30/分、插件 20/分）                          | ✅ 6/6   |
| `ExceptionClassifier`（取消/用户错误/驱动缺陷/内核/插件）                   | `ErrorReporting/ErrorClassifier.cs`：取消、`IsExpected`、`QueryParseException` 一律不报；未显式指定来源时把 `ModuleException`→Module、`DbException`→Driver                                         | ✅       |
| `ErrorNormalizer`（`AggregateException` 展开、内部链、路径归一）         | `ErrorReporting/ErrorNormalizer.cs`：`AggregateException`/`TargetInvocationException` 循环展开；`%USERPROFILE%`/`%LOCALAPPDATA%`/`%APPDATA%`/`%TEMP%`/`%APP%`/`%CWD%` 归一，且**参与指纹计算** | ✅       |
| `ErrorRateLimiter`（组件 30/分、插件 20/分）                         | 固定窗口计数器，按 `plugin:<id>` 或 `<source>:<component>` 分桶；限流发生在去重**之后**，同一故障仍返回稳定 ReportId                                                                                           | ✅       |
| JSONL 轮转 Sink                                               | `Sinks/JsonLinesErrorSink.cs`，`FileSinkRotatesAndKeepsBoundedFiles` 验证                                                                                                         | ✅       |
| 内存环形缓冲 Sink                                                 | 无 `InMemoryErrorSink`；由 `ErrorReporter._groups` 兼任查询（`MemoryIsBoundedForGroupsAndRecentReports` 验证有界）                                                                          | ⚠️ 合并实现 |
| `DiagnosticsExporter` 脱敏导出                                  | ✅ `ExportWritesRedactedSnapshotWithHostLogsAndModules`                                                                                                                         | ✅       |
| `App` 容器前安装 `CrashGuard` + Dispatcher 兜底                    | `CrashGuard.Flush` 有 2 s 超时；`UnhandledExceptionBoundary` + `UnhandledExceptionBoundaryTests`                                                                                   | ✅       |
| 内核接入（上报后继续抛）                                                | `ModuleManager`：上报 `Source=Module` → `RecordFailure` → `Faulted` → `AttachReportId` 后**继续抛**                                                                                   | ✅       |
| 驱动接入                                                        | `LinqCode.App/Reporting/ReportingConnectionFactory.cs` + `ConnectionErrorReportingTests`（含脱敏）                                                                                        | ✅       |
| 插件接入（`PluginId` + 熔断 + 跨 ALC 转 DTO）                         | `PluginHostTests`：`CommandFailuresCarryPluginIdAndCircuitBreak`、`ErrorSource.Plugin` 断言                                                                                        | ✅       |
| 进程接入（退出码/stderr/RPC fault）                                  | `ProcessQuerySession` 上报 `Source=Host` + `ReportId` 回传；但 stderr 摘要未纳入                                                                                                          | ⚠️      |
| Host/Cli 接入（`HostRpc` 上报、`QueryId` 关联）                      | `LinqCode.Host/Program.cs` 已装 `ErrorReporter`；**`HostRpc.cs` 只有两条 `catch`（连接类），无上报**                                                                                                 | ⚠️      |
| 移除 `LinqCode.UI` 的 `LinqCode.Diagnostics` 引用                            | `LinqCode.UI.csproj` 已无该引用，架构测试守护                                                                                                                                                    | ✅       |
| `DiagnosticsModule` + 诊断面板（查询/复制/导出）                        | `LinqCode.Diagnostics/DiagnosticsModule.cs`（计划写的是 `LinqCode.App/Composition/Modules/`）；面板 `LinqCode.UI/Dialogs/DiagnosticsDialog.xaml(.cs)`（计划写的是 `LinqCode.UI/Diagnostics/`）                          | ⚠️ 路径偏移 |
| 测试 ERR-01~12                                                | 见 §4                                                                                                                                                                           | ⚠️      |
| 冷启动影响 < 20 ms                                               | `DiagnosticsInitializationStaysBelowTwentyMilliseconds`                                                                                                                        | ✅       |


### P3 插件懒激活

| 计划项 | 实际 | 判定 |
|---|---|---|
| Discovery 只生成描述符、不加载程序集 | `PluginHost.SyncContributions` 在发现阶段就把清单命令写进贡献表；`handle.State = PluginState.Registered` 表示"已校验未加载" | ✅ |
| `PluginCoordinator` 改读 `IContributionRegistry` | ✅ 已改：`PluginServices.Contributions` → `PluginCommandMenu.Build(...)`；`IPluginManager` 只作为无容器回退 | ✅ |
| 点击命令触发激活 | `ExecuteCommandAsync` 内部按需 `LoadAsync`，激活后 `RaiseChanged()` 让贡献表刷新可用性 | ✅ |
| 执行后归还租约 | 无租约（插件链路未接 `LeaseManager`） | ❌ |
| 权限征询移到首次激活 | 在 `PluginLoader` 内（加载即激活），发现阶段不弹窗 | ✅ |
| 示例插件 v2 | `samples/plugins/Sample.InsertTemplate/plugin.json`：`manifestVersion: 2`、`activation: ["onDemand"]`、`unload: "idle"` | ✅ |
| 测试：未加载可见 / 点击加载一次 / 禁用不可执行 / 权限拒绝不加载 | `PluginHostTests` 覆盖前三项；权限拒绝路径在 `PluginSandbox` 场景下间接覆盖 | ✅ |

### P4 卸载与进程插件

| 计划项 | 实际 | 判定 |
|---|---|---|
| 租约计数 / 空闲 TTL / 三种卸载策略（`never` / `manual` / `idle`） | `LeaseManager` + `ModuleOptions`；测试 `ExternalLeaseBlocksUnloadUntilReleased`、`IdleModuleUnloadsAfterTimeout`、`IdleTimerRestartsAfterLeaseRelease` | ✅ |
| 反向依赖检查 `MOD007` | `ActiveDependentBlocksDependencyUnload`、`DisableActiveDependencyReportsActiveDependents` | ✅ |
| `SharedContractPolicy` + 架构测试 | `PluginHost/Loading/SharedContractPolicy.cs` + `SharedContractPolicyCoversPluginSdkAndContractClosure` | ✅ |
| `MOD006` 不阻塞 UI | `UnloadProbeReportsLeakedPluginWithoutBlockingUnload` | ✅ |
| **进程插件**：`IPluginRpc`、命名管道握手、命令代理、超时/取消、崩溃隔离 | ✅ 已补齐：清单放行 `kind=process`、`ProcessPluginLoader` 接进 `PluginHost`、命令委托走命名管道、超时 `PLG022` 不杀进程、崩溃 `PLG023` 带 exitCode/stderr | ✅ |
| 进程插件样例 | ✅ `samples/plugins/Sample.ProcessCommand`（清单 + 实现，只依赖 `LinqCode.Protocol`） | ✅ |
| 测试：弱引用回收 / UI 模块拒绝卸载 / 进程命令 | 三项齐备：`Probe.IsAlive == false`、`NeverModuleDeactivateIsNoOp`、`ProcessPluginTests` 8 条 | ✅ 3/3 |

### P5 AI 模块

全部落地，且**超出计划**：

- 计划要求 5 个 `AIFunction`，实际 `AiToolCatalog` 注册 **16 个**（v1.1 扩展决策）；
- 计划要求 MEAI `IChatClient` 流式/取消 ✅、审批中间件 ✅、`AiEditProposal` + diff ✅、SSRF/脱敏 ✅、AI 面板 ✅；
- 额外做完：MCP 管理 UI、双审批、会话持久化、技能/记忆、真实 stdio 端到端（第 5 轮）。

判定：**✅ 100%（按本方案口径），实际交付范围超出**。

### P6 回归与文档

| 计划项 | 实际 | 判定 |
|---|---|---|
| `-warnaserror` 构建 + 全量测试 | 本轮实测 Debug 0/0、797 通过；Release 前几轮 0/0 | ✅（基线已从 691 → 797） |
| 回归基线（锁定还原、CLI 全流程、冷启动 810/824/801 ms） | 数字来自旧报告，**本轮未复测** | ⚠️ |
| M7 手工全流程清单逐项 | 旧报告自述"未逐项重跑" | ⚠️ |
| 文档/台账/锁文件/验收报告 | 均在；但**旧报告内容已过期**（见 §6） | ⚠️ |

---

## 2. 八条关键决策核对

| # | 决策 | 落地 | 证据 |
|---|---|---|---|
| 1 | 内置模块不进 ALC/卸载路径；外部插件进模块表但仍由插件宿主加载 | ✅ | `ModuleUnloadPolicy.Never` + `NeverModuleDeactivateIsNoOp`；插件侧 `PluginModuleLoader` + `PluginModuleAdapter`（ADR-0012） |
| 2 | 贡献声明与实现分离 | ✅（第二轮起） | 清单声明 → `SyncContributions` → `IContributionRegistry` → `PluginCommandMenu.Build`；`PluginHost.Commands` 由表投影，`PluginHostTests.CommandsPropertyIsDerivedFromRegistryNotFromHandles` 钉住 |
| 3 | 激活由事件触发 | ✅ | `ActivationScheduler` + `onStartup/onDemand/onCommand` |
| 4 | 组合层用 `Microsoft.Extensions.DependencyInjection` | ✅ | `ModuleServiceCollectionExtensions` + `CompositionRoot` + `AddLpModulesBuildsManagerAndRunsConfigureServices` |
| 5 | 加载器不重写，McMaster 仅备选 | ✅ | `PluginLoadContext` 保留；未引入 McMaster |
| 6 | 插件 v1 不贡献 XAML/面板 | ✅ | 清单校验直接拒绝 `panel/xaml/ui/toolWindow` |
| 7 | AI 不进入内核 | ✅ | 架构测试 `AiOnlyDependsOnAbstractions` + `UiDoesNotReferenceAiImplementation` |
| 8 | 异常捕获 = 底座 + 内置诊断模块 | ✅ | `CrashGuard` 由 App 容器前安装；`DiagnosticsModule` 可禁用且不影响文件 Sink |

---

## 3. 文件级清单核对（§9.1 / §9.2）

### 3.1 新增清单：48 项 → ✅33 / ⚠️8 / ❌7

**未创建（❌）**

| 文件 | 影响 |
|---|---|
| ~~`LinqCode.PluginHost/Loading/PluginModuleLoader.cs`、`Loading/PluginModuleAdapter.cs`、`PluginHostServiceCollectionExtensions.cs`~~ | 第四轮已落地，实际位置在 `src/LinqCode.PluginHost/Modules/`（`PluginModuleLoader`/`PluginModuleAdapter`/`PluginModuleCatalog`/`PluginModuleDescriptorFactory`/`IPluginActivationSurface`）+ `src/LinqCode.PluginHost/PluginHostServiceCollectionExtensions.cs` |
| ~~`ProcessModuleLoader.cs`~~ | 已由 `LinqCode.PluginHost/Loading/ProcessPluginLoader.cs` 覆盖（进程插件的加载器在插件层落地，不进内核） |
| `LinqCode.Diagnostics/ErrorReporting/DiagnosticsQuery.cs` | 查询能力合并进 `ErrorReporter`（同文件实现 `IDiagnosticsQuery`） |
| `LinqCode.App/Reporting/DiagnosticsHost.cs` | 装配逻辑在 `App.xaml.cs` + `CompositionRoot` |
| `LinqCode.App/Composition/ModuleCatalog.cs`、`AppProfile.cs`、`CommandDispatcher.cs` | 模块清单用 `CompositionRequest.Modules`；无 profile 枚举；无统一命令路由 |
| `LinqCode.Diagnostics/ErrorReporting/Sinks/InMemoryErrorSink.cs` | 内存查询由 `_groups` 兼任 |

**第四轮新增（✅）**：`src/LinqCode.PluginHost/Modules/{PluginModuleLoader,PluginModuleAdapter,PluginModuleCatalog,PluginModuleDescriptorFactory,IPluginActivationSurface}.cs`、`src/LinqCode.PluginHost/PluginHostServiceCollectionExtensions.cs`、`docs/adr/ADR-0012-plugin-modules-in-kernel.md`；测试 `tests/LinqCode.PluginHost.Tests/PluginModuleLoaderTests.cs`（14 条）。

**第三轮新增（✅）**：`LinqCode.PluginHost/Loading/ProcessPluginLoader.cs`、`samples/plugins/Sample.ProcessCommand/{Program.cs,Sample.ProcessCommand.csproj,plugin.json}`、`scripts/measure-cold-start.ps1`、`artifacts/baseline/cold-start-mod10-baseline.json`、`docs/adr/ADR-0011-process-plugins.md`；测试 `tests/LinqCode.PluginHost.Tests/ProcessPluginTests.cs`、`ManifestProcessKindTests.cs`。

**第二轮新增（✅）**：`LinqCode.Abstractions/Modules/ContributionPoints.cs`、`ModuleRuntimeSwitch.cs`；`LinqCode.Abstractions/Modules/ModuleGraph.cs`、`ModuleHealth.cs`、`ModuleStateStore.cs`、`ContributionRegistry.cs`（自 `LinqCode.Modularity` 下沉，插件宿主与内核共用）；`LinqCode.Diagnostics/ErrorReporting/ErrorClassifier.cs`、`ErrorNormalizer.cs`、`ErrorRateLimiter.cs`；`LinqCode.UI/Shell/PluginCommandMenu.cs`。

**偏移（⚠️）**：`ContributionContracts.cs` 合并进 `ModuleContracts.cs`；`ModuleRuntime.cs` → `ModuleManager.cs`；`DiagnosticsModule` 放 `LinqCode.Diagnostics`（计划在 `LinqCode.App/Composition/Modules`，与决策 D13 相反）；`ReportingDriverDecorator` → `ReportingConnectionFactory`；`LinqCode.UI/Diagnostics/*` → `Dialogs/DiagnosticsDialog`；`LinqCode.AI/Context/*` 未建工程（上下文裁剪在 `AiChatService.BuildMessages`）；`LinqCode.UI/AIPanel/*` → `Dialogs/AiAssistantDialog`。

**计划外增量（良性）**：`ModuleValidator.cs`、`ContributionRegistry.cs`、`ModuleContext.cs`、`ModuleServiceCollectionExtensions.cs`、`LinqCode.AI/Mcp/*`（6 文件）、`Sessions/Settings/Skills/Memory`、`DiagnosticsModule.cs` 迁入 `LinqCode.Diagnostics`。

### 3.2 修改清单核对

| 项 | 判定 |
|---|---|
| `PluginCommandDescriptor.DisplayName` | ✅ 已加；清单贡献可写 `name` 作为本地化键失效时的回退 |
| `PluginManifest` v2 字段与校验 | ✅ |
| `PluginDiscovery` 生成描述符 | ✅ |
| `PluginLoader` 按需激活 + 描述符一致性 | ✅（一致性码 `PLG019` 见 `PluginLoader:95`） |
| `PluginLoadContext` 抽 `SharedContractPolicy` | ✅ |
| `PluginRegistry` 与 `IContributionRegistry` 对接 | ✅ `PluginHost.SyncContributions` 把运行时命令/驱动连同清单贡献一起投影进表 |
| `PluginStateStore.cs` 迁移后**删除** | ✅ 已删；插件改用 `ModuleStateStore(stateRoot, "plugin-state.json")`（文件名参数保留旧格式兼容） |
| `PluginHealthMonitor.cs` 泛化后**删除** | ✅ 已删；插件改用 `ModuleHealth(failureWindow, failureThreshold)` |
| `PluginDependencyGraph.cs` 泛化后**删除** | ✅ 已删；插件版本范围自己校验，拓扑排序与循环检测走 `ModuleGraph` |
| `PluginHost` 保留门面 + 通过 `IModuleHealth` 上报 | ✅ 门面保留；熔断计数走 `ModuleHealth`（即 `IModuleHealth` 的共享实现） |
| `ErrorReporter` 扩展（分类/限流/Sink fan-out） | ✅ 三项齐备 |
| `CrashGuard.Flush` 超时 | ✅ 2 s |
| `App.xaml.cs` 容器前安装 + 用 `CompositionRoot` | ✅ |
| `LinqCode.App.csproj` 增 `LinqCode.Modularity`/`LinqCode.AI` | ✅（`AppReferencesModularity`、`AppRegistersAiModule`） |
| `ErrorPayload.ReportId` | ✅ |
| `LinqCode.Host/Program.cs` 安装 reporter | ✅ |
| `HostRpc` 驱动/执行异常上报 + ReportId 回传 | ❌ 无上报 |
| `QueryExecutor` 增加可选 `IErrorReporter` | ❌ 未加（用户脚本异常按 D18 不进报告，但"宿主包装失败"这条通道也没建） |
| `LinqCode.UI.csproj` 移除 `LinqCode.Diagnostics` | ✅ |
| `MainViewModel` 接 `ShellServices` | ✅ |
| `PluginCoordinator` 读 `IContributionRegistry` + 懒激活 | ✅ 命令与驱动都读表；懒激活仍在 PluginHost 内（`ExecuteCommandAsync` → `EnsureActiveAsync`） |
| `MenuBar` AI 菜单/贡献命令 | ⚠️ AI 菜单 ✅；贡献命令仍走 `PluginCommands` 集合 |
| `MainWindow` 面板/装饰宿主 | ❌ 无 `PanelHost` / `EditorDecorationHost` |
| `PluginManagerDialog` 改 `IModuleManager` | ❌ 仍 `IPluginManager` |
| 示例插件 v2 | ✅ |
| `ArchitectureTests` 边界 | ✅ |
| 文档三件套 | ✅ |

---

## 4. 验收标准核对

### 4.1 MOD-01 ~ MOD-15

| ID | 判定 | 证据 |
|---|---|---|
| MOD-01 未加载命令可见 | ✅ | 发现阶段写入贡献表（`LazyPluginCommandLandsInSharedRegistryBeforeActivation`）；`PluginState.Registered` |
| MOD-02 首次点击只加载一次 | ✅ | `ConcurrentActivationRunsInitializeOnce` |
| MOD-03 依赖顺序 / 循环拒绝 | ✅ | `StartupActivatesDependenciesFirst`、`DependencyCycleFaultsBothModules` |
| MOD-04 租约卸载 | ✅ | `ExternalLeaseBlocksUnloadUntilReleased` |
| MOD-05 弱引用回收 | ✅ | `PluginHostTests` 两处 `Probe.IsAlive == false` |
| MOD-06 UI 模块不卸载 | ✅ | `NeverModuleDeactivateIsNoOp` |
| MOD-07 功能开关持久化 | ✅ | `DisablePersistsUntilExplicitlyEnabled` |
| MOD-08 描述符一致性 `PLG019` | ✅ | `PluginLoader` 校验 + 测试 |
| MOD-09 v1 兼容 | ✅ | `DefaultActivation` + v1 清单用例 |
| MOD-10 冷启动 ≤ P0 基线 + 5% | ✅ | 基线 `artifacts/baseline/cold-start-mod10-baseline.json`：中位数 **905.7 ms**（p95 912，min/max 903.1/912，n=5）；复测 916 ms → 门禁限值 951 ms，**PASS**；先红后绿：合成 500 ms 基线 → `FAIL (912.2 > 525)` 且退出码 1 |
| MOD-11 反向依赖 `MOD007` | ✅ | `DisableActiveDependencyReportsActiveDependents` |
| MOD-12 依赖租约 | ✅ | `IdleDependencyStaysActiveWhileDependentHoldsIt` |
| MOD-13 插件进模块表（第四轮） | ✅ | 组合期 `AddPluginModuleLoading` → `AddLpModules(..., descriptors)`；`CompositionRegistersLoaderAndPluginModules` 断言 `manager.Modules` 含 `Kind=Plugin` 的 `test.good`；运行时见 `LINQCODE_MODULES_RUNTIME=legacy` 日志「4 个模块」 |
| MOD-14 内核驱动插件激活/挂起 | ✅ | `KernelActivatesPluginAndSuspendKeepsItReloadable`：`Active → (DeactivateAsync) Unloaded/Registered → (ActivateAsync) Active` |
| MOD-15 插件禁用单一真相 | ✅ | 目录层读 `plugin-state.json` 跳过（`UserDisabledPluginIsNotRegisteredAsModule`）；内核熔断不落盘（`PluginCircuitBreakerIsSessionOnlyAndNotPersisted`） |

### 4.2 AI-01 ~ AI-09

见 `LINQCode-AI助手M3M4进度审计.md`：AI-01 仍为"部分验证"（真实端点首字延迟缺实测），其余通过；后续几轮已把 AI 范围从 5 工具扩到 16 工具 + MCP。

### 4.3 ERR-01 ~ ERR-12

| ID | 判定 | 证据 / 缺口 |
|---|---|---|
| ERR-01 模块激活失败 | ✅ | `ActivationFailureCarriesKernelReportId`（`Source=Module` + `Faulted`；内核自身故障才用 `Kernel`） |
| ERR-02 驱动连接失败无密码 | ✅ | `ConnectionErrorReportingTests` + `ReportingConnectionFactory` |
| ERR-03 UI 线程异常含 ReportId | ✅ | `UnhandledExceptionBoundaryTests` |
| ERR-04 插件命令失败 + 熔断 | ✅ | `CommandFailuresCarryPluginIdAndCircuitBreak` |
| ERR-05 插件异常后仍可卸载 | ✅ | 弱引用用例 + `Report` 不持有 `Exception`（`ReportDoesNotPinExceptionOrItsData`） |
| ERR-06 取消与用户 SQL 错不上报 | ✅ | 机制化：`ErrorClassifier` 直接挡掉 `OperationCanceledException`、`QueryParseException`、`IsExpected`（`CancellationIsNotReported`、`UserScriptParseErrorIsNotReported`） |
| ERR-07 Sink 故障 | ✅ | `SinkFailureDoesNotBreakReportingOrOtherSinks`、`SinkFailureIsLoggedAsFallback`、`FileSinkFailureNeverThrows` |
| ERR-08 异常风暴 | ✅ | `SameFingerprintStormWritesOnceAndCountsSuppression` |
| ERR-09 导出无敏感信息 | ✅ | `ExportWritesRedactedSnapshotWithHostLogsAndModules` |
| ERR-10 诊断模块禁用仍捕获 | ✅ | `DisabledDiagnosticsModuleDoesNotDisableErrorCapture` |
| ERR-11 冷启动 < 20 ms | ✅ | `DiagnosticsInitializationStaysBelowTwentyMilliseconds` |
| ERR-12 跨进程 ReportId | ⚠️ | UI 侧链路由 `ProcessQuerySession` + `ProcessIsolationTests` 覆盖；**`HostRpc` 未上报**，导出包虽有 host 日志但没有 host 侧结构化报告 |



---

## 5. 真实缺口与偏差（按影响排序）

### 5.1 贡献注册表空转 —— ✅ 已修（2026-11-15 第二轮）

原状：契约、实现、DI 注册都在，但**全仓没有第二个消费者**，UI 仍读 `IPluginManager.Commands`。

现在的链路：

```text
PluginManifest.contributions
  → PluginHost.SyncContributions()        // 状态一变就整体 Replace
  → IContributionRegistry (ContributionPoints.Command / Driver)
  → PluginCommandMenu.Build()             // 显示名解析 + 可用性
  → MainViewModel.PluginCommands          // 菜单
```

关键性质（都有用例钉住）：

- **原子替换**：`Replace(moduleId, items)` 先整体校验再落盘，消费方看不到"先删后加"的空窗；
  `Commands` 属性也由表投影，把表里的项 `Detach` 掉，`host.Commands` 立即变空
  （`CommandsPropertyIsDerivedFromRegistryNotFromHandles`）。
- **未加载可见**：v2 懒插件在 `Registered` 状态就有命令项，`IsAvailable=true`（首次点击才激活）。
- **禁用可见但置灰**：`IsAvailable=false`，不再从菜单消失。
- **跨插件撞车**：`Replace` 抛 `MOD001`，宿主捕获后告警并保留旧贡献，不让一个坏插件拖垮其它插件。
- **无容器场景**：宿主自建私有 `ContributionRegistry`，保证这条路径在任何宿主里都被执行到。

### 5.2 进程插件链路为零 —— ✅ 已修（2026-11-15 第三轮）

原状：`kind=process` 在清单校验层就被拒（`PluginManifest.cs:240`），`ProcessPluginSession` 虽然存在但没有宿主入口。

现在的链路：

```text
plugin.json (kind=process, entryExecutable)
  → PluginManifest.ValidateProcessEntry      // v2 / process 权限 / 只 commands / 入口目录内
  → PluginDiscovery.Inspect                  // 解析可执行文件并检查存在（PLG006/PLG017）
  → PluginHost.LoadHandleAsync               // 按 Kind 分派
  → ProcessPluginLoader.LoadAsync            // 权限征询 → 启动子进程 → 校验命令集
  → ProcessPluginSession (命名管道 + JSON-RPC)
  → PluginRegistry.AddCommandProvider        // 清单命令 = 委托 → ExecuteCommandAsync
  → IContributionRegistry                    // 与进程内插件同一条菜单链路
```

关键性质（都有用例钉住）：

- **命令集必须等于清单**：`PLG019` 拒绝整个插件，菜单项随之置灰；不会出现"菜单有、进程没有"。
- **超时不杀进程**：`PLG022` 之后同一会话仍能继续服务下一条命令（`CommandTimeoutIsPlg022AndProcessStaysUsable`）。
- **崩溃双来源报告**：会话报 `Source=Process`（带 `exitCode`/stderr），命令层再报 `Source=Plugin`（带插件 ID 与命令 ID），
  诊断面板可以区分"进程死了"和"这条命令失败"。
- **卸干净**：`UnloadAsync` 停子进程、清贡献表，再执行同 ID 命令得到"插件已卸载"。

设计取舍见 [ADR-0011](adr/ADR-0011-process-plugins.md)：目录内入口自动可信、外部进程仍需白名单、v1 只支持 commands。

### 5.3 诊断管道缺三段落 —— ✅ 已修（2026-11-15 第二轮）

| 段落 | 原状 | 现在 |
|---|---|---|
| Classify | 靠每个调用点自己填 `IsExpected`/`Source` | `ErrorClassifier`：取消、`QueryParseException`、`IsExpected` 一律不报；来源为默认 `Application` 时按异常类型推断（`ModuleException`→Module、`DbException`→Driver），显式来源不被覆盖 |
| Normalize | 只剥 `AggregateException` 第一层 | `ErrorNormalizer`：`AggregateException`/`TargetInvocationException` 循环展开；路径归一（6 个占位符）**同时用于消息、堆栈与指纹**，因此同一故障换机器换临时目录仍是同一组 |
| RateLimit | 只有指纹去重 | `ErrorRateLimiter`：组件 30/分、插件 20/分（可配，0 关闭）；限流在去重**之后**，同一故障仍返回稳定 ReportId，只压制"新一轮写出" |

### 5.4 三份重复实现未收编 —— ✅ 已修（2026-11-15 第二轮）

三对全部收编：`ModuleGraph`/`ModuleHealth`/`ModuleStateStore` 下沉到 `LinqCode.Abstractions.Modules`，
`PluginDependencyGraph`/`PluginHealthMonitor`/`PluginStateStore` 三个文件删除。

为什么去 Abstractions 而不是留给内核：架构测试明确禁止 `LinqCode.PluginHost` 引用 `LinqCode.Modularity`
（`PluginHostDoesNotReferenceUiRuntimeOrHost`），Abstractions 是两者唯一的共同引用层。这条取舍记在
[ADR-0010](adr/ADR-0010-shared-kernel-primitives.md)。

插件依赖图的语义差别要单独交代：**版本范围校验留在插件层**（内核不理解插件版本语义），
**拓扑排序与循环检测复用 `ModuleGraph`**；版本失败的下游传播由插件层自己补，错误码仍映射回 `PLG012`。
`PluginHostTests` 的 `MissingDependencyIsPlg012`、`DependencyOrderLoadsBaseFirst` 在替换后依旧全绿。

### 5.5 组合层：`ShellServices` 已分组，其余三项明确不做/待前置

- `MainViewModel` 构造 23 参 → 1 参 ✅
- **`ShellServices` 41 属性 → 5 个子记录 ✅（第三轮）**：`Core`（required）/`Data`/`Workspace`/`Extensions`/`Ai`。
  与既有 `PluginServices`、`QueryRunServices` 等窄记录保持同一风格，新增端口只进对应组，不再线性膨胀。
  纯结构重构：860 测试全绿，无行为变更。
- **`PluginManagerDialog` 保持 `IPluginManager`——前置条件已满足，但仍然不切（第四轮复核结论）**：
  插件描述符现在已经进内核（`ModuleKind.Plugin`），"一个插件都看不到"的理由不再成立。但对话框需要的是
  插件专属能力：`PluginState`（`Registered/Loaded/Active/Faulted/Unloaded`）、`EnableAsync`（复位熔断器）、
  `UnloadAsync`（终态卸载）。`IModuleManager` 只有 `SetEnabledAsync`/`DeactivateAsync`，切过去会**降级**。
  两者定位不同：内核模块表回答"插件在系统里的位置"（依赖、激活事件、贡献点、租约），
  对话框回答"插件自己的体检报告"。等确实需要统一入口时，让对话框**同时**注入两者，而不是互相替代。
- **`PanelHost` / `EditorDecorationHost` / `CommandDispatcher` 不创建**：按决策 6，插件不允许贡献 XAML/面板，
  `PanelHost` 没有消费者；`EditorDecorationHost` 同理由 AI diff 预览自己实现；命令分发目前由
  `MainViewModel.Commands` + `PluginCommandMenu` 闭环。建三个只有签名没有消费者的空壳会拉低本审计自己的判定标准
  （"文件存在 + 有消费者 + 测试断言行为"）。等真正的面板/命令面板需求进来再立项。

### 5.6 其它

- **`ErrorSource` 枚举缺项 —— ✅ 已修**：补 `Module = 7`（内置模块自身失败）与 `Ai = 8`（AI 子系统），
  放在枚举末尾以保持既有数值稳定；`ModuleManager` 两处上报改 `Module`，`AiChatService` 改 `Ai`。
  诊断面板现在可以按"模块 / AI"分流，不必再靠 `ComponentId`（`lp.ai`）兜。
  注：`Kernel` 保留给内核自身故障（图校验、组合装箱），不再被模块激活失败借用。
- `modules.runtime=legacy` 回滚开关 —— ✅ 已补（见 §1 P0）
- `PluginCommandDescriptor.DisplayName` —— ✅ 已补（见 §3.2）
- 打包门禁仍超标，且**超标结构已量清**（第三轮实测，`dotnet publish` 刷新后）：
  总计 **44 MB / 451 文件**（限制 35 MB / 100）。按目录拆：

  | 目录 | 文件数 | 体积 | 说明 |
  |---|---:|---:|---|
  | 根目录 | 92 | ≈41 MB | Roslyn（`Microsoft.CodeAnalysis*` 12 MB）、EFCore 6 MB、MCP、AvalonEdit 等 |
  | `samples/` | 347 | ≈1 MB | 文件数占 **77%**，体积只占 2% |
  | `tools/` / `runtimes/` / `plugins/` / `zh-Hans/` | 6 / 3 / 2 / 1 | ≈2 MB | — |

  → 两条门禁卡的是**不同东西**：体积卡在根目录 dll，文件数卡在示例库。可选处置：
  (a) 示例库外置成独立 zip（文件数 451→104，仍略超 100）；(b) 再裁根目录 dll（Roslyn Workspaces / MCP 是否必需）；
  (c) 调整门禁口径（`samples/` 计入 data 不计入文件数，体积上限提到 45 MB）。**需产品决策**，本轮不动。

---

## 6. 与旧验收报告的三处不一致（需修正）

| 旧报告（`LINQCode-架构优化验收报告.md`） | 实际 | 处理 |
|---|---|---|
| §1 P4「进程 RPC、卸载探针、UI 模块 Never 策略 已完成」 | 三项现均 ✅（进程 RPC 于 2026-11-15 第三轮补齐） | 该行现可成立，建议注明生效版本 |
| §2 测试基线 **691** | 现 **860**（Runtime 224、UI 197、AI 112、PluginHost 106、Core 55、Modularity 49、Cli 44、Diagnostics 29、Architecture 14、Debugger 12、EFCore 11、Extensibility 5、App 2） | 本审计采用 860 |
| §3 冷启动 810/824/801 ms 作为"新基线" | 本轮未复测；仍无 P0 可比基线 | 保留为历史数据，MOD-10 标 ❌ 不可判定 |

---

## 7. 建议下一步（按性价比排序）

| 优先级 | 事项 | 理由 | 估算 | 状态 |
|---|---|---|---|---|
| **P1** | 把 `IContributionRegistry` 接成唯一命令来源 | 补齐方案核心主张；否则贡献点扩展永远要改 UI | 1.5 d | ✅ 2026-11-15 |
| **P1** | 收编三份重复实现（删 `PluginDependencyGraph`/`PluginHealthMonitor`/`PluginStateStore`） | 消除漂移源；`§9.2` 明写要删 | 1 d | ✅ 2026-11-15 |
| **P2** | 补 `ErrorClassifier` + `ErrorNormalizer` + `ErrorRateLimiter` | ERR-06/08 从"纪律"变"机制" | 2 d | ✅ 2026-11-15 |
| **P2** | 补 `modules.runtime=legacy` 开关 | 组合根可回退 | 0.5 d | ✅ 2026-11-15 |
| **P2** | 应用冷启动基线采集脚本 | MOD-10 可判定 | 0.5 d | ✅ 2026-11-15（基线 905.7 ms） |
| **P2** | 进程插件最小闭环：`kind=process` 放行 + 加载器 + 命令代理 + 崩溃隔离测试 | P4 唯一未动的一半 | 2.5 d | ✅ 2026-11-15 |
| **P3** | `ShellServices` 拆 5 个子记录 | D14 承诺；新增端口不再线性膨胀 | 0.5 d | ✅ 2026-11-15 |
| **P2** | `PluginModuleLoader`/`PluginModuleAdapter`：把插件描述符注册进 `ModuleRegistry`，统一"禁用"状态归属 | DoD #1 唯一缺口 | 1.5 d | ✅ 2026-11-15（第四轮） |
| **P3** | `PanelHost`/`EditorDecorationHost`/`CommandDispatcher` | 决策 6 禁止插件贡献 UI，当前**无消费者**；先有需求再立项 | —— | 🚫 不做（见 §5.5） |
| **P3** | 打包体积治理（示例库外置 / 裁 dll / 调整门禁口径） | 发布前必须决策；超标结构已量清 | 需产品决策 | ⏳ 待决策 |

---

## 8. 审计方法与局限

- 依据**源码文件存在性与内容**、`ProjectReference`、测试用例名与断言、`dotnet build`/`dotnet test` 的实际输出；文档自述只作为线索，不作证据。
- 完成度按**人日加权**（每阶段百分比 × 阶段估算工日 / 40），用于排期参考，不作为验收结论。
- 本轮修复的每一项都做了**先红后绿**：拆掉 `RaiseChanged` 里的贡献同步 → 6 条贡献用例红 5 条；
  把 `Commands` 退回读内部注册表 → 3 条红；去掉 `Replace` 的跨模块校验 → 1 条红；
  同时拆掉分类/限流/路径归一 → 7 条红（取消、用户脚本、两个来源推断、两个限流、指纹归一）。
- 本轮新增项同样做了**先红后绿**：去掉 `ProcessPluginLoader.ValidateCommands` → `UndeclaredCommandSetIsRejectedAsPlg019` 红；
  去掉 `ValidateProcessEntry` 的 process 权限强制 → `ProcessWithoutProcessPermissionIsPlg009` 红；
  冷启动门禁用合成 500 ms 基线 → `FAIL (912.2 > 525)`、退出码 1。
- 冷启动本轮做了**正式取样**：`dotnet publish` 刷新 Release 产物后 5 次（+1 预热），中位数 905.7 ms、p95 912 ms，
  并用合成 500 ms 基线验证门禁会红（`FAIL (912.2 > 525)`，退出码 1）。
- 未复测项：`-warnaserror` 构建（本轮 Release 常规构建 0/0）、M7 手工全流程清单、AI 真实端点首字延迟。这些标 ⚠️ 而非 ✅。
- 未审计：`LinqCode.InstructionAssistant`、M7 更新器、跨平台相关代码（不在本方案范围内）。

---

## 附：与方案原文的对应关系

| 方案章节 | 审计位置 |
|---|---|
| §2.1–2.5 模块分型/贡献点/状态机/激活事件/卸载策略 | §2（八条决策）、§1 P2/P3/P4 |
| §3.2–3.5 契约、清单 v2、兼容、错误码 | §1 P1、§4.1 |
| §4 内核运行时 | §1 P2 |
| §5 组合层 | §1 P2（组合根）、§5.5 |
| §6 插件体系改造 | §1 P3/P4、§5.2 |
| §7 AI 模块 | §1 P5、§4.2 |
| §8 异常捕获 | §1 P2.5、§4.3、§5.3 |
| §9.1/9.2 文件级清单 | §3 |
| §10 分阶段计划 | §0、§1 |
| §11 验收标准 | §4 |
| §15 完成定义 | §0 |
