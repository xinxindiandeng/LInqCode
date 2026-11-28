# 内核 + 组合 + 插件 架构优化方案（可落地版）

> 状态：评审稿  
> 日期：2026-11-14  
> 适用：`LinqCode.sln`（.NET 10 / WPF）  
> 目标版本：0.2.0 架构基线  
> 关联文档：[编程与架构规范](LINQCode-编程与架构规范.md)、[插件规范](LINQCode-插件规范.md)、[阶段功能与验收标准](LINQCode-阶段功能与验收标准.md)、[架构增强设计](LINQCode-架构增强设计.md)

---

## 0. 一页结论

保留“内核 + 组合 + 插件”三层方向，但内核要收缩为**注册表 + 调度器**，不再承载所有模块的加载与卸载。模块按三型拆分：

| 类型 | 加载 | 卸载 | 典型对象 |
|---|---|---|---|
| 内置模块 Builtin | 默认 ALC，编译期注册 | 不卸载，功能开关控制 | 驱动、AI、调试、插件管理、UI 面板 |
| 外部插件 Plugin | 每插件 collectible ALC | 空闲/手动，且仅限无 UI 依赖 | 第三方命令、驱动、渲染器、语言 |
| 进程模块 Process | 独立进程 + JSON-RPC | 进程退出 | 不可信插件、AI 生成插件、外部工具 |

八条关键决策：

1. **内置模块不进入 ALC/卸载路径**，避免 WPF 绑定钉住可卸载上下文。
2. **贡献点声明与实现分离**：清单只读元数据，未加载即可展示菜单/设置；首次使用再激活。
3. **激活由事件触发**（命令、面板、连接、语言、启动），而不是只靠 eager/hot/lazy 枚举。
4. **组合层使用 `Microsoft.Extensions.DependencyInjection`**，模块只提供 `ConfigureServices / Initialize / Shutdown`。
5. **加载器不重写**：保留现有 `PluginLoadContext` 与权限/健康/卸载测试，先抽共享契约策略；McMaster 仅作 PoC 备选。
6. **插件 v1 不允许贡献 XAML/面板**，只允许命令、驱动、渲染器、语言；设置、面板与编辑器装饰仅内置模块可用。
7. **AI 不进入内核**：`LinqCode.AI` 是内置模块，内部用 `Microsoft.Extensions.AI` 实现 Provider/工具循环，契约放 `LinqCode.Abstractions`，UI 只依赖契约。
8. **异常捕获不能做成纯模块**：采用“始终在线的基础设施层 + 负责策略/UI 的内置诊断模块”。捕获入口必须先于内核和模块运行时安装，否则内核启动失败、插件激活失败都抓不到；模块只负责查询、面板、导出和留存策略。

预期成本：单人约 40 人日（不含 M7 更新器/跨平台）。其中契约冻结约 4 天、内核与组合约 18 天、异常捕获约 6 天、AI 约 10 天、回归与文档约 2 天。收益：内置功能不再走插件生命周期，插件未加载即可见贡献，组合根从“逐项 new”收敛为“模块清单 + 容器”，内核/驱动/应用/插件异常进入同一上报通道，AI/MCP/更多助手按模块接入而不改内核。

---

## 1. 现状盘点

### 1.1 已有能力

| 能力 | 现状 | 位置 |
|---|---|---|
| 清单解析与静态校验 | 已有 id/version/apiVersion/entry/capabilities/permissions/dependencies/requires/signature | `src/LinqCode.PluginHost/PluginManifest.cs` |
| 发现 | 单层目录、重复 ID、数量/体积上限、路径逃逸校验 | `src/LinqCode.PluginHost/Discovery/PluginDiscovery.cs` |
| 隔离加载 | 每插件 collectible ALC、`AssemblyDependencyResolver`、共享程序集列表 | `src/LinqCode.PluginHost/Loading/PluginLoadContext.cs` |
| 权限 | 权限征询、授权持久化、文件/HTTP/进程/剪贴板受限上下文 | `src/LinqCode.PluginHost/Permissions/`、`Loading/PluginContext.cs` |
| 依赖 | 版本范围、拓扑排序、循环检测 | `src/LinqCode.PluginHost/Loading/PluginDependencyGraph.cs` |
| 健康 | 连续失败熔断、自动禁用 | `src/LinqCode.PluginHost/Health/PluginHealthMonitor.cs` |
| 异常兜底 | `Dispatcher`/`AppDomain`/`Task` 兜底、ReportId、1 分钟去重 | `src/LinqCode.Diagnostics/ErrorReporting/` |
| 卸载 | `Unload()` + `WeakReference` 探测 | `src/LinqCode.PluginHost/PluginHost.cs` |
| 进程白名单 | 插件只能启动白名单可执行文件 | `src/LinqCode.PluginHost/Loading/PluginProcessHost.cs` |
| 进程通信基础设施 | `StreamJsonRpc` + 命名管道，已有 Host 进程复用 | `src/LinqCode.Runtime/Execution/ProcessQuerySession.cs`、`src/LinqCode.Host/HostRpc.cs` |
| UI | 插件管理对话框、插件命令二级菜单 | `src/LinqCode.UI/Dialogs/PluginManagerDialog.xaml.cs`、`Shell/MenuBar.xaml` |

### 1.2 关键缺口

| 缺口 | 影响 | 证据 |
|---|---|---|
| 贡献只能在 `InitializeAsync` 注册 | 插件未加载时菜单为空；UI 必须先激活才能知道插件存在 | `Loading/PluginContext.cs:94`、`Loading/PluginRegistry.cs:107` |
| 没有内置模块模型 | 内置功能只能继续堆在 `App.xaml.cs` 和 `MainViewModel` | `src/LinqCode.App/App.xaml.cs:164`、`Shell/MainViewModel.cs:71` |
| 没有激活事件 | 只能整包加载或整包禁用，无法“点命令才加载” | `PluginHost.LoadAllAsync` 全量加载 |
| 共享程序集列表硬编码 | 新增契约程序集容易漏，导致类型不统一 | `Loading/PluginLoadContext.cs:11` |
| 无 UI 绑定卸载策略 | 统一“可卸载”承诺无法兑现，WPF 绑定会阻止回收 | `PluginHost.cs:295`、`PluginDescriptor.CanUnload` |
| 组合根手工组装 | 新增功能继续扩构造参数，难以测试和复用 | `MainViewModel` 23 参构造 |
| AI 完全未实现 | M8 全部缺口 | `src/LinqCode.AI/LinqCode.AI.csproj` 只有项目壳 |
| 异常捕捉分散 | 内核/驱动/UI/插件各自 catch，插件错误只写日志，无来源标签、无查询、无导出 | `App.xaml.cs:380`、`PluginHost.cs:350`、`PluginCoordinator.cs:118` |
| 无统一贡献注册表 | UI 分别读取命令/驱动/语言，无法按贡献点统一懒加载 | `PluginCoordinator.cs:78` |

### 1.3 不可破坏的约束

- `LinqCode.Core` 不引用任何项目。
- `LinqCode.UI` 只引用 `Abstractions/Protocol/Localization/Platform.Abstractions`，不得引用 `Runtime/Host/PluginHost/Extensibility/Debugger`。目标状态不引用 `LinqCode.Diagnostics` 实现；异常契约上移到 `LinqCode.Abstractions` 后，P1 移除该引用并由架构测试守护。
- `LinqCode.Extensibility` 不得引用 `LinqCode.UI/LinqCode.Host/LinqCode.Runtime/LinqCode.AI`。
- `LinqCode.App` 是唯一组合根。
- 冷启动预算：输入可用 < 2.5 s（AC-APP-01）。
- 插件规范：进程内插件无法真正沙箱化，强隔离走进程外。
- 插件权限默认拒绝，首次加载征询。

---

## 2. 目标架构

```text
LinqCode.App / Composition
  ├─ CompositionRoot（ServiceCollection、profile、生命周期）
  ├─ ModuleCatalog（内置模块清单）
  ├─ DiagnosticsModule / AiModule（内置模块入口）
  └─ GUI / CLI / Host profile

LinqCode.Modularity（内核运行时，薄）
  ├─ ModuleRegistry        注册表：模块 + 贡献描述符
  ├─ ModuleGraph           依赖图 + 拓扑排序 + 环检测
  ├─ ActivationScheduler   事件触发、单飞、超时、状态机
  ├─ LeaseManager          租约、空闲 TTL、静默
  ├─ ModuleStateStore      禁用/卸载状态持久化
  └─ ModuleHealth          失败熔断

LinqCode.Diagnostics（异常底座，始终在线）
  ├─ IErrorReporter / ErrorContext / ErrorReport
  ├─ Classify / Normalize / Redact / Fingerprint / RateLimit
  └─ Sinks（JSONL + 内存环形缓冲）

LinqCode.PluginHost（外部插件适配器）
  ├─ Discovery / Manifest v2
  ├─ ALC Loader（保留现有实现）
  ├─ PermissionBroker
  └─ ProcessPluginHost（后续）

LinqCode.UI（通用贡献宿主）
  ├─ Menu / Command 贡献绑定
  ├─ PanelHost（DataTemplate 映射，不加载插件 XAML）
  └─ EditorDecorationHost（内置模块）

LinqCode.AI（内置模块）
  ├─ Providers（MEAI IChatClient 适配）
  ├─ Chat / Context
  ├─ Tools（5 个 AIFunction）
  ├─ Approval
  ├─ InlineEdit
  └─ Safety
```

### 2.1 模块分型

**Builtin**

- 编译期引用，注册类型而非程序集路径。
- 默认 ALC，不卸载；通过 `enabled` 功能开关启停。
- 可以贡献面板、编辑器装饰、设置；AI 工具是 `LinqCode.AI` 内部实现，不是通用贡献点。
- 必须无 WPF 依赖；UI 贡献由 `LinqCode.UI` 实现 ViewModel，模块只提供契约/服务。
- `DiagnosticsModule` 属于内置模块，但异常捕获底座 `LinqCode.Diagnostics` 不属于模块系统，见第 8 节。

**Plugin**

- 保持现有清单、权限、ALC、健康、卸载能力。
- v1 贡献类型：`command`、`dataContextDriver`、`resultRenderer`、`language`。
- 不允许贡献 XAML/UserControl/面板，避免 UI 类型进入可卸载 ALC。
- 激活发生在首次使用贡献时；未激活时只展示描述符。

**Process**

- 清单 `kind: "process"`，入口为可执行文件，通信走命名管道 + `StreamJsonRpc`。
- v1 只支持命令贡献；驱动/渲染器仍要求进程内。
- 进程退出即卸载；崩溃不影响主进程。
- 复用 `LinqCode.Protocol` 的握手/版本协商模式，新增 `IPluginRpc`。

### 2.2 贡献点冻结（v1）

| 贡献点 | 内置 | 外部插件 | 说明 |
|---|---|---|---|
| `commands` | 是 | 是 | 菜单/工具栏命令，带默认快捷键 |
| `dataContextDrivers` | 是 | 是 | 连接类型 |
| `resultRenderers` | 是 | 是 | 结果视图 |
| `languages` | 是 | 是 | 词法/编译选项 |
| `settings` | 是 | 否 | 仅内置模块；外部插件 v1 不提供设置页，避免半成品 schema |
| `panels` | 是 | 否 | 侧栏/底部面板，宿主 DataTemplate 渲染 |
| `editorDecorations` | 是 | 否 | 内联 diff 等装饰层 |

外部插件 v1 只冻结 **4 类**：`commands`、`dataContextDrivers`、`resultRenderers`、`languages`。AI 工具属于 `LinqCode.AI` 内部实现，不是通用贡献点，不进入模块清单。

原则：**先冻结少量贡献点，避免“万能扩展点”**。新增贡献点必须同时提供 schema、版本号、宿主渲染方式和安全评审。

### 2.3 状态机

```text
Discovered
  -> Validated
  -> Registered
  -> Activating
  -> Active
  -> Quiescing
  -> Unloading
  -> Unloaded

任一阶段失败 -> Faulted
用户禁用     -> Disabled
```

- `Registered` 表示清单已校验、描述符已进注册表，但代码未加载。
- `Activating` 只允许一个并发任务（single-flight）。
- `Quiescing` 取消在途请求、等待租约归还。
- `Unloaded` 只对 `unloadPolicy != never` 的插件有效。
- `Faulted` 保留错误码；连续失败达到阈值自动 `Disabled`。

UI 统一读 `ModuleState`，插件适配层负责映射，避免对话框同时判断两套状态：

| 现有 `PluginState` | 目标 `ModuleState` | 说明 |
|---|---|---|
| `Discovered` | `Registered` | 清单已校验，代码未加载 |
| `Rejected` | `Faulted` | 保留 `PLG00x` 错误码 |
| `Loaded` | `Activating` | 程序集已加载但未完成初始化 |
| `Active` | `Active` | 贡献可用 |
| `Faulted` | `Faulted` | 初始化/命令失败 |
| `Disabled` | `Disabled` | 用户禁用或熔断 |
| `Unloaded` | `Unloaded` | ALC 已请求卸载 |

### 2.4 激活事件

| 事件 | 触发 | 示例 |
|---|---|---|
| `onStartup` | 主窗口显示后 | 核心内置服务、热插件 |
| `onCommand:<id>` | 用户点击命令 | `onCommand:sample.insert-template.hello` |
| `onPanel:<id>` | 打开面板 | `onPanel:ai` |
| `onConnection:<driverId>` | 新建连接时选择该类型 | `onConnection:plugin.mysql` |
| `onLanguage:<id>` | 打开对应语言脚本 | `onLanguage:plugin.fsharp` |
| `onDemand` | 管理器中手动加载 | 调试/诊断 |

“热点预加载”不再靠静态开关，而是 profile 中显式列出 `onStartup` 的模块；是否保留由启动耗时统计决定。

### 2.5 卸载策略

| 策略 | 适用 | 行为 |
|---|---|---|
| `never` | 内置模块、所有 UI 绑定模块 | 永不卸载；禁用只停用贡献 |
| `manual` | 外部插件默认 | 用户点击卸载；需租约为 0 |
| `idle` | 无 UI 外部插件 | 空闲 TTL（默认 15 分钟）后卸载；有租约则顺延 |

UI 绑定包括：WPF 视图、ViewModel 事件订阅、编辑器装饰、DataTemplate、DI 单例中保存的插件类型。只要存在任一情况，就应标记 `never`。

---

## 3. 契约设计

### 3.1 项目边界

| 项目 | 引用 | 职责 |
|---|---|---|
| `LinqCode.Abstractions` | `LinqCode.Core`、`Logging.Abstractions`、`Microsoft.Extensions.DependencyInjection.Abstractions` | 模块/贡献/AI/异常上报契约，保持无实现；异常契约上移后命名空间仍为 `LinqCode.Diagnostics.ErrorReporting` |
| `LinqCode.Diagnostics` | `LinqCode.Abstractions`、`Logging.Abstractions` | 异常上报实现、`CrashGuard`、脱敏、日志与诊断 Sink；始终在线，不依赖模块运行时 |
| `LinqCode.Modularity`（新增） | `LinqCode.Abstractions`、`Logging.Abstractions` | 注册表、图、调度、租约、状态、健康；只依赖异常契约，不引用 `LinqCode.Diagnostics`/`PluginHost` 实现 |
| `LinqCode.PluginHost` | `LinqCode.Abstractions`、`LinqCode.Extensibility`、`LinqCode.Diagnostics` | 把插件清单映射为模块，提供 ALC/权限/进程加载；只实现 Abstractions 的加载器/健康契约，不引用内核实现 |
| `LinqCode.Extensibility` | 不变 | 插件作者 SDK，不感知内核；不暴露异常上报契约 |
| `LinqCode.AI`（新增实现） | `LinqCode.Abstractions`、`Microsoft.Extensions.AI` | AI 服务实现；不引用 UI/Runtime；异常通过 Abstractions 契约上报 |
| `LinqCode.UI` | `LinqCode.Abstractions`、`LinqCode.Protocol`、`LinqCode.Localization`、`LinqCode.Platform.Abstractions`；移除 `LinqCode.Diagnostics` | 通用贡献宿主；只依赖契约，不引用 PluginHost/AI 实现 |
| `LinqCode.App` | `LinqCode.Modularity`、`LinqCode.AI`、`LinqCode.Diagnostics`、`LinqCode.PluginHost`（以及现有 Runtime/UI/驱动） | CompositionRoot + profile + 生命周期；容器前安装异常捕获；唯一引用 AI 实现的内置宿主 |

说明：`LinqCode.Modularity` 不引用 `LinqCode.Extensibility`，避免内核绑定插件 SDK；插件类型转换在 `LinqCode.PluginHost` 适配层完成。

### 3.2 核心契约草案

```csharp
using Microsoft.Extensions.DependencyInjection;

namespace LinqCode.Abstractions.Modules;

public enum ModuleKind { Builtin, Plugin, Process }

public enum ModuleUnloadPolicy { Never, Manual, Idle }

public enum ModuleState
{
    Discovered, Validated, Registered, Activating, Active,
    Quiescing, Unloading, Unloaded, Faulted, Disabled
}

public enum ActivationKind
{
    Startup, Command, Panel, Connection, Language, OnDemand
}

public sealed record ActivationEvent(ActivationKind Kind, string? Target = null)
{
    // 与清单字符串使用同一套写法，不能用 Kind.ToString()（"Command" ≠ "onCommand"）。
    public string Key => Kind switch
    {
        ActivationKind.Startup => "onStartup",
        ActivationKind.Command => WithTarget("onCommand"),
        ActivationKind.Panel => WithTarget("onPanel"),
        ActivationKind.Connection => WithTarget("onConnection"),
        ActivationKind.Language => WithTarget("onLanguage"),
        ActivationKind.OnDemand => "onDemand",
        _ => throw new ArgumentOutOfRangeException(nameof(Kind)),
    };

    private string WithTarget(string prefix) => Target is null
        ? throw new InvalidOperationException($"{prefix} 需要目标 ID")
        : $"{prefix}:{Target}";

    public static bool TryParse(string value, out ActivationEvent? result)
    {
        result = null;
        if (string.IsNullOrWhiteSpace(value))
        {
            return false;
        }

        var separator = value.IndexOf(':');
        var head = separator < 0 ? value : value[..separator];
        var target = separator < 0 ? null : value[(separator + 1)..];
        var kind = head switch
        {
            "onStartup" => (ActivationKind?)ActivationKind.Startup,
            "onCommand" => ActivationKind.Command,
            "onPanel" => ActivationKind.Panel,
            "onConnection" => ActivationKind.Connection,
            "onLanguage" => ActivationKind.Language,
            "onDemand" => ActivationKind.OnDemand,
            _ => null,
        };

        if (kind is null || (kind != ActivationKind.Startup && kind != ActivationKind.OnDemand && target is null))
        {
            return false;
        }

        result = new ActivationEvent(kind.Value, target);
        return true;
    }
}

public abstract record ModuleContribution(string ModuleId, string Id);

public sealed record CommandContribution(
    string ModuleId, string Id, string? TextKey = null,
    string? Gesture = null, string? DisplayName = null)
    : ModuleContribution(ModuleId, Id);

public sealed record DriverContribution(
    string ModuleId, string Id, string Name)
    : ModuleContribution(ModuleId, Id);

public sealed record RendererContribution(
    string ModuleId, string Id, string Name)
    : ModuleContribution(ModuleId, Id);

public sealed record LanguageContribution(
    string ModuleId, string Id, string Name)
    : ModuleContribution(ModuleId, Id);

public sealed record SettingsContribution(
    string ModuleId, string Id, string TextKey)
    : ModuleContribution(ModuleId, Id);

public sealed record PanelContribution(
    string ModuleId, string Id, string TitleKey, int Order = 0)
    : ModuleContribution(ModuleId, Id);

public sealed record EditorDecorationContribution(
    string ModuleId, string Id, string Name)
    : ModuleContribution(ModuleId, Id);

public sealed record ModuleDependency(string Id, string VersionRange);

public sealed record ModuleDescriptor(
    string Id,
    string Name,
    string Version,
    string ApiVersion,
    ModuleKind Kind,
    ModuleUnloadPolicy UnloadPolicy,
    IReadOnlyList<ActivationEvent> Activation,
    IReadOnlyList<ModuleContribution> Contributions,
    IReadOnlyList<ModuleDependency> Dependencies,
    IReadOnlyList<string>? Tags = null,
    string? SourcePath = null);   // 插件清单目录/程序路径；内置模块为 null

// 仅内置模块使用；插件由 PluginDiscovery 生成描述符，不进入 ModuleCatalog。
// ConfigureServices 在容器构建前同步执行，Create 在首次激活时执行。
public sealed record ModuleRegistration(
    ModuleDescriptor Descriptor,
    Action<IServiceCollection> ConfigureServices,
    Func<IServiceProvider, IModule> Create);

// 加载器按 ModuleKind 注册：内置模块按 Id 找 ModuleRegistration，插件走 ALC，进程模块走 RPC 代理。
// 权限征询、ALC/进程创建都属于加载器；内核不直接引用插件权限或加载细节。
public interface IModuleLoader
{
    ModuleKind Kind { get; }

    ValueTask<IModule> LoadAsync(
        ModuleDescriptor descriptor,
        CancellationToken cancellationToken);

    void Detach(string moduleId);
}

public interface IModule
{
    ModuleDescriptor Descriptor { get; }

    // 同步注册服务：CompositionRoot.Build 是同步的，不能在这里等待异步。
    void ConfigureServices(IServiceCollection services);

    ValueTask InitializeAsync(
        IModuleContext context,
        CancellationToken cancellationToken);

    ValueTask ShutdownAsync(CancellationToken cancellationToken);
}

public interface IModuleContext
{
    IServiceProvider Services { get; }

    // 本模块激活后注册的实现/贡献；与清单描述符按 ID 校验一致性。
    IContributionRegistry Contributions { get; }

    IModuleLogger Logger { get; }

    CancellationToken ShutdownToken { get; }
}

public interface IModuleLogger
{
    void Debug(string message);
    void Info(string message);
    void Warn(string message, Exception? exception = null);
    void Error(string message, Exception? exception = null);
}

// 持有未激活模块贡献的描述符；真正的命令/驱动实例激活后才进 PluginRegistry。
// 贡献 ID 跨模块、跨类型全局唯一，发现阶段重复直接拒绝。
public interface IContributionRegistry
{
    IReadOnlyList<ModuleContribution> All { get; }

    IReadOnlyList<T> Get<T>() where T : ModuleContribution;

    ModuleContribution? Find(string id);

    event EventHandler? Changed;

    void Register(ModuleContribution contribution);

    void RemoveModule(string moduleId);
}

public interface IModuleRegistry
{
    IReadOnlyList<ModuleDescriptor> Modules { get; }

    ModuleDescriptor? Find(string moduleId);

    IReadOnlyList<ActivationEvent> FindTriggers(string contributionId);

    // 发现阶段追加（内置清单或插件发现）；重复 ID 拒绝。
    void Register(ModuleDescriptor descriptor);

    // 卸载后保留描述符，供再次启用；只改状态。
    void MarkUnloaded(string moduleId);

    event EventHandler? Changed;
}

public interface IModuleRuntime
{
    ModuleState GetState(string moduleId);

    Task<IModuleLease> ActivateAsync(
        string moduleId,
        ActivationEvent trigger,
        CancellationToken cancellationToken);

    Task<IModuleLease> ActivateForContributionAsync(
        string contributionId,
        CancellationToken cancellationToken);

    Task RequestUnloadAsync(string moduleId, CancellationToken cancellationToken);

    event EventHandler<ModuleStateChangedEventArgs>? StateChanged;
}

public sealed record ModuleStateChangedEventArgs(
    string ModuleId,
    ModuleState OldState,
    ModuleState NewState,
    string? ErrorCode);

// 插件命令边界只上报成功/失败；阈值、窗口和自动禁用由内核决定。
public interface IModuleHealth
{
    void RecordSuccess(string moduleId);

    // 返回 true 表示已达到熔断阈值，调用方不再执行该模块。
    bool RecordFailure(string moduleId, string errorCode);
}

// UI 只依赖该门面：列表、激活、禁用、卸载都从这里走，避免直接操作注册表/调度器。
public interface IModuleManager
{
    IReadOnlyList<ModuleDescriptor> Modules { get; }

    ModuleState GetState(string moduleId);

    // App 在主窗口显示后调用一次，按依赖顺序激活所有 onStartup 模块。
    Task ActivateStartupAsync(CancellationToken cancellationToken);

    Task<IModuleLease> ActivateAsync(
        string moduleId,
        ActivationEvent trigger,
        CancellationToken cancellationToken);

    Task<IModuleLease> ActivateForContributionAsync(
        string contributionId,
        CancellationToken cancellationToken);

    Task DisableAsync(string moduleId, CancellationToken cancellationToken);

    Task EnableAsync(string moduleId, CancellationToken cancellationToken);

    Task UnloadAsync(string moduleId, CancellationToken cancellationToken);

    event EventHandler? Changed;
}

// UI 不直接访问 PluginRegistry：命令执行统一走该入口，内置/插件命令由实现路由。
public interface ICommandDispatcher
{
    Task ExecuteAsync(
        string commandId,
        PluginCommandInvocation invocation,
        CancellationToken cancellationToken);
}

public interface IModuleLease : IAsyncDisposable
{
    string ModuleId { get; }
}
```

`IModuleLease` 的语义：激活成功后返回；调用方（命令执行、面板打开、连接使用）持有到操作结束。`DisposeAsync` 必须幂等，重复释放只扣一次引用；租约归零后才允许 `Quiescing -> Unloading`。

外部插件**不实现** `IModule`，仍实现 `IPlugin`；由 `LinqCode.PluginHost` 内的 `PluginModuleAdapter : IModule` 完成映射（清单→`ModuleDescriptor`、`IPlugin.InitializeAsync`→`IModule.InitializeAsync`）。这样插件 SDK 不需要引用 `LinqCode.Modularity`，`LinqCode.Extensibility` 保持稳定。

### 3.3 清单 v2

```json
{
  "manifestVersion": 2,
  "id": "sample.insert-template",
  "name": "Insert Template",
  "version": "1.1.0",
  "apiVersion": "1.0",
  "kind": "plugin",
  "publisher": "Lp Samples",
  "description": "Inserts a code template into the current script",
  "entryAssembly": "Sample.InsertTemplate.dll",
  "entryType": "Sample.InsertTemplate.InsertTemplatePlugin",
  "capabilities": ["commands"],
  "permissions": [],
  "unload": "manual",
  "activation": ["onCommand:sample.insert-template.hello"],
  "contributions": [
    {
      "kind": "command",
      "id": "sample.insert-template.hello",
      "textKey": "Plugin.InsertTemplate.Hello",
      "displayName": "Insert Template",
      "gesture": null
    }
  ],
  "requires": { "host": ">=1.0 <2.0", "runtime": "net10.0" }
}
```

清单 `kind` 字符串与契约类型一一对应：

| 清单 `kind` | 契约类型 | 外部插件 v1 |
|---|---|---|
| `command` | `CommandContribution` | 允许 |
| `dataContextDriver` | `DriverContribution` | 允许 |
| `resultRenderer` | `RendererContribution` | 允许 |
| `language` | `LanguageContribution` | 允许 |
| `settings` | `SettingsContribution` | 拒绝 `PLG018` |
| `panel` | `PanelContribution` | 拒绝 `PLG018` |
| `editorDecoration` | `EditorDecorationContribution` | 拒绝 `PLG018` |

驱动/渲染器/语言的贡献项只需 `id` + `displayName`（用于未加载时展示）；真正的工厂在 `InitializeAsync` 注册，激活后按 `PLG019` 校验 ID 一致性。命令贡献使用 `textKey` + `displayName` 双字段，`textKey` 缺失时回退到 `displayName`。

`kind` 与 `capabilities` 的对应关系固定为：`command → commands`、`dataContextDriver → dataContextDriver`、`resultRenderer → resultRenderer`、`language → language`；每个 `contributions[].kind` 都必须被同名 capability 覆盖。

校验规则：

- `manifestVersion` 缺省按 1 处理；v1 不解析贡献，保持 `onStartup` 全量加载，并记录弃用警告。
- `kind` 缺省 `plugin`；`process` 时 `entryAssembly` 必须是 `.exe` 且存在，`entryType` 必须为空；签名校验按可执行文件执行。
- `contributions` 的 `kind` 必须被对应 capability 覆盖（映射见上）；重复 ID 拒绝。
- `activation` 中 `Command`/`Panel`/`Connection`/`Language` 的目标必须存在于贡献列表，否则 `PLG020`。
- 插件出现 `settings`/`panel`/`editorDecoration` 贡献直接 `PLG018` 拒绝（v1）。
- 贡献显示名：优先 `textKey` 本地化；缺失时回退 `displayName`；两者都为空拒绝。`displayName` 按纯文本渲染，不解析 XAML/Markdown。
- `id` 命名空间：内置模块使用 `lp.*`；外部插件不得以 `lp.` 开头且必须包含 `.`（推荐反向域名，兼容现有 `sample.*`）；发现阶段检测冲突。
- `unload` 缺省 `manual`；`never` 只允许内置模块或显式声明无 UI 的插件。
- 清单体积、贡献数量设上限（建议 256 项/插件），防止解析放大。

### 3.4 兼容策略

| 版本 | 行为 |
|---|---|
| v1 清单 | 全量加载，命令仍只在激活后出现；日志提示升级 v2 |
| v2 清单 | 先注册描述符，按事件激活 |
| v2 内置模块 | 代码声明 `ModuleDescriptor`，不读清单 |

迁移期保留 `IPluginManager` 门面，UI 可继续使用；新增 `IModuleRuntime` 作为内部入口，避免一次性改完所有调用点。

### 3.5 错误码

| 段位 | 用途 | 新增 |
|---|---|---|
| `PLG001~017` | 现有插件清单/加载错误 | 不变 |
| `PLG018` | 不支持的贡献类型（如插件面板） | 新增 |
| `PLG019` | 贡献描述符与运行时注册不一致 | 新增 |
| `PLG020` | 激活事件目标不存在 | 新增 |
| `MOD001` | 模块依赖缺失/版本不符 | 新增 |
| `MOD002` | 模块依赖循环 | 新增 |
| `MOD003` | 激活超时/取消 | 新增 |
| `MOD004` | 模块初始化失败 | 新增 |
| `MOD005` | 租约未归零，卸载被拒绝 | 新增 |
| `MOD006` | 模块未完全回收 | 新增 |
| `MOD007` | 仍有活动模块依赖，禁止禁用/卸载 | 新增 |
| `MOD008` | 模块 ID 不存在 | 新增 |

---

## 4. 内核运行时

### 4.1 注册表

- 发现阶段只读清单，生成 `ModuleDescriptor` 和 `ModuleContribution`。
- 内置模块由 `ModuleCatalog` 在组合阶段登记为 `ModuleRegistration`：`ConfigureServices` 在容器构建前同步执行，`Create` 在首次激活时执行，模块依赖的服务在激活后才解析。
- UI 从 `IContributionRegistry` 读取命令/面板/设置，不依赖 `LinqCode.PluginHost`；管理操作走 `IModuleManager` 门面。
- 贡献实现（真正的 `PluginCommand`、`DataContextDriver` 等）仍在激活后注册到 `PluginRegistry`；启动时用描述符 ID 校验一致性，不一致记 `PLG019`。
- ID 规则：内置模块 `lp.*`；外部插件不得以 `lp.` 开头且必须包含 `.`（推荐反向域名，兼容现有 `sample.*`）；发现阶段检测冲突，避免内置与插件同名。
- `ModuleStateStore` 统一拥有 disabled/unloaded 状态文件；现有 `PluginStateStore` 迁移进 `LinqCode.Modularity` 后删除，不保留第二份状态文件。
- 注册表对外只暴露不可变快照：发现/启停时整体替换 `Modules`，UI 线程不会读到“描述符已加、贡献未加”的半更新状态。

### 4.2 调度算法

```text
Activate(contributionId):
  descriptor = registry.FindByContribution(contributionId) ?? fail PLG020
  if state == Disabled/Faulted: fail with reason
  task = singleFlight.GetOrAdd(descriptor.Id, _ => ActivateCore(descriptor.Id))
  lease = await task
  return lease

ActivateCore(moduleId):
  if state == Active: return new ModuleLease(moduleId, [])
  closure = graph.DependencyClosure(moduleId)   // 拓扑序，不含自身
  dependencyLeases = []
  foreach dep in closure:
    dependencyLeases += await ActivateCore(dep.id)
  descriptor = registry.Find(moduleId) ?? fail MOD008
  loader = loaders.For(descriptor.Kind)
  try:
    state = Activating
    module = await loader.LoadAsync(descriptor, timeout)  // 权限征询在插件加载器内
    context = new ModuleContext(...)
    await module.InitializeAsync(context, timeout)
    ValidateContributions(descriptor, context.Contributions)  // 本模块激活后注册的 ID
    state = Active
    return new ModuleLease(moduleId, dependencyLeases)  // 依赖租约由本模块持有
  catch OperationCanceledException:
    await DisposeAll(dependencyLeases)
    state = Faulted; error = MOD003; throw
  catch Exception ex:
    await DisposeAll(dependencyLeases)
    reporter.Report(ex, ErrorContext(Kernel, "lp.modularity", "activate:" + moduleId))
    state = Faulted; error = MOD004; throw
```

要求：

- `singleFlight` 用 `ConcurrentDictionary<string, Lazy<Task>>`，失败后移除，允许重试。
- `FindByContribution` 只返回单个描述符；贡献 ID 在发现阶段全局唯一，调度器不处理“一下点出多个模块”。
- `IModuleLoader` 按 `ModuleKind` 从容器取；插件权限征询、ALC 创建、进程启动都封装在加载器内，内核只依赖抽象。
- 依赖闭包按拓扑顺序激活；循环在发现阶段拒绝。
- **依赖以租约形式持有**：被依赖模块的租约由依赖方保存，直到依赖方进入 `Quiescing`/`Unloaded`；否则空闲卸载可能移除仍被使用的依赖。
- 超时：初始化 10 s、关闭 5 s，来自 `ModuleOptions`（App 从现有 `PluginHostOptions` 映射）。
- 所有状态变更事件切回 UI Dispatcher 再通知 UI。
- 激活失败回滚本次新增的依赖租约，不影响已被其他模块持有的依赖。
- 加载/初始化失败必须调用 `loader.Detach(moduleId)` 释放半加载的 ALC/进程；`Detach` 自身不得抛出。

### 4.3 租约与卸载

```text
lease = ActivateForContributionAsync(...)
try { execute } finally { await lease.DisposeAsync() }

OnLeaseReleased:
  if refCount == 0 && unloadPolicy == idle:
    start IdleTimer(15min)
  if unloadPolicy == manual: mark unloadable
  if unloadPolicy == never: do nothing

RequestUnload:
  if refCount > 0: reject MOD005
  if dependents.Any(Active/Activating): reject MOD007
  state = Quiescing
  cancel module token; await in-flight commands
  await module.ShutdownAsync(timeout)
  contributions.RemoveModule(moduleId)
  loader.Detach(moduleId)
  registry.MarkUnloaded(moduleId)       // 保留描述符，才能再次启用
  state = Unloaded
  weakRef probe; if alive -> MOD006 (不阻塞 UI)
```

约束：

- `never` 模块不进入此流程。
- 内置 `never` 模块：`DisableAsync` 只停用贡献并写 `enabled=false`，状态为 `Disabled`；`UnloadAsync` 直接返回成功但不卸载，不得标记 `Unloaded`。
- `unloadPolicy=idle` 的模块不得持有 UI 订阅；发现 UI 贡献直接拒绝。
- 禁用/卸载前检查反向依赖：仍有活动依赖方时返回 `MOD007`，先由依赖方释放；避免“基础插件被卸掉，上层插件运行到一半失效”。
- 卸载只清运行时贡献，不清描述符；否则插件管理器里看不到该模块，无法再次启用。
- 禁用只清运行时实现并置灰菜单；启用时先恢复描述符贡献，再按激活事件加载。
- 卸载探测失败不回滚状态，只记录错误并提示重启；与现有 `PLG015` 行为一致。

### 4.4 健康与观测

- 现有 `PluginHealthMonitor` 泛化为 `ModuleHealth` 并迁入 `LinqCode.Modularity`；插件侧通过 `IModuleHealth` 上报成功/失败，不直接引用健康实现。
- 新增 `ModuleOptions`（`FailureThreshold/FailureWindow/InitTimeout/ShutdownTimeout/IdleTtl`）；App 从现有 `PluginHostOptions` 映射，内核不引用 PluginHost。
- 健康统计以调度器和命令边界的成功/失败事件为准，不解析 `ErrorReport`；避免诊断限流/去重反过来影响熔断。
- 统一 `ActivitySource("LinqCode.Modules")`：
  - `module.activate`（moduleId, kind, trigger）
  - `module.load`（duration）
  - `module.unload`（collected）
  - `plugin.command`（pluginId, commandId, success）
- 日志字段：`ModuleId`、`State`、`Trigger`、`ErrorCode`、`DurationMs`。
- 异常与健康联动：激活/初始化/关闭/卸载失败先 `IErrorReporter.Report`，再更新熔断/状态；ReportId 与 `ModuleId` 一并记录，诊断面板可按模块过滤。
- 不新增自研健康检查框架；桌面应用用状态机 + 日志即可。

### 4.5 状态持久化

- disabled/unloaded 由 `ModuleStateStore` 统一保存；沿用 `plugin-state.json` 文件名与 `{ version, disabled[] }` 结构，避免升级后丢失用户设置。
- 内置模块的 `enabled` 功能开关在同一文件增加 `enabled[]`，读取时旧文件缺失该字段按默认启用；不写注册表。
- 便携模式由平台路径统一决定，模块层不感知路径。

### 4.6 依赖图

- 把 `PluginDependencyGraph` 泛化为 `ModuleGraph`，输入 `ModuleDescriptor`。
- 保留现有规则：缺失/版本不符 `MOD001`，循环 `MOD002`。
- 依赖只允许单向；内置模块可以依赖内置模块，外部插件可以依赖内置模块与外部插件；进程模块依赖由宿主代理。
- 依赖图在发现后构建一次；启用/禁用后重建并校验。插件发现晚于容器创建，因此 `ModuleGraph` 先用内置描述符构建，`DiscoverAsync` 完成后再 `Rebuild`，发现失败不阻止启动。

---

## 5. 组合层

### 5.1 CompositionRoot

位置：`src/LinqCode.App/Composition/`。

```csharp
public static class CompositionRoot
{
    public static ServiceProvider Build(
        AppProfile profile,
        AppSettings settings,
        ModuleOptions moduleOptions,
        IPlatformServices platform,
        ILoggerFactory loggerFactory,
        IErrorReporter reporter,
        IDiagnosticsQuery diagnosticsQuery)
    {
        var services = new ServiceCollection();

        services.AddSingleton(settings);
        services.AddSingleton(moduleOptions);
        services.AddSingleton(platform);
        services.AddSingleton(loggerFactory);
        services.AddSingleton(typeof(ILogger<>), typeof(Logger<>)); // 复用 App 已创建的 LoggerFactory

        // 异常捕获在容器之前安装，容器复用同一实例，保证引导期异常也有 ReportId
        services.AddSingleton<IErrorReporter>(reporter);
        services.AddSingleton<IDiagnosticsQuery>(diagnosticsQuery);

        // 既有核心服务
        services.AddSingleton<IQueryCompiler, RoslynQueryCompiler>();
        services.AddSingleton<IQuerySessionFactory, QuerySessionFactory>();
        services.AddSingleton<ISemanticService, RoslynSemanticService>();
        services.AddSingleton<ISecretStore>(platform.Passwords);

        // 模块清单与内核：内置模块在容器构建前同步注册服务，实例延迟到激活时解析
        var modules = ModuleCatalog.For(profile);
        foreach (var registration in modules)
        {
            registration.ConfigureServices(services);
        }

        var moduleStateRoot = Path.Combine(platform.Paths.RoamingAppData, "plugin-state");
        services.AddSingleton<IReadOnlyList<ModuleRegistration>>(modules);
        services.AddSingleton(_ => new ModuleStateStore(moduleStateRoot));
        services.AddSingleton<ModuleGraph>();
        services.AddSingleton<ModuleHealth>();
        services.AddSingleton<ModuleRegistry>();
        services.AddSingleton<ActivationScheduler>();
        services.AddSingleton<LeaseManager>();
        services.AddSingleton<IModuleLoader, BuiltinModuleLoader>();
        services.AddPluginModuleLoading(); // PluginHost：Plugin/Process 加载器，权限征询在加载器内
        services.AddSingleton<IModuleRuntime, ModuleRuntime>();
        services.AddSingleton<ModuleManager>();
        services.AddSingleton<IModuleManager>(sp => sp.GetRequiredService<ModuleManager>()); // UI 门面
        services.AddSingleton<ICommandDispatcher, CommandDispatcher>(); // 内置/插件命令路由

        // UI 外壳：ShellServices 含委托成员（示例库初始化、连接测试等），必须用工厂绑定
        services.AddSingleton(sp => ShellServicesFactory.Create(sp, platform, settings));
        services.AddSingleton<MainViewModel>();
        services.AddSingleton<MainWindow>();

        return services.BuildServiceProvider();
    }
}
```

`ModuleCatalog.For(profile)` 返回 `IReadOnlyList<ModuleRegistration>`：内置模块的 `ConfigureServices` 在容器构建前执行，`Create` 在首次激活时执行；插件清单由 `PluginModuleLoader` 在发现阶段追加，不进入 `ModuleCatalog`。

容器构建后、创建 `MainWindow` 前，App 调用 `PluginModuleLoader.DiscoverAsync`：只解析清单并注册描述符到 `ModuleRegistry`/`IContributionRegistry`，不加载程序集；单个插件失败只记 `Faulted`，不阻止主窗口显示。插件数量大时改为 `Show` 后台发现，经 `Changed` 增量刷新菜单，优先保证冷启动。

> **实现偏差（2026-11-15 第四轮，以 [ADR-0012](adr/ADR-0012-plugin-modules-in-kernel.md) 为准）**：
> 实际把发现提前到**容器构建之前**——`ModuleManager` 在构造期就把 `ModuleRegistry.All` 拍成快照，
> 容器建好后再 `Register` 描述符不会进表。于是组合根先算纯配置 `PluginHostOptions`
> → `AddPluginModuleLoading(options, reservedIds)` 扫目录得到描述符 → `AddLpModules(..., descriptors)`。
> 因此**没有** `ModuleGraph.Rebuild`：图与状态机都在构造期一次性建好，插件在第一次 `IModuleManager`
> 解析时就已经在表里。`PluginModuleCatalog` 单插件失败只记 `PluginModuleSkip` + 日志，效果同"只记 Faulted"。

`App.xaml.cs` 只保留：

1. 单实例/路径/日志/平台服务初始化。
2. 安装异常捕获基础层（`CrashGuard` + `DispatcherUnhandledException`），必须在容器和模块运行时之前。
3. `CompositionRoot.Build`。
4. `PluginModuleLoader.DiscoverAsync` 注册插件描述符（不加载程序集），再 `ModuleGraph.Rebuild`。
5. 解析 `MainWindow` 并 `Show`。
6. 调用 `IModuleManager.ActivateStartupAsync` 触发 `onStartup`；失败只记录，不阻止主窗口显示。
7. `OnExit` 异步释放容器。

### 5.2 Profile

| Profile | 模块 | 说明 |
|---|---|---|
| GUI | EFCore、AI、诊断；插件管理仍走 `IPluginManager` 适配（Shell/窗口由组合根直接创建） | `LinqCode.App` |
| CLI | 编译器、执行会话、驱动，不含 UI/面板/AI 面板 | `LinqCode.Cli` |
| Host | 编译器、执行会话、驱动，不含 UI | `LinqCode.Host` |

v1 只要求 GUI 使用新组合；CLI/Host 保持现状，后续按同一 `ModuleCatalog` 迁移。这样避免一次性改三条启动路径。

迁移期 `App` 读取 `modules.runtime`：`legacy` 走现有手工组合，`v2` 走 `CompositionRoot`；P4 验收通过后删除 legacy 分支。

### 5.3 MainViewModel 瘦身

当前 `MainViewModel` 23 个构造参数，新增 AI 会继续膨胀。分两步：

1. **v1（必须）**：`MainViewModel` 只接收一个 `ShellServices`，其内部按执行、连接、插件、文档、UI 拆成 5 个子记录，避免把 23 个参数原样搬进另一个“上帝对象”。行为不变，测试可构造假服务。
2. **v1.1（可选）**：按功能进一步拆协调器，`MainViewModel` 只保留组合与命令转发。

`ShellServices` 草案：

```csharp
public sealed record ShellServices(
    ExecutionShellServices Execution,
    ConnectionShellServices Connections,
    PluginShellServices Plugins,
    DocumentShellServices Documents,
    ShellUiServices Ui);

public sealed record ExecutionShellServices(
    IQueryCompiler Compiler,
    IQuerySessionFactory SessionFactory,
    ExecutionOptions Options,
    IPackageRestorer? Restorer,
    ISemanticService? Semantic,
    IQueryInspectionService? Inspection,
    IDebugSessionFactory? DebugSessions,
    Action InitializeSampleDatabase);

public sealed record ConnectionShellServices(
    IConnectionRepository? Repository,
    SchemaLoader? SchemaLoader,
    IReadOnlyList<ConnectionDriverOption> Drivers,
    Func<ConnectionInfo, string?, ConnectionTestResult>? Tester,
    Func<ConnectionInfo, CancellationToken, Task<QueryConnection>> Resolve);

public sealed record PluginShellServices(
    IModuleManager Modules,
    IPluginManager? LegacyPlugins); // 迁移期兼容，v1.1 删除

public sealed record DocumentShellServices(
    IQueryFileService Files,
    IFileDialogService Dialogs,
    string SamplesRoot,
    UiPreferences Preferences,
    Action<UiPreferences> SavePreferences,
    IRecoveryService? Recovery,
    Func<string, string, bool>? ConfirmRecovery);

public sealed record ShellUiServices(
    ILocalizer Localizer,
    IErrorReporter Reporter);
```

### 5.4 UI 贡献宿主

- **菜单**：绑定 `IContributionRegistry.Get<CommandContribution>()`，`Command` 执行时调用 `IModuleRuntime.ActivateForContributionAsync`，激活后再执行。
- **面板**：内置模块注册 `PanelContribution`；`MainWindow` 用 `ContentControl` + `DataTemplate` 按 `PanelId` 映射到 ViewModel。插件不提供 XAML。
- **编辑器装饰**：内置模块注册 `EditorDecorationContribution`；`CodeEditor` 暴露装饰宿主接口，AI diff 在其中实现。
- **设置**：`SettingsContribution` 只描述页面 ID/标题，页面由 UI 实现；模块提供设置数据契约。
- **插件管理器**：通过 `IModuleManager` 读取所有模块（含未加载），显示状态、激活次数、租约数、卸载策略；保留启用/禁用/卸载按钮，新增“加载”按钮。`IPluginManager` 仅作迁移期适配，不再直接绑定 UI。

### 5.5 命令执行链

```text
Menu click
  -> CommandContribution
  -> IModuleManager.ActivateForContributionAsync(commandId)
  -> ICommandDispatcher.ExecuteAsync(commandId, invocation)
  -> lease dispose
```

`ICommandDispatcher` 由 `LinqCode.PluginHost`/内置命令路由实现；UI 不接触 `PluginRegistry`。这样菜单点击前不需要加载插件；权限征询也发生在首次点击时，而不是启动时。激活失败返回 `MOD003/004` 并提示，不执行命令；已禁用模块的菜单项置灰。命令异常由插件宿主边界上报，调度器只归还租约，不重复上报。

---

## 6. 插件体系改造

### 6.1 发现与激活分离

- `PluginDiscovery.Discover` 只解析 v2 清单并生成描述符，不加载程序集。
- 发现结果（描述符 + 清单 + `SourcePath`）缓存在 `PluginModuleLoader`；激活只读缓存，不重复扫描目录。
- 重复 ID、路径逃逸、体积、数量、签名、API/宿主版本仍在发现阶段校验；签名哈希可延迟到首次激活，发现阶段只检查签名存在/算法，避免启动时读大文件。
- `DirectorySize` 改为惰性/缓存：默认只检查文件数上限；需要严格体积校验时再递归统计，避免启动时遍历大目录。
- 插件状态在 UI 中显示 `Registered`（未加载）而不是 `Discovered`。

### 6.2 权限流程

| 时机 | 行为 |
|---|---|
| 发现 | 只记录声明权限，不弹窗 |
| 首次激活 | 展示权限清单；拒绝则 `Faulted`/`Disabled`，不加载代码 |
| 升级新增权限 | 重新征询；未确认不激活 |
| 禁用/卸载 | 保留授权记录，下次启用不重复弹窗（除非权限变化） |

### 6.3 共享契约策略

当前 `PluginLoadContext` 硬编码共享程序集列表。v1 不重写加载器，做三件事：

1. 抽出 `SharedContractPolicy`，单一文件维护列表。
2. 增加架构测试：所有 `LinqCode.*` 契约项目必须在列表中；新增项目未登记则测试失败。
3. 插件清单增加 `apiVersion` 主版本校验（已有）；契约程序集版本随宿主发布，不随插件分发。

McMaster PoC 放在 P4，仅在以下条件同时满足时替换：

- 自研加载器需要新增共享类型/依赖解析能力；
- PoC 证明代码量或缺陷率明显下降；
- 不改变现有权限/健康/卸载测试行为。

### 6.4 进程插件

- 清单：`kind: "process"`，`entryAssembly` 为 exe，`activation`/`contributions` 与普通插件一致。
- 启动：宿主创建命名管道，传入管道名/令牌；子进程实现 `IPluginRpc` 握手。
- `IPluginRpc` 放 `LinqCode.Protocol/Plugins/`，v1 只定义 `Hello`、`ExecuteCommand`、`Cancel` 三个方法和对应 DTO；不序列化异常对象。
- 命令：宿主代理 `ExecuteCommandAsync`，超时/取消通过 RPC 传递；子进程崩溃只标记该模块 `Faulted`。
- 失败：父进程记录退出码/stderr/RPC fault，`Source=Process`；上报后只影响该模块，不向主线程抛。
- 权限：进程模块默认只允许命令；文件/网络由子进程自行申请，宿主通过清单声明与用户确认约束。
- v1 不做进程插件驱动/渲染器；后续如需要，扩展 RPC 序列化契约。

### 6.5 示例插件 v2

修改 `samples/plugins/Sample.InsertTemplate/plugin.json` 为 v2，增加 `manifestVersion`、`activation`、`contributions`；`InsertTemplatePlugin` 不变。测试新增：

- 未加载时 `IContributionRegistry` 能看到命令贡献。
- 点击命令后触发一次加载；再次点击不重复加载。
- 禁用后命令仍显示但点击提示已禁用（或菜单置灰，二选一，建议置灰）。
- 卸载后弱引用回收（无 UI 依赖）。

### 6.6 安全边界

- 插件不得贡献 XAML、UserControl、资源字典；避免加载 UI 类型与主题绕过。
- 插件命令的参数只传脚本快照与替换回调，不传 `MainViewModel`。
- 文件/HTTP/进程/剪贴板继续走受限上下文。
- 签名校验保留；市场分发开启 `RequireSignature`。
- 清单/贡献数量、字符串长度、目录体积继续限制。
- 插件错误由宿主边界捕获，`PluginId` 由宿主赋值；插件不能伪造 `Source=Kernel/Application`，并按插件限流。

---

## 7. AI 模块

### 7.1 放置与依赖

- 契约：`LinqCode.Abstractions/Ai/`（UI 可引用）。
- 实现：`LinqCode.AI`（内置模块）。
- UI：`LinqCode.UI/AIPanel/` 只依赖 Abstractions 中的 AI 契约，不引用 `LinqCode.AI`。
- 依赖：`LinqCode.AI` → `LinqCode.Abstractions` + `Microsoft.Extensions.AI`；不引用 `LinqCode.UI/Runtime/Host`。
- 这比原文档的 `LinqCode.AI → Abstractions + Runtime` 更严格：AI 只通过端口访问脚本、诊断、Schema、执行、密钥，便于测试和替换。

### 7.2 AI 契约草案

```csharp
namespace LinqCode.Abstractions.Ai;

public sealed record AiChatRequest(
    string UserMessage,
    string? SystemPrompt = null,
    IReadOnlyList<AiChatMessage>? History = null);

public sealed record AiChatMessage(string Role, string Content);

public abstract record AiChatEvent;

public sealed record AiTextDelta(string Text) : AiChatEvent;

public sealed record AiToolCallEvent(string ToolName, string ArgumentsJson) : AiChatEvent;

public sealed record AiCompleted(string? FinishReason) : AiChatEvent;

public sealed record AiFailed(string ErrorCode, string Message) : AiChatEvent;

public interface IAiAssistant
{
    IAsyncEnumerable<AiChatEvent> SendAsync(
        AiChatRequest request,
        CancellationToken cancellationToken);

    Task<AiEditProposal?> ProposeEditAsync(
        AiEditRequest request,
        CancellationToken cancellationToken);
}

public sealed record AiEditRequest(
    string Instruction,
    string CurrentScript,
    string DocumentId,
    int DocumentVersion,
    string ContentHash);

public sealed record AiEditProposal(
    string DocumentId,
    int BaseVersion,
    string BaseHash,
    string OriginalText,
    string ProposedText,
    IReadOnlyList<AiDiffHunk> Hunks);

public sealed record AiDiffHunk(
    int OldStart, int OldLength, int NewStart, int NewLength,
    string OldText, string NewText);

public interface IAiApprovalPrompt
{
    Task<AiApprovalDecision> RequestAsync(
        AiApprovalRequest request,
        CancellationToken cancellationToken);
}

public sealed record AiApprovalRequest(
    string ToolName,
    string Summary,
    string? Diff,
    bool IsWrite);

public enum AiApprovalDecision { Denied, Allowed, AllowedForSession }

public interface IScriptWorkspace
{
    DocumentSnapshot? Current { get; }

    event EventHandler? Changed;

    Task ApplyTextAsync(string text, CancellationToken cancellationToken);
}
```

`IScriptWorkspace` 由 UI 实现，AI 模块只依赖接口；这样 AI 不引用 WPF，也不直接操作编辑器。

### 7.3 内部结构

```text
LinqCode.AI
  Providers/
    OpenAiCompatibleChatClient.cs   // 基于 MEAI IChatClient
    AiProviderFactory.cs            // 读 AiSettings + ISecretStore
  Chat/
    AiChatService.cs                // 流式、取消、错误分类
    ChatMiddleware.cs               // 审批、脱敏、日志、限流
  Context/
    ScriptContextBuilder.cs         // 当前脚本 + 诊断 + Schema 摘要
    ContextTruncator.cs
  Tools/
    ReadScriptTool.cs
    WriteScriptTool.cs
    GetCompileErrorsTool.cs
    GetSchemaTool.cs
    RunScriptTool.cs
  Approval/
    ApprovalGate.cs
  InlineEdit/
    DiffService.cs
    EditProposalService.cs
  Safety/
    EndpointValidator.cs            // SSRF
    Redactor.cs
```

使用 `Microsoft.Extensions.AI`：

- `IChatClient` 统一 Provider；
- `AIFunctionFactory.Create` 把 5 个工具映射为 `AIFunction`；
- `UseFunctionInvocation()` 中间件处理工具调用循环；
- 审批、日志、遥测作为 `IChatClient` 装饰器/中间件，不写死在 Chat 服务里。

### 7.4 五个工具映射

| 工具 | 依赖端口 | 写操作 | 审批 |
|---|---|---|---|
| `read_script` | `IScriptWorkspace.Current` | 否 | 否 |
| `write_script` | `IScriptWorkspace.ApplyTextAsync` | 是 | 必须 |
| `get_compile_errors` | `ISemanticService.GetDiagnosticsAsync` | 否 | 否 |
| `get_schema` | `ISchemaProvider`（Abstractions）；不引用 UI 的 `SchemaLoader` | 否 | 否 |
| `run_script` | `IQuerySessionFactory` + `ExecutionOptions` | 否（执行） | 必须；只读语句可按会话授权 |

约束：

- `write_script` 只生成提案，不直接落盘；审批通过后由 `IScriptWorkspace` 应用，并走现有 `MarkDirty` 流程。
- 拒绝审批时把原因作为工具结果回传模型，模型继续对话。
- 工具执行复用现有会话/Schema，不新建第二条执行通道。
- 工具参数/结果做长度上限与脱敏；日志不记录密钥与完整脚本文本（可记录哈希/长度）。

### 7.5 审批与内联 diff

- 审批 UI 挂在 Shell：`IAiApprovalPrompt` 由 `LinqCode.UI` 在组合根注册，AI 模块只依赖接口，不引用 WPF。
- `IScriptWorkspace` 同理由 Shell 注册；AI 模块通过端口读写当前文档，不直接操作编辑器控件。
- 内联 diff 由 `LinqCode.UI/Editor` 的装饰层实现；AI 只返回 `AiEditProposal`。
- 接受前校验 `DocumentId/BaseVersion/BaseHash`；文档已变化则拒绝提案并要求重新生成，避免覆盖用户输入。
- 接受：按 `ProposedText` 精确替换，记录一次 undo 单元；拒绝：脚本逐字不变。
- 装饰层只在提案存在时显示，不进入可卸载 ALC。
- 大文件：提案超过阈值（建议 200 KB 或 5000 行）只显示摘要，不渲染逐行 diff。

### 7.6 安全

- SSRF：只允许 http/https；拒绝私网、回环、链路本地、云元数据地址；DNS 解析后校验；重定向后重新校验。
- 密钥：`AiSettings.KeyRef` 指向 `ISecretStore`；配置文件中只存引用/密文，不存明文。
- 脱敏：日志、错误消息、遥测不包含密钥、Authorization 头、完整脚本。
- 请求上限：消息数、上下文字符数、工具调用次数、总 token 预算（可配置）。
- 提示注入：AI 输出视为不可信；写操作必须审批；不执行模型生成的代码，除非走现有“运行脚本”通道。

### 7.7 激活与组合

```csharp
public sealed class AiModule : IModule
{
    public ModuleDescriptor Descriptor { get; } = new(
        Id: "lp.ai",
        Name: "AI Assistant",
        Version: "1.0.0",
        ApiVersion: "1.0",
        Kind: ModuleKind.Builtin,
        UnloadPolicy: ModuleUnloadPolicy.Never,
        Activation: [new(ActivationKind.Command, "ai.open"), new(ActivationKind.Panel, "ai")],
        Contributions:
        [
            new CommandContribution("lp.ai", "ai.open", "Menu.AI.Assistant"),
            new PanelContribution("lp.ai", "ai", "Panel.AI.Title")
        ],
        Dependencies: []);
    // 其余 IModule 成员省略：ConfigureServices 注册 IAiAssistant、IAiApprovalPrompt 等。
}
```

- `unloadPolicy=never`：AI 面板绑定 UI 与事件，v1 不承诺卸载；关闭面板只释放会话/HTTP 流。
- UI 菜单从 `Menu.AI.Assistant` 灰色占位改为绑定 `ai.open` 贡献。
- 冷启动：`ai.open` 是懒激活，不进入 `onStartup`，保护 AC-APP-01。

### 7.8 AI 验收

| ID | 验收 |
|---|---|
| AI-01 | 流式首字 < 3 s，可取消 |
| AI-02 | 5 个工具各 1 条通过，且都复用既有服务 |
| AI-03 | 拒绝写审批不执行，模型收到原因 |
| AI-04 | 接受 diff 精确应用，拒绝逐字不变 |
| AI-05 | SSRF 私网/回环/元数据全部拒绝，重定向复检 |
| AI-06 | 密钥仅存 `ISecretStore`，配置/日志无明文 |
| AI-07 | 未打开 AI 面板时模块不加载（懒激活） |
| AI-08 | AI 模块不引用 UI/Runtime，架构测试通过 |
| AI-09 | 文档在提案生成后被修改，接受操作被拒绝并提示重新生成 |

---

## 8. 异常捕获模块（LinqCode.Diagnostics）

### 8.1 结论：不能做成“纯模块”，应拆成“基础层 + 内置诊断模块”

异常捕获有一个天然的引导顺序问题：模块由内核加载，如果异常捕获本身也是模块，那么**内核启动失败、模块调度器初始化失败、插件 ALC 创建失败**时，捕获模块还没加载，恰好错过最需要抓的异常。因此拆成两层：

| 层 | 是否可停用 | 职责 | 位置 |
|---|---|---|---|
| 捕获基础层 | 否，始终在线 | 契约、`CrashGuard`、分类/归一化/脱敏/去重、Sink、ReportId | `LinqCode.Abstractions`（契约）+ `LinqCode.Diagnostics`（实现） |
| 诊断模块 | 可停用，仅影响 UI/导出 | 查询最近错误、诊断面板、导出包、留存策略、状态展示 | `DiagnosticsModule`（内置模块） |

这样既满足“异常捕捉单独成模块”的组织诉求，又不会出现“负责抓异常的模块自己没加载”的空窗。**可以把捕获能力看成底座，把诊断模块看成底座之上的管理界面**；底座不可卸载，模块可懒激活。

### 8.2 来源接入点

| 来源 | 接入点 | 捕获规则 | 错误码/标签 |
|---|---|---|---|
| 内核 Kernel | `ActivationScheduler`、`ModuleRuntime.Activate/Shutdown/RequestUnload`、依赖图构建 | 捕获后先上报，再把模块置 `Faulted` 并继续抛出；不允许吞掉后假装成功 | `MOD003/004/005/006/007/008`，`ComponentId=lp.modularity` |
| 内置模块 Module | 模块 `InitializeAsync`/命令/服务内部 | 穿透到内核的异常由内核统一上报；模块只上报被自己降级/吞掉的内部异常，避免同一异常两份 | `ComponentId=模块 Id` |
| 驱动 Driver | 连接测试、打开连接、执行查询、Schema 读取的统一装饰器 | 区分“用户 SQL/连接错误”和“驱动缺陷”：前者 `Warning`、可展示；后者 `Error`；连接串必须脱敏 | `Driver.<operation>`，附 `DriverId`，不附密码 |
| 应用层 Application | `DispatcherUnhandledException`、`AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`、`SafeFireAndForget`、Shell 命令处理器、启动流程 | UI 线程兜底显示 ReportId；只有明确可恢复时才 `Handled=true`；启动失败要落盘后再退出 | `App.*`、`Shell.*`，附 `CorrelationId` |
| 用户脚本 Script | `QueryExecutor` 执行入口、脚本编译入口 | 编译/运行异常是正常业务结果，只进结果面板；仅宿主包装失败（驱动/ALC/序列化）才上报，避免把用户代码错误刷成崩溃报告 | `HOST.QUERY_FAILED` 仅展示，不弹窗、不计入熔断 |
| 插件 Plugin | `PluginLoader.Initialize`、`PluginHost.ExecuteCommandAsync`、贡献注册、渲染器/语言回调、进程插件 RPC | 宿主赋值 `PluginId`/版本，禁止插件伪造来源；按插件限流；连续失败接现有熔断；跨 ALC 立即转 DTO | `PLG010/011/016`，`Source=Plugin` |
| 进程模块 Process | `ProcessPluginHost` 等待退出、stderr、RPC fault、超时 | 父进程只记录退出码/stderr/错误码，不持有子进程异常对象 | `Source=Process`，附 `ExitCode` |
| 宿主进程 Host/Cli | `LinqCode.Host/Program` 已有 `CrashGuard`；`HostRpc.ExecuteAsync`、驱动工厂、RPC fault | 宿主进程独立上报；用 `QueryId` 作为 `CorrelationId`；错误经 `ErrorPayload.ReportId` 回传；导出包包含 host 日志摘要 | `ComponentId=lp.host`，`Source=Driver/Process` |
| AI | AI 模块内部的 Provider/工具/审批边界 | 复用应用层通道，`ComponentId=lp.ai`；密钥、完整脚本、Authorization 头必须脱敏 | `AI.*`，附 `TurnId` |

边界原则：

- **内核和插件边界“上报后继续抛”**，由上层决定降级；捕获模块不改变控制流。
- **驱动层“上报后转结果”**：连接/查询失败仍返回现有 `ConnectionTestResult`/诊断信息，不把异常抛到 UI 线程。
- **插件层“上报后转错误码”**：`PluginLoadException`/命令异常继续按现有契约传递，健康监控决定是否禁用。
- **应用层“上报后展示”**：只有 UI 兜底才弹窗，其他层不直接 `MessageBox`。
- **跨进程“各自上报、ID 关联”**：GUI 与 Host/Cli 各自安装 reporter；`ErrorPayload` 增加可选 `ReportId`，UI 拿到后可直接查宿主报告；导出时聚合两个进程的日志，不假设只有一个 `app.log`。
- **同一异常只上报一次**：加载器/插件边界先上报并抛出带 `ReportId` 的包装异常（或 `Exception.Data["LinqCode.Reported"]=true`）；内核只更新状态和熔断，不再重复 `Report`，避免一条异常两份记录。

### 8.3 契约草案

契约放在 `LinqCode.Abstractions/Diagnostics/`，**命名空间保持 `LinqCode.Diagnostics.ErrorReporting`**，减少现有 `using` 改动；实现仍留在 `LinqCode.Diagnostics`。

```csharp
namespace LinqCode.Diagnostics.ErrorReporting;

public enum ErrorSource
{
    Unknown, Kernel, Module, Driver, Application, Plugin, Process, Ai
}

public enum ErrorSeverity { Warning, Error, Fatal }

public sealed record ErrorContext(
    ErrorSource Source,
    string ComponentId,
    string Operation,
    ErrorSeverity Severity = ErrorSeverity.Error,
    string? PluginId = null,
    bool Handled = false);

public sealed record ErrorReport(
    string ReportId,
    DateTimeOffset Timestamp,
    ErrorSource Source,
    ErrorSeverity Severity,
    string ComponentId,
    string Operation,
    string ExceptionType,
    string Message,
    string? StackTrace,
    IReadOnlyList<string> InnerChain,
    string? PluginId,
    string? CorrelationId,
    bool Handled,
    string Fingerprint,
    IReadOnlyDictionary<string, string> Tags);

// 去重/限流后的聚合视图；ErrorReport 只代表“真正写入的一条”。
public sealed record ErrorGroup(
    string Fingerprint,
    int Count,
    DateTimeOffset FirstSeen,
    DateTimeOffset LastSeen);

public interface IErrorReporter
{
    string? LastReportId { get; }

    // 兼容现有调用点
    string Report(Exception exception, string source);

    string Report(Exception exception, ErrorContext context);

    IDisposable BeginScope(string operation, ErrorSource source, string componentId);

    void Flush();
}

public interface IErrorSink
{
    ValueTask WriteAsync(ErrorReport report, CancellationToken cancellationToken);
}

public interface IDiagnosticsQuery
{
    IReadOnlyList<ErrorReport> Recent(int count);

    IReadOnlyList<ErrorGroup> Groups(int count);

    ErrorReport? Find(string reportId);

    Task<string> ExportAsync(string destinationPath, CancellationToken cancellationToken);
}
```

关键约束：

- `ErrorReport` **只保存字符串和值类型**，不保存 `Exception`、`TargetSite`、`Data` 中的对象，避免插件异常把可卸载 ALC 钉住。
- `Tags` 只放非敏感标识（`DriverId`、`ModuleId`、操作类型、退出码），不放连接串、脚本正文、Token；导出前统一再过一遍脱敏。
- `Report` 与所有 Sink **不得抛出**；内部失败写 fallback 日志或计数，绝不让诊断代码制造新异常。
- `BeginScope` 用 `AsyncLocal<string>` 传递 `CorrelationId`；命令执行、驱动调用、AI 一轮对话各建一个 scope。
- `ErrorContext.ComponentId` 由调用方提供；插件来源的 `PluginId` 必须由宿主赋值，插件上下文不能自定义 `Source=Kernel`。
- 跨进程：`ErrorPayload`（`LinqCode.Abstractions.Execution`）增加可选 `ReportId`；`ExecuteQueryRequest.QueryId` 用作 `CorrelationId`；只传结构化摘要，不传 `Exception`。

### 8.4 处理管道

```text
Capture
  -> Classify      取消/用户错误/驱动缺陷/致命错误
  -> Normalize     AggregateException 展开、取最内层有意义异常、路径归一
  -> Redact        连接串、密码、Token、Authorization、API Key、可选脚本内容
  -> Fingerprint   类型 + 归一化消息 + 顶层栈帧 + 来源 + 组件
  -> Dedupe/Rate   1 分钟窗口；按组件/插件限流
  -> Sinks         JSONL 文件、内存环形缓冲、可选崩溃包
  -> Notify        UI 状态/诊断面板；仅应用层致命错误弹窗
```

分类规则：

| 类型 | 处理 |
|---|---|
| `OperationCanceledException` 且令牌已取消 | 不上报，按正常取消处理 |
| 用户 SQL 语法/对象不存在/连接失败 | `Warning`，转现有诊断/结果，不进“崩溃”列表 |
| 驱动实现缺陷（空引用、类型转换、协议错） | `Error`，附 `DriverId`，提示可上报 |
| 插件初始化/命令失败 | `Error`，附 `PluginId`，接熔断 |
| 内核状态机/依赖图失败 | `Error`，附 `MOD00x`，模块置 `Faulted` |
| `OutOfMemoryException`/`StackOverflowException`/`AccessViolationException` | 进程内不可靠，尽力记录后快速失败，依赖进程退出/系统事件 |

去重与限流：

- 指纹相同且 1 分钟内重复：只计数，不重复写文件（沿用现有 `ErrorReporter` 去重窗口）。
- 每组件默认 30 条/分钟，每插件默认 20 条/分钟；超限只记录“被抑制数量”，防止异常风暴打满磁盘。
- 内存环形缓冲默认 500 条，供诊断面板查询；文件 Sink 按大小轮转（建议 10 MB × 5）。
- Sink 写入走有界 `Channel`，满时丢最旧并计数；关闭时 `Flush` 有超时，不阻塞退出。

### 8.5 独立成模块的优点与缺点

先区分两个概念：

- **单独程序集/基础层**：所有层都能引用，负责捕获本身。
- **单独可插拔模块**：由内核按需加载，负责策略与 UI。

| 方案 | 优点 | 缺点 | 结论 |
|---|---|---|---|
| A. 纯模块（由内核加载） | 概念统一，可禁用；模块清单完整 | 引导期抓不到；内核/调度器失败时模块未加载；被禁用等于失去捕获；排查启动问题最需要它时最不可用 | 不采用 |
| B. 基础层 + 内置诊断模块（推荐） | 引导期即生效；内核/驱动/应用/插件统一入口；模块只做 UI/导出/留存，可懒加载；底座不可禁用 | 各层依赖诊断契约；需要严格的“上报后继续抛”纪律；与日志 Sink 有职责重叠 | **采用** |
| C. 维持现状（分散 catch + IErrorReporter） | 无迁移成本 | 来源不统一、无关联 ID、无查询/导出、插件错误只进日志、UI 到处弹窗 | 不采用 |
| D. 独立诊断进程 | 主进程崩溃仍可留证 | IPC/权限/隐私复杂；桌面单机收益低；崩溃时仍可能丢最后一段 | v1 不做，进程插件崩溃可由父进程观测 |

**独立出来的优点**

1. **单一入口**：内核、驱动、应用、插件都走 `Report`，ReportId、CorrelationId、指纹规则一致，用户报障只需给一个 ID。
2. **来源可判定**：`ErrorSource` + `ComponentId` + `PluginId` 让“是驱动 bug、插件 bug 还是内核 bug”可分流，便于熔断和统计。
3. **插件边界可控**：宿主统一赋值插件身份、限流、脱敏、熔断；插件不能伪造来源或刷屏。
4. **可测试**：替换 `IErrorSink` 即可断言“是否上报、来源、是否脱敏”，UI 不再依赖 `MessageBox` 才能测。
5. **可运维**：内存查询、诊断面板、导出包、留存策略集中，避免日志格式各自为政。
6. **解耦 UI**：UI 只负责展示 `ErrorReport`，不负责决定“要不要记录、记录到哪”。
7. **驱动错误分类**：能区分“用户 SQL 错”和“驱动缺陷”，避免把正常用户错误当崩溃上报。

**独立出来的缺点与代价**

1. **引导顺序**：必须在容器、模块运行时、插件加载之前安装；否则抓不到启动期异常。这是纯模块方案不可行的根本原因。
2. **契约耦合**：所有层引用异常契约，接口变更会波及全仓；需要架构测试冻结边界，避免 `LinqCode.Core` 被污染。
3. **过度捕获风险**：开发者容易 `catch` 后只上报不抛，掩盖真实缺陷；必须明确“内核/插件上报后继续抛，驱动转结果，应用层才兜底”。
4. **热路径开销**：构造 `Exception` 和抓栈昂贵；渲染器逐行、查询逐行等路径不得用异常做控制流，必要处采样。
5. **ALC 钉住风险**：保存 `Exception` 对象、`TargetSite`、`Data` 里的插件对象会让可卸载 ALC 无法回收；必须在边界立即转 `ErrorReport` 并断开引用。
6. **隐私与体积**：连接串、SQL、脚本、Token 可能进入报告；必须脱敏、默认不导出脚本正文、导出由用户主动触发。
7. **重复记录**：现有 JSONL 日志与异常 Sink 可能写两遍；建议日志只记摘要，异常 Sink 记结构化报告，二者共享 ReportId。
8. **维护成本**：Sink、轮转、指纹算法、报告 schema 版本都需要维护；v1 保持最小（文件 + 内存），不引入外部服务。
9. **命名误导**：如果叫“异常模块”，容易被理解为可卸载；文档必须写明“捕获底座始终在线，诊断模块只负责策略/UI”。

**判断**：异常捕获应当**职责独立**，但不应做成“由内核加载的纯模块”。推荐 B：`LinqCode.Diagnostics` 作为始终在线的底座，`DiagnosticsModule` 作为内置模块提供诊断面板/导出/留存。这样优点基本保留，缺点可通过边界纪律和最小实现控制。

### 8.6 DiagnosticsModule

```csharp
public sealed class DiagnosticsModule : IModule
{
    public ModuleDescriptor Descriptor { get; } = new(
        Id: "lp.diagnostics",
        Name: "Diagnostics",
        Version: "1.0.0",
        ApiVersion: "1.0",
        Kind: ModuleKind.Builtin,
        UnloadPolicy: ModuleUnloadPolicy.Never,
        Activation:
        [
            new ActivationEvent(ActivationKind.Command, "diagnostics.open"),
            new ActivationEvent(ActivationKind.Panel, "diagnostics")
        ],
        Contributions:
        [
            new CommandContribution("lp.diagnostics", "diagnostics.open", "Menu.Diagnostics.Open"),
            new PanelContribution("lp.diagnostics", "diagnostics", "Panel.Diagnostics.Title")
        ],
        Dependencies: []);
    // 其余 IModule 成员省略：面板/导出通过构造函数注入的 IDiagnosticsQuery 工作。
}
```

- 模块**不负责安装** `CrashGuard`；安装由 `App` 在容器之前完成。
- 模块加载失败或被禁用时，捕获基础层仍工作，只损失面板/导出；需有测试覆盖（ERR-10）。
- 诊断面板显示：最近错误、来源、组件、PluginId、ReportId、时间、是否已处理、抑制计数；支持复制 ID、导出。
- 导出包内容：脱敏后的 `errors.jsonl`、应用版本、OS、运行时、模块清单、最近日志摘要；默认不含脚本正文、连接串、密钥。
- 面板使用 `never` 卸载策略，避免 UI 绑定钉住可卸载上下文。

### 8.7 文件布局

| 文件 | 职责 |
|---|---|
| `src/LinqCode.Abstractions/Diagnostics/ErrorContracts.cs` | `ErrorSource/ErrorContext/ErrorReport/ErrorGroup/IErrorReporter/IErrorSink/IDiagnosticsQuery` |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorReporter.cs` | 扩展采集、scope、去重、限流、Sink fan-out |
| `src/LinqCode.Diagnostics/ErrorReporting/DiagnosticsQuery.cs` | 内存环形缓冲查询、`Groups`、按 ReportId 查找 |
| `src/LinqCode.App/Reporting/DiagnosticsHost.cs` | 容器前装配 reporter + Sink + query，其余入口从容器复用同一实例 |
| `src/LinqCode.Diagnostics/ErrorReporting/CrashGuard.cs` | 保持进程级兜底，增加 `Flush` 超时 |
| `src/LinqCode.Diagnostics/ErrorReporting/ExceptionClassifier.cs` | 取消/用户错误/驱动缺陷/内核/插件分类 |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorNormalizer.cs` | `AggregateException` 展开、内部异常链、路径归一 |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorFingerprint.cs` | 指纹算法与版本 |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorRateLimiter.cs` | 组件/插件限流与抑制计数 |
| `src/LinqCode.Diagnostics/ErrorReporting/Sinks/JsonLinesErrorSink.cs` | 轮转写入 |
| `src/LinqCode.Diagnostics/ErrorReporting/Sinks/InMemoryErrorSink.cs` | 环形缓冲 + 查询 |
| `src/LinqCode.Diagnostics/ErrorReporting/DiagnosticsExporter.cs` | 脱敏导出包 |
| `src/LinqCode.App/Composition/Modules/DiagnosticsModule.cs` | 内置模块入口；放组合层，保持 `LinqCode.Diagnostics` 不依赖模块契约 |
| `src/LinqCode.Modularity/ModuleRuntime.cs` | 激活/关闭/卸载边界上报 |
| `src/LinqCode.PluginHost/PluginHost.cs` | 命令/初始化失败上报，附 `PluginId` |
| `src/LinqCode.App/Reporting/ReportingDriverDecorator.cs` | 驱动调用装饰与分类 |
| `src/LinqCode.UI/Diagnostics/DiagnosticsPanel*.xaml(.cs)` | 面板与导出命令 |
| `tests/LinqCode.Diagnostics.Tests/*` | 分类、脱敏、限流、Sink 失败、ALC 回收 |

### 8.8 验收标准

| ID | 验收 | 判定 |
|---|---|---|
| ERR-01 | 内核激活失败 | 返回 ReportId，`Source=Kernel`，模块 `Faulted` |
| ERR-02 | 驱动连接失败 | 有 `DriverId`，无密码/完整连接串，用户错误不标 Fatal |
| ERR-03 | UI 线程异常 | 不闪退，弹窗含 ReportId，`Source=Application` |
| ERR-04 | 插件命令失败 | `PluginId` 正确，连续 3 次触发熔断，ReportId 可查 |
| ERR-05 | 插件异常后卸载 | 卸载后弱引用 `IsAlive=false`，未被异常对象钉住 |
| ERR-06 | 取消与用户 SQL 错 | 不产生崩溃报告，不刷屏 |
| ERR-07 | Sink 故障 | 主流程不受影响，fallback 日志有记录 |
| ERR-08 | 异常风暴 | 1000 次同指纹只写 1 条 + 抑制计数，内存/磁盘有界 |
| ERR-09 | 导出 | 包内无密钥/密码/脚本正文，ReportId 可关联 |
| ERR-10 | 诊断模块禁用/加载失败 | 捕获与文件 Sink 仍工作 |
| ERR-11 | 冷启动 | 诊断初始化额外耗时 < 20 ms（不含首次文件写） |
| ERR-12 | 跨进程错误 | Host 查询失败时 UI 错误含 ReportId，诊断面板能查到宿主来源，导出包含 host 日志 |

### 8.9 边界与限制

- `StackOverflowException`、`OutOfMemoryException`、`AccessViolationException` 在进程内无法可靠捕获；只能尽力落盘并快速失败，或由父进程/系统事件观测。
- 异常捕获不是“吞异常”工具：内核和插件边界必须继续抛出；只有 UI 兜底在明确可恢复时 `Handled=true`。
- 用户 SQL 语法错误、取消、超时属于业务结果，不进崩溃列表；应继续走现有诊断/状态栏。
- 报告默认本地留存，不自动上传；导出必须用户主动触发。
- 进程插件只能由父进程观测退出码/stderr/RPC 错误，不能拿到子进程完整调用栈；子进程应自行写结构化错误。
- `LinqCode.Core` 不引用诊断程序集；内核异常在 `LinqCode.Modularity` 边界捕获，保持 `LinqCode.Core` 零项目引用。
- 插件 SDK 不暴露 `IErrorReporter`：插件自身错误由宿主在初始化/命令/贡献回调边界捕获并赋 `PluginId`，避免契约程序集迁移影响插件二进制兼容。

## 9. 文件级改造清单

### 9.1 新增

| 文件 | 内容 |
|---|---|
| `src/LinqCode.Abstractions/Modules/ModuleContracts.cs` | 模块/贡献/状态/租约/加载器契约 |
| `src/LinqCode.Abstractions/Modules/ContributionContracts.cs` | 各类贡献记录 |
| `src/LinqCode.Abstractions/Ai/AiContracts.cs` | AI 契约与端口 |
| `src/LinqCode.Abstractions/Diagnostics/ErrorContracts.cs` | 异常来源/上下文/报告/上报/Sink/查询契约（命名空间保持 `LinqCode.Diagnostics.ErrorReporting`） |
| `src/LinqCode.Diagnostics/ErrorReporting/ExceptionClassifier.cs` | 取消/用户错误/驱动缺陷/内核/插件分类 |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorNormalizer.cs` | 异常展开、内部链、路径归一 |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorFingerprint.cs` | 指纹算法 |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorRateLimiter.cs` | 组件/插件限流 |
| `src/LinqCode.Diagnostics/ErrorReporting/Sinks/*` | JSONL 轮转、内存环形缓冲 |
| `src/LinqCode.Diagnostics/ErrorReporting/DiagnosticsExporter.cs` | 脱敏导出包 |
| `src/LinqCode.Diagnostics/ErrorReporting/DiagnosticsQuery.cs` | 内存查询、`Groups`、`Find` |
| `src/LinqCode.App/Reporting/DiagnosticsHost.cs` | 容器前构造 reporter/Sink/query，交给 `CompositionRoot` |
| `src/LinqCode.App/Composition/Modules/DiagnosticsModule.cs` | 诊断内置模块（面板/导出/留存）；组合层持有，底座不依赖模块契约 |
| `src/LinqCode.App/Reporting/ReportingDriverDecorator.cs` | 驱动调用装饰与分类 |
| `src/LinqCode.UI/Diagnostics/*` | 诊断面板、复制 ReportId、导出命令 |
| `tests/LinqCode.Diagnostics.Tests/*` | 分类、脱敏、限流、Sink 故障、ALC 回收 |
| `src/LinqCode.Modularity/LinqCode.Modularity.csproj` | 内核运行时项目 |
| `src/LinqCode.Modularity/ModuleRegistry.cs` | 描述符注册表 |
| `src/LinqCode.Modularity/ModuleGraph.cs` | 依赖图 |
| `src/LinqCode.Modularity/ActivationScheduler.cs` | 激活调度/单飞/超时 |
| `src/LinqCode.Modularity/LeaseManager.cs` | 租约与空闲 TTL |
| `src/LinqCode.Modularity/ModuleRuntime.cs` | `IModuleRuntime` 实现 |
| `src/LinqCode.Modularity/Loaders/BuiltinModuleLoader.cs` | 按 `descriptor.Id` 匹配 `ModuleRegistration` 并解析内置模块 |
| `src/LinqCode.PluginHost/Modules/PluginModuleLoader.cs`（+ `PluginModuleAdapter`/`PluginModuleCatalog`/`PluginModuleDescriptorFactory`） | 只做"清单描述符 ↔ `IModule`"的映射；ALC 加载与权限征询仍由 `Loading/PluginLoader.cs` 承担（ADR-0012） |
| `src/LinqCode.PluginHost/Loading/ProcessModuleLoader.cs` | 进程插件启动 + RPC 代理为 `IModule`（实际落地为 `Loading/ProcessPluginLoader.cs`，只做命令代理、不参与内核模块生命周期，见 [ADR-0011](adr/ADR-0011-process-plugins.md)） |
| `src/LinqCode.PluginHost/PluginHostServiceCollectionExtensions.cs` | `AddPluginModuleLoading()` 注册插件模块加载器并返回发现到的描述符（进程插件只需 `Loading/ProcessPluginLoader.cs`，不进内核） |
| `src/LinqCode.Modularity/ModuleManager.cs` | UI 门面：列表/激活/禁用/卸载 |
| `src/LinqCode.Modularity/ModuleStateStore.cs` | 功能开关/禁用状态 |
| `src/LinqCode.Modularity/ModuleOptions.cs` | 激活/关闭超时、熔断阈值、空闲 TTL |
| `src/LinqCode.PluginHost/Loading/PluginModuleAdapter.cs` | 把 `IPlugin` 映射为 `IModule`，插件不引用内核 |
| `src/LinqCode.Modularity/ModuleHealth.cs` | 熔断（复用现有实现） |
| `src/LinqCode.App/Composition/CompositionRoot.cs` | 容器与模块装配 |
| `src/LinqCode.App/Composition/ModuleCatalog.cs` | GUI/CLI/Host 模块清单 |
| `src/LinqCode.App/Composition/ShellServicesFactory.cs` | 绑定委托成员（示例库初始化/连接测试/恢复确认），避免 DI 解析 `Action/Func` |
| `src/LinqCode.App/Composition/AppProfile.cs` | profile 枚举 |
| `src/LinqCode.App/Composition/CommandDispatcher.cs` | 路由内置/插件命令，UI 不接触 `PluginRegistry` |
| `src/LinqCode.Drivers.EFCore/EfCoreModule.cs` | 内置驱动模块 |
| `src/LinqCode.AI/AiModule.cs` | AI 模块入口 |
| `src/LinqCode.AI/Providers/*` | Provider 适配 |
| `src/LinqCode.AI/Chat/*` | 流式对话/中间件 |
| `src/LinqCode.AI/Context/*` | 上下文组装 |
| `src/LinqCode.AI/Tools/*` | 5 个工具 |
| `src/LinqCode.AI/Approval/*` | 审批门 |
| `src/LinqCode.AI/InlineEdit/*` | diff/提案 |
| `src/LinqCode.AI/Safety/*` | SSRF/脱敏 |
| `src/LinqCode.UI/AIPanel/*` | 聊天面板、审批、diff 交互 |
| `tests/LinqCode.Modularity.Tests/*` | 内核单测 |
| `tests/LinqCode.AI.Tests/*` | AI 单测/集成 |

### 9.2 修改

| 文件 | 改动 |
|---|---|
| `src/LinqCode.Abstractions/Plugins/PluginContracts.cs` | `PluginCommandDescriptor` 增加 `DisplayName?`，作为本地化键缺失时的回退 |
| `src/LinqCode.PluginHost/PluginManifest.cs` | 增加 v2 字段与校验 |
| `src/LinqCode.PluginHost/Discovery/PluginDiscovery.cs` | 生成描述符；惰性体积检查 |
| `src/LinqCode.PluginHost/Loading/PluginLoader.cs` | 按需激活；描述符一致性校验 |
| `src/LinqCode.PluginHost/Loading/PluginLoadContext.cs` | 抽 `SharedContractPolicy` |
| `src/LinqCode.PluginHost/Loading/PluginRegistry.cs` | 与 `IContributionRegistry` 对接 |
| `src/LinqCode.PluginHost/Loading/PluginStateStore.cs` | 迁移为 `LinqCode.Modularity/ModuleStateStore.cs` 后删除，沿用 `plugin-state.json` |
| `src/LinqCode.PluginHost/Health/PluginHealthMonitor.cs` | 泛化为 `LinqCode.Modularity/ModuleHealth.cs` 后删除 |
| `src/LinqCode.PluginHost/Loading/PluginDependencyGraph.cs` | 泛化为 `ModuleGraph` 后删除，避免两份拓扑实现 |
| `src/LinqCode.PluginHost/PluginHost.cs` | 保留 `IPluginManager` 兼容门面；初始化/命令失败通过 `IModuleHealth` 上报并附 `PluginId` |
| `src/LinqCode.PluginHost/PluginHostOptions.cs` | 保留现有超时/失败窗口，作为 `ModuleOptions` 的映射来源 |
| `src/LinqCode.Diagnostics/LinqCode.Diagnostics.csproj` | 引用 `LinqCode.Abstractions`，实现上移后的异常契约 |
| `src/LinqCode.Diagnostics/ErrorReporting/ErrorReporter.cs` | 扩展 `ErrorContext`、scope、分类、限流、Sink fan-out |
| `src/LinqCode.Diagnostics/ErrorReporting/CrashGuard.cs` | 保持进程级兜底；`Flush` 增加超时与失败兜底 |
| `src/LinqCode.App/App.xaml.cs` | 容器前安装异常捕获；使用 CompositionRoot；删手工 new |
| `src/LinqCode.App/LinqCode.App.csproj` | 增加 `LinqCode.Modularity`、`LinqCode.AI` 引用；保留 `LinqCode.Diagnostics` |
| `src/LinqCode.Abstractions/Execution/ErrorPayload.cs` | 增加可选 `ReportId`；`ExecuteQueryResponse` 自动携带，协议主版本不变 |
| `src/LinqCode.Host/Program.cs` | Host 进程安装/复用 reporter；启动日志带 ReportId |
| `src/LinqCode.Host/HostRpc.cs` | 驱动/执行异常上报，`QueryId` 作 CorrelationId，错误回传 ReportId |
| `src/LinqCode.Runtime/Execution/QueryExecutor.cs`、`ProcessQuerySession.cs` | `QueryExecutor.RunAsync` 增加可选 `IErrorReporter`；仅宿主包装失败上报，用户脚本异常仍只回结果面板；失败结果透传 `ReportId` |
| `src/LinqCode.UI/LinqCode.UI.csproj` | 异常契约上移后移除 `LinqCode.Diagnostics` 项目引用 |
| `Directory.Packages.props` | 增加 `Microsoft.Extensions.AI`、`Microsoft.Extensions.DependencyInjection.Abstractions` 版本；锁文件同步 |
| `LinqCode.sln` | 加入 `LinqCode.Modularity` 与对应测试项目 |
| `src/LinqCode.UI/Shell/MainViewModel.cs` | `ShellServices` 构造；贡献命令绑定 |
| `src/LinqCode.UI/Shell/PluginCoordinator.cs` | 从 `IContributionRegistry` 读取；懒激活；执行走 `ICommandDispatcher` |
| `src/LinqCode.UI/Shell/MenuBar.xaml` | AI 菜单启用；贡献命令 |
| `src/LinqCode.UI/Shell/MainWindow.xaml.cs` | 面板/装饰宿主 |
| `src/LinqCode.UI/Dialogs/PluginManagerDialog.xaml.cs` | 改依赖 `IModuleManager`；显示 Registered/租约/激活次数 |
| `samples/plugins/Sample.InsertTemplate/plugin.json` | 升级 v2 |
| `tests/LinqCode.PluginHost.Tests/*` | v1/v2 兼容、懒激活、贡献一致性 |
| `tests/LinqCode.Architecture.Tests/ArchitectureTests.cs` | UI/AI/Modularity/Diagnostics 边界；`LinqCode.Core` 不得引用诊断实现 |
| `docs/LINQCode-编程与架构规范.md` | 增加 `LinqCode.Modularity` 与依赖 |
| `docs/LINQCode-阶段功能与验收标准.md` | 项目清单/AC 更新 |
| `docs/LINQCode-插件规范.md` | 清单 v2、贡献点、卸载策略 |

---

## 10. 分阶段实施计划

> 估算为单人有效工作量，范围是“架构改造 + 异常捕获 + AI v1”，不含 M7 更新器/跨平台。

| 阶段 | 内容 | 交付物 | 验收 | 估算 |
|---|---|---|---|---|
| P0 | 基线与护栏 | 启动/激活/卸载耗时脚本；架构测试补边界；冻结模块与异常契约 | 基线报告；测试绿 | 2 d |
| P1 | 契约与清单 v2 | `LinqCode.Abstractions` 模块/AI/异常契约；manifest v2 解析/校验；错误码 | 单测覆盖 v1/v2、贡献校验 | 4 d |
| P2 | 内核运行时 | `LinqCode.Modularity` 注册表/图/调度/租约/状态；CompositionRoot；EFCore 内置模块；`ShellServices` | 内置模块启停；依赖顺序；冷启动不退化 | 6 d |
| P2.5 | 异常捕获 | 捕获基础层扩展；内核/驱动/应用/插件/Host 边界接入；诊断模块与面板/导出 | ERR-01~12 | 6 d |
| P3 | 插件懒激活 | 发现只注册描述符；UI 从贡献注册表建菜单；示例插件 v2；权限改到激活时 | 未加载插件命令可见；点击一次加载 | 5 d |
| P4 | 卸载与进程插件 | 租约/TTL/`never` 策略；共享契约策略；进程插件 RPC PoC | 弱引用回收；UI 模块不卸载；进程命令通过 | 5 d |
| P5 | AI 模块 | MEAI Provider/Chat/Context/5 工具/审批/diff/Safety/UI 面板 | AI-01~09 | 10 d |
| P6 | 回归与文档 | 全量回归、性能对比、文档同步、插件样例 | 全量测试绿；报告 | 2 d |
| 合计 |  |  |  | **40 d 左右** |

依赖关系：P0 → P1 → P2 → P2.5 → P3 → P4；P5 可在 P2 后并行启动，但必须等 P1 契约冻结；P2.5 与 P5 可并行。P6 最后。

> 执行状态（2026-11-15 第四轮复核）：按人日加权 **≈99%（39.5/40）**，DoD 8/8。P1/P2/P2.5/P3/P4/P5 全部完成：
> `IContributionRegistry` 是唯一命令来源、三份重复实现已收编（[ADR-0010](adr/ADR-0010-shared-kernel-primitives.md)）、
> 诊断分类/归一/限流全部落地、`modules.runtime=legacy` 回退开关可用、**`kind=process` 全链路打通**
> （[ADR-0011](adr/ADR-0011-process-plugins.md)）、**冷启动基线可复现**（`scripts/measure-cold-start.ps1`，基线 905.7 ms）。
> 第四轮补齐最后一项：`PluginModuleLoader`/`PluginModuleAdapter`/`PluginModuleCatalog` 把插件**描述符**注册进
> `ModuleRegistry`（[ADR-0012](adr/ADR-0012-plugin-modules-in-kernel.md)），插件首次出现在模块表、依赖图、
> 卸载探针与诊断导出里。`PanelHost`/`CommandDispatcher` 经评估无消费者，明确不做。
> 证据见 [进度审计](LINQCode-内核组合插件优化-进度审计.md)。
> 逐条证据、文件级差异与验收核对见 **[内核组合插件优化-进度审计](LINQCode-内核组合插件优化-进度审计.md)**（该审计同时修正了旧验收报告中「进程 RPC 已完成」与「691 测试」两项过期表述）。
> 以下复选框保留原始计划形态，实际状态以上述审计为准。

### P0 详细任务

- [x] 脚本采集：`scripts/measure-cold-start.ps1`（进程外计时 → 主窗口 → 可输入；5 次取中位数；JSON 落 `artifacts/baseline/`；`-Baseline` 复现 MOD-10 门禁）。插件发现/首次激活/命令执行/卸载弱引用由 `PluginHostTests` 与 `ProcessPluginTests` 钉住，未脚本化。
- [x] 记录内存占用：冷启动报告含 `workingSetMb`（≈136 MB）与 `legacy` 对照（内核启动开销 +2.7 ms，在噪声内）；插件数量/加载耗时未单独埋点。
- [ ] 在 `ArchitectureTests` 增加：`LinqCode.Modularity` 不引用 UI/PluginHost/Runtime/Diagnostics 实现；`LinqCode.PluginHost` 不引用 `LinqCode.Modularity`（只实现 Abstractions 契约）；`LinqCode.AI` 不引用 UI/Runtime/Host；`LinqCode.UI` 不引用 `LinqCode.AI` 实现；`LinqCode.Core` 不引用诊断实现；`LinqCode.Diagnostics` 不引用 Modularity/PluginHost/UI。
- [ ] 冻结 `ModuleDescriptor`/`ModuleContribution`/激活事件字符串，后续只加不改。
- [ ] 冻结 `ErrorSource`/`ErrorContext`/`ErrorReport` schema；确定 ReportId 与指纹规则版本。
- [ ] 建特性开关 `modules.runtime=legacy|v2`，默认 v2，可回退。

### P1 详细任务

- [ ] 新增模块/贡献/AI/异常契约（第 3、7、8 节）；异常契约上移到 `LinqCode.Abstractions`，命名空间不变。
- [ ] `PluginManifest` 增加 `manifestVersion/kind/unload/activation/contributions`。
- [ ] JSON 解析与校验：贡献 ID 唯一、kind-capability 匹配、激活目标存在、插件 UI 贡献拒绝。
- [ ] v1 兼容：无 `manifestVersion` 按 `onStartup` 全量加载，记录弃用警告。
- [ ] 单元测试：合法 v2、未知贡献、目标缺失、插件 panel、重复命令、超限。

### P2 详细任务

- [ ] 新建 `LinqCode.Modularity`，迁移/泛化 `PluginDependencyGraph`。
- [ ] 实现 `ModuleRegistry`、`ActivationScheduler`、`LeaseManager`、`ModuleRuntime`。
- [ ] 实现 `CompositionRoot`，接管现有核心服务与 `MainWindow`。
- [ ] 实现 `BuiltinModuleLoader` 与 `AddPluginModuleLoading()` 扩展；插件/进程加载器在 P3/P4 补齐。
- [ ] `MainViewModel` 改 `ShellServices` 构造；行为不变。
- [ ] EFCore 驱动注册为内置模块（`onStartup` 或 `onConnection`），从 `App.xaml.cs` 移出。
- [ ] 插件管理仍走 `IPluginManager` 适配器，避免 UI 大改。
- [ ] 测试：依赖顺序、循环、单飞、激活超时、禁用/启用。

### P2.5 详细任务

- [ ] 移动异常契约到 `LinqCode.Abstractions`（P1 已建同命名空间契约；本阶段删除 `LinqCode.Diagnostics` 内的旧定义并统一引用）。
- [ ] 扩展 `ErrorReporter`：`ErrorContext`、`CorrelationId` scope、分类、指纹、去重、限流、Sink fan-out。
- [ ] 实现 JSONL 轮转 Sink、内存环形缓冲、导出包；所有 Sink 不得抛出，失败走 fallback。
- [ ] `App` 在容器前安装 `CrashGuard` 与 Dispatcher 兜底；`SafeFireAndForget` 统一走 reporter。
- [ ] 内核接入：`ModuleRuntime` 激活/关闭/卸载、依赖图失败上报并继续抛出。
- [ ] 驱动接入：`ReportingDriverDecorator` 分类用户错误/驱动缺陷，连接串脱敏。
- [ ] 插件接入：初始化/命令失败附 `PluginId`，跨 ALC 立即转 `ErrorReport`，接熔断与限流。
- [ ] 进程接入：退出码/stderr/RPC fault/超时；不持有子进程异常对象。
- [ ] Host/Cli 接入：`HostRpc`/`QueryExecutor` 上报，`QueryId` 作关联 ID，`ErrorPayload.ReportId` 回传；导出聚合宿主日志。
- [ ] 异常契约上移到 Abstractions 后，移除 `LinqCode.UI` 的 `LinqCode.Diagnostics` 引用并补架构测试。
- [ ] `DiagnosticsModule` + 诊断面板（查询、复制 ReportId、导出）；懒激活，`never` 卸载。
- [ ] 测试 ERR-01~12，重点覆盖 ALC 不钉住、Sink 故障、异常风暴、跨进程 ReportId、模块禁用仍捕获。
- [ ] 测量诊断初始化对冷启动的影响（目标 < 20 ms）。

### P3 详细任务

- [ ] `PluginDiscovery` 只生成描述符；不加载程序集。
- [ ] `PluginCoordinator` 改读 `IContributionRegistry`，菜单在插件未加载时可见。
- [ ] 命令点击触发 `ActivateForContributionAsync`；执行后归还租约。
- [ ] 权限征询移到首次激活；拒绝时命令置灰/提示。
- [ ] 示例插件 v2；更新打包脚本复制新清单。
- [ ] 测试：未加载可见、点击加载一次、禁用后不可执行、权限拒绝不加载。

### P4 详细任务

- [ ] 租约计数、空闲 TTL、`never/manual/idle` 策略；反向依赖检查 `MOD007`。
- [ ] `SharedContractPolicy` + 架构测试（新增契约项目必须登记）。
- [ ] 卸载探测失败只记录 `MOD006`，不阻塞 UI。
- [ ] 进程插件：`IPluginRpc`、命名管道握手、命令代理、超时/取消、崩溃隔离。
- [ ] 进程插件样例（仅测试用，不发布）。
- [ ] 测试：弱引用回收、UI 绑定模块拒绝卸载、进程命令/崩溃。

### P5 详细任务

- [x] `LinqCode.AI` 实现 MEAI `IChatClient` 适配、流式、取消、错误分类。
- [x] 5 个 `AIFunction`，全部薄封装既有服务。
- [x] 审批中间件与拒绝原因回传。
- [x] `AiEditProposal` + UI diff 装饰 + 接受/拒绝。
- [x] SSRF/脱敏/上限/密钥。
- [x] AI 面板：聊天、工具调用、审批、diff 操作。
- [x] AI 菜单启用；懒激活；关闭面板释放流资源。
- [x] 测试完成（AI001–AI013 单测）；真实端点手工验收待配置密钥后补做（见验收报告“已知问题”）。

### P6 详细任务

- [x] `dotnet build LinqCode.sln -warnaserror`、`dotnet test`（Release，691/691 通过）。
- [x] 回归基线：锁定还原、CLI 全流程样例、冷启动 810/824/801 ms；M7 手工全流程清单未逐项重跑（见验收报告“已知问题”）。
- [x] 更新文档/项目清单/依赖台账/锁文件。
- [x] 输出“架构优化验收报告”（`docs/LINQCode-架构优化验收报告.md`）。

> 阶段执行状态与证据汇总见 `docs/LINQCode-架构优化验收报告.md`。

---

## 11. 验收标准

### 11.1 新模块/插件

| ID | 验收 | 判定 |
|---|---|---|
| MOD-01 | 未加载插件命令可见 | 菜单项存在，插件状态 `Registered` |
| MOD-02 | 首次点击加载且只加载一次 | 并发 10 次点击，初始化 1 次 |
| MOD-03 | 依赖顺序正确 | 依赖先激活；循环拒绝 `MOD002` |
| MOD-04 | 租约卸载 | 租约非 0 时拒绝 `MOD005`；归零后可卸载 |
| MOD-05 | 弱引用回收 | 卸载后 10 次 GC，`WeakReference.IsAlive=false` |
| MOD-06 | UI 模块不卸载 | `never` 模块 `UnloadAsync` 被拒绝/无操作 |
| MOD-07 | 内置模块功能开关 | 禁用后贡献消失，重启保持 |
| MOD-08 | 描述符一致性 | 运行时注册 ID 与清单不一致 `PLG019` |
| MOD-09 | v1 兼容 | v1 插件仍可全量加载并执行命令 |
| MOD-10 | 冷启动 | 可输入时间不超过 P0 基线 + 5%（基线 905.7 ms / p95 912 ms，复测 916 ms ≤ 951 ms；`scripts/measure-cold-start.ps1 -Baseline`） |
| MOD-11 | 反向依赖 | 仍有活动依赖方时禁用/卸载返回 `MOD007` |
| MOD-12 | 依赖租约 | 被依赖模块不会因 idle TTL 在依赖方活动时被卸载 |

### 11.2 AI

见 7.8：AI-01~09。

### 11.3 异常捕获

见 8.8：ERR-01~12。额外要求：

- 插件命令异常后执行卸载，`WeakReference.IsAlive=false`。
- 诊断模块禁用/加载失败时，文件 Sink 仍记录。
- 导出包人工抽查，确认无密码、Token、连接串、脚本正文。

### 11.4 回归命令

```powershell
dotnet build LinqCode.sln -c Release -warnaserror
dotnet test -c Release
```

手工：

1. 启动 → 打开工具菜单 → 确认插件命令在未加载时可见。
2. 点击插件命令 → 确认只加载一次并插入模板。
3. 打开/关闭插件管理器 → 验证状态、租约、卸载。
4. 卸载无 UI 插件 → 弱引用回收；尝试卸载 UI 模块 → 被拒绝。
5. 制造一次驱动连接失败和一次插件命令失败 → 诊断面板能查到来源、PluginId、ReportId；导出包无敏感信息。
6. 配置 AI → 打开面板 → 5 个工具各执行一次 → 审批拒绝/接受 → diff 接受/拒绝。
7. 跑 M7 全流程回归清单。

---

## 12. 风险与回滚

| 风险 | 影响 | 缓解 | 回滚 |
|---|---|---|---|
| ALC 卸载不彻底 | 内存不回收 | 租约 + 弱引用；UI 模块 `never`；不承诺立即回收 | 标记 `MOD006`，重启释放 |
| WPF/UI 绑定钉住插件 | 无法卸载 | 插件禁止 UI 贡献；面板只内置 | 关闭该插件卸载能力 |
| DI 单例持有插件类型 | 泄漏 | 插件服务不注册为根单例；租约释放；代码评审 | 改为工厂/作用域 |
| 贡献描述符与实现不一致 | 菜单点了找不到命令 | 激活后校验，`PLG019`；集成测试 | 回退到 v1 全量加载 |
| 契约频繁变更 | 插件兼容性差 | 冻结 v1 贡献点；apiVersion 主版本；变更需 AC | 保留 v1 清单解析 |
| 权限弹窗过多 | 体验差 | 发现不弹窗，首次激活弹；会话内授权 | 设置中批量管理 |
| 进程插件安全边界 | 误以为沙箱 | 明确“进程隔离≠安全沙箱”；白名单/签名 | 关闭进程插件开关 |
| AI SSRF/密钥泄漏 | 安全事件 | 端点校验、重定向复检、密文存储、脱敏 | 禁用 AI 模块 |
| 组合根迁移引入回归 | 启动失败 | 特性开关 `modules.runtime=legacy`；P0 基线 | 切回 legacy |
| 过度抽象 | 开发变慢 | 只冻结 7 类贡献（外部 4 类）；无第二个实现不抽象 | 删除未使用贡献点 |
| 异常捕获吞掉缺陷 | 真实 bug 被隐藏 | 明确边界纪律：内核/插件上报后继续抛，驱动转结果，应用层才兜底；代码评审 | 关闭额外捕获，保留进程兜底 |
| 诊断写盘阻塞/异常风暴 | UI 卡顿、磁盘膨胀 | 有界 Channel、按组件限流、文件轮转、满时丢最旧 | 关闭文件 Sink，仅保留内存 |
| 插件异常钉住 ALC | 卸载后内存不回收 | 边界立即转 `ErrorReport`，不保存 `Exception`/`TargetSite`/`Data` | 重启释放，标记 `MOD006` |
| 异常契约上移造成依赖环 | 构建失败 | 契约只放 `LinqCode.Abstractions`（仅依赖 Core）；架构测试守护 | 契约移回 `LinqCode.Diagnostics`，AI 改用 `ILogger` |

---

## 13. 待评审决策

| 编号 | 决策 | 推荐 |
|---|---|---|
| D1 | 内核项目命名 | `LinqCode.Modularity`；不并入 `LinqCode.PluginHost`，避免 CLI/Host 依赖插件宿主 |
| D2 | 是否引入 McMaster | 暂不；保留自研加载器，P4 做 PoC 后再定 |
| D3 | 插件是否允许面板 | v1 不允许；后续如需要，宿主渲染键值模型，不加载插件 XAML |
| D4 | AI 契约位置 | `LinqCode.Abstractions/Ai`，不新增 `LinqCode.AI.Abstractions`，避免契约项目扩散 |
| D5 | AI 卸载策略 | v1 `never`；关闭面板只释放流/缓存 |
| D6 | CLI/Host 迁移 | v1 只迁 GUI；CLI/Host 保持现状，P6 后另开任务 |
| D7 | 插件 UI 贡献 | 仅内置模块；外部插件通过命令打开宿主对话框 |
| D8 | AI Provider 包 | `Microsoft.Extensions.AI` + OpenAI 兼容适配；Azure/OpenRouter 通过 endpoint 兼容，MCP 延后 |
| D9 | 异常捕获形态 | 基础层始终在线 + 内置 `DiagnosticsModule`（面板/导出/留存）；不做“由内核加载的纯模块” |
| D10 | 异常契约位置 | `LinqCode.Abstractions/Diagnostics`，命名空间保持 `LinqCode.Diagnostics.ErrorReporting` |
| D11 | 用户脚本/取消是否上报 | 不上报为崩溃；用户 SQL 错记 `Warning`，取消不上报 |
| D12 | 外部插件设置页 | v1 不提供；`settings` 仅内置模块，避免未定义 schema |
| D13 | 诊断模块位置 | `DiagnosticsModule` 放 `LinqCode.App/Composition/Modules`；`LinqCode.Diagnostics` 只做捕获底座 |
| D14 | 组合数据形态 | `ShellServices` 按 5 个子记录分组；UI 管理走 `IModuleManager` 门面 |
| D15 | 插件与内核契约 | 插件只实现 `IPlugin`；`PluginModuleAdapter` 适配为 `IModule`，插件 SDK 不引用 `LinqCode.Modularity` |
| D16 | 跨进程错误关联 | `ErrorPayload` 增加可选 `ReportId`，`QueryId` 作 CorrelationId，不传异常对象 |
| D17 | 模块加载边界 | `IModuleLoader` 按 `ModuleKind` 注册；权限征询、ALC 创建、进程启动都在加载器内，内核不依赖插件权限 |
| D18 | 用户脚本异常分类 | 编译/运行错误只进结果面板，不进崩溃报告；只有宿主包装/驱动/序列化失败才上报 |

---

## 14. 文档同步清单

- [x] `docs/LINQCode-编程与架构规范.md`：新增 `LinqCode.Modularity`/`InstructionAssistant` 行；更新依赖图；明确 UI 不引用 `LinqCode.AI` 实现；增加“异常捕获底座不可禁用、诊断模块只做 UI/策略”的边界。
- [x] `docs/LINQCode-阶段功能与验收标准.md`：项目清单（#20–#27）、AC-MOD-01~12、ERR-*、AC-ARCH-03/04/05、AI-01~09 与 §22 P1–P6 补充验收。
- [x] `docs/LINQCode-插件规范.md`：清单 v2、贡献点白名单、激活事件、卸载策略、v1 兼容、`kind=process` 拒绝。
- [x] `docs/LINQCode-架构增强设计.md`：模块分型、内置加载器对齐、进程插件保留、贡献点冻结。
- [x] `docs/LINQCode-依赖与许可证台账.md`：新增 `Microsoft.Extensions.AI`（MIT，P5 采用）；MCP 延后未引入；McMaster 未采用。
- [x] `README`/构建脚本：新增 `README.md`（环境/构建/测试/运行/AI 配置）；发布清单见 `docs/LINQCode-架构优化验收报告.md`（打包体积门禁仍超限，待产品决策）。

---

## 15. 完成定义（Definition of Done）

1. `LinqCode.Modularity` 与契约落地，内置模块与外部插件走同一注册表。
2. 插件未加载时贡献可见；首次使用按事件激活；依赖/权限/超时/熔断行为与现有测试一致。
3. UI 绑定模块不进入卸载路径；无 UI 插件卸载后弱引用可回收。
4. `MainViewModel` 只接收 `ShellServices`（5 个子记录）；UI 管理通过 `IModuleManager`；组合根只做模块清单与容器。
5. AI 模块以 MEAI 实现 5 个工具、审批、diff、SSRF/密钥保护；UI 只依赖契约。
6. 异常捕获底座在容器前安装；内核/驱动/应用/插件异常带来源与 ReportId 进入同一通道；诊断模块禁用后捕获仍工作；插件异常不影响 ALC 回收。
7. 架构测试、单元测试、全流程回归全部通过，冷启动不退化。
8. 文档、依赖台账、锁文件同步完成。
