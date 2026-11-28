# ADR-0012 插件作为模块：描述符进内核，生命周期仍归插件宿主

- 状态：已采纳（2026-11-15）
- 关联：[插件规范](../LINQCode-插件规范.md) §4.6、[内核组合插件优化方案](../LINQCode-内核组合插件优化方案.md) §3.2 / §6.1、P2/P4
- 关联 ADR：[ADR-0010 共享内核原语](ADR-0010-shared-kernel-primitives.md)、[ADR-0011 进程插件](ADR-0011-process-plugins.md)

## 背景

模块内核（`LinqCode.Modularity`）与插件宿主（`LinqCode.PluginHost`）长期是两条平行线：

- 内核的模块表只有内置模块（EFCore / 诊断 / AI），插件在里面**根本不存在**；
- 插件宿主自己有一张句柄表、自己的熔断器、自己的 `plugin-state.json`；
- 于是"插件禁用"有两个可能的真相，卸载探针（`ProbeUnloadAsync`）只对
  `ModuleKind.Plugin` 生效却永远等不到真正的插件，`DiagnosticsExporter` 导出的模块清单里看不到插件。

方案 §3.2 早就写明「外部插件**不实现** `IModule`，由 `LinqCode.PluginHost` 内的 `PluginModuleAdapter`
做映射」，但直到本轮之前 `PluginModuleLoader`/`PluginModuleAdapter` 都不存在（DoD #1 唯一缺口）。

硬约束：架构测试 `PluginHostDoesNotReferenceUiRuntimeOrHost` 禁止 `LinqCode.PluginHost` 引用 `LinqCode.Modularity`，
`ModularityOnlyDependsOnAbstractions` 禁止 `LinqCode.Modularity` 引用插件实现。两端只能在
`LinqCode.Abstractions.Modules` 的契约上相会。

## 决策

### 1. 描述符在**组合期**一次性进内核，不在容器构建后追加

`ModuleManager` 在构造时把 `ModuleRegistry.All` 拍成 `_entries` 快照，`ModuleGraph` 也是构造期快照。
因此插件描述符必须在容器构建**之前**交给 `AddLpModules(..., additionalDescriptors)`。

做法：组合根先算出一份纯配置 `PluginHostOptions`（扫描根/签名锚/宿主版本），
用 `AddPluginModuleLoading(options, reservedIds)` 扫一遍目录（**只读 plugin.json，不加载程序集**），
把得到的描述符连同内置模块一起注册。容器建好后，插件宿主再用 `with` 补上日志/上报/贡献表。

代价：启动时多扫一次插件目录（一次 `Directory.EnumerateDirectories` + N 次小文件读取）。
收益：不用给 `ModuleManager` 加"运行期注册"这条会破坏快照语义的旁路。

### 2. 插件不实现 `IModule`，由适配器承担

| 内核概念 | 插件侧对应 |
|---|---|
| `IModuleLoader.LoadAsync` | `PluginModuleLoader`：只构造 `PluginModuleAdapter`，不碰程序集 |
| `IModule.InitializeAsync` | `IPluginActivationSurface.ActivateForModuleAsync` → 宿主 `EnsureActiveAsync` |
| `IModule.ShutdownAsync` | `IPluginActivationSurface.SuspendForModuleAsync` → 退回 `Registered` |
| `IModuleLoader.Detach` | 空实现（挂起已在 `ShutdownAsync` 完成） |
| `ModuleDescriptor.SourcePath` | 插件目录；内核先于发现调用时用它补一次发现 |

适配器**不注册贡献**：插件贡献由 `PluginHost.SyncContributions` 写进同一张
`IContributionRegistry`，两边都写会互相覆盖。

失败转换：插件侧失败 → `ModuleException(ModuleErrorCodes.ActivationFailed)`，
原始 `PLG` 码放进 `exception.Data["PluginErrorCode"]`，`ReportId` 一并透传。
这样内核只认 MOD 段位，诊断面板仍能追到"是权限被拒还是初始化崩了"。

### 3. 内核卸载 ≠ 插件卸载（新增 `SuspendForModuleAsync`）

`IPluginManager.UnloadAsync` 是**终态**：写进 `_unloaded` 集合，本次运行内不再加载。
把它接到 `idle` 卸载策略上会直接坏掉——内核按空闲 TTL 卸载后，下次激活永远失败。

所以新增 `SuspendForModuleAsync`：停插件、卸 ALC/子进程、状态回 `Registered`（贡献表保留但置灰）。
`idle` 策略因此可以安全地作用在插件上。

用户级 `UnloadAsync`/`DisableAsync` 语义不变，仍只由 `IPluginManager` 触发。

### 4. "禁用"的持久化真相只有一份：`plugin-state.json`

- 用户禁用/启用 → `PluginHost` 写 `plugin-state.json`；
- 插件目录层（`PluginModuleCatalog`）读同一个文件，**已禁用的插件不进模块表**——
  否则内核会给它一个 `Registered` 的假状态，和插件对话框里的 `Disabled` 打架；
- 内核的失败熔断对 `ModuleKind.Plugin` **只做本会话内禁用，不落盘**。
  原来那行 `_stateStore.SetDisabled` 已删除：写第二份状态会让重启后内核说"禁用"、
  宿主照旧加载，两边互相打脸。

### 5. ID 冲突与自依赖在目录层挡掉

- 插件 ID 与内置模块 ID 相同 → 跳过并记 `PluginModuleSkip`（内置优先）；
- 插件声明依赖自身 → 跳过（`ModuleValidator` 会整表拒，不能因为一个坏插件让主窗口起不来）；
- 单个插件无效 → 只记 skip，其余照常注册。

## 备选方案

| 方案 | 否决理由 |
|---|---|
| 让插件 SDK（`LinqCode.Extensibility`）直接实现 `IModule` | 插件作者被迫引用内核；`LinqCode.Extensibility` 的稳定契约会被内核演进绑死 |
| `LinqCode.Modularity` 引用 `LinqCode.PluginHost` 做加载 | 违反单向依赖；内核会认识插件清单、权限、ALC 这些具体概念 |
| 给 `ModuleManager` 加运行期 `Register` | 模块表/依赖图都是构造期快照，运行期注册要同时重建图、状态机、空闲计时器，收益不抵风险 |
| 把 `UnloadAsync` 直接映射成 `IModule.ShutdownAsync` | 终态语义会毒死 `idle` 策略（见决策 3） |
| 内核熔断继续写 `modules-state.json` | 与 `plugin-state.json` 形成双真相（见决策 4） |

## 后果

- 模块表、依赖图、卸载探针、诊断导出**第一次看见插件**：`lp.*` 内置模块与
  `sample.insert-template` 这类插件在同一张表里。
- 插件依赖进入 `ModuleGraph`：循环/缺失依赖会被内核判 `MOD003`/`MOD002`，
  与插件宿主的 `PLG012` 口径并存（宿主仍负责版本范围，内核不懂插件版本语义）。
- 冷启动多一次目录扫描；实测模块数 3 → 4、冷启动中位数未变化（见运维手册 §5.1 基线）。
- `PluginManagerDialog` **保持** `IPluginManager`：它需要的是插件专属动作
  （启用/禁用/卸载）与 `PluginState`，切到 `IModuleManager` 会丢掉这些能力；
  内核模块表是"插件在系统里的位置"，对话框是"插件自己的体检报告"，两者不互相替代。

## 证据

| 判定 | 证据 |
|---|---|
| 描述符映射 | `PluginModuleLoaderTests.DescriptorMirrorsManifestFields` / `V1ManifestBecomesStartupModule` / `ProcessPluginAlsoEntersModuleTable` |
| 目录层过滤 | `InvalidManifestIsSkippedInsteadOfFailingTheCatalog` / `IdCollidingWithBuiltinModuleIsSkipped` / `SelfDependencyIsSkipped` / `UserDisabledPluginIsNotRegisteredAsModule` / `DisabledHostProducesEmptyCatalog` |
| 内核驱动激活与挂起 | `KernelActivatesPluginAndSuspendKeepsItReloadable`（Active → Unloaded → Active 往返） |
| 懒激活不被内核强行拉起 | `LazyPluginStaysRegisteredAtStartup` |
| 失败转换 | `PermissionDenialFaultsModuleAndKeepsPluginCode`（`MOD006` + `Data["PluginErrorCode"]=PLG009`）、`FaultedPluginIsReportedToDiagnosticsOnce`（`Source=Plugin` 与 `Source=Module` 各一条） |
| 组合接线 | `CompositionRegistersLoaderAndPluginModules`（走 `AddPluginModuleLoading` + `AddLpModules`，不手工注册 `IModuleLoader`） |
| 熔断不落盘 | `ModuleManagerTests.PluginCircuitBreakerIsSessionOnlyAndNotPersisted` |
| 运行时 | `LINQCODE_MODULES_RUNTIME=legacy` 日志从「3 个模块保持 Registered」变为「4 个」 |
