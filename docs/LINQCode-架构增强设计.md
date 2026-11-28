# 参考LinqPad：架构增强设计

> 配套文档：
> [开发架构文档](LINQCode开发架构文档.md) ·
> [四子系统深挖](LINQCode-四个子系统深挖.md) ·
> [编程与架构规范](LINQCode-编程与架构规范.md) ·
> [插件规范（接口与加载机制）](LINQCode-插件规范.md)
> 版本：v1.0
> 内容：架构优化、插件体系与规范、异常与稳定性、国际化、跨平台依赖治理

---

## 0. 本次要解决的 5 个问题

| # | 问题 | 现状 | 目标 |
|---|---|---|---|
| 1 | 架构耦合 | 模块清单清晰，但缺少契约层与组合根，UI 易穿透到实现 | 内核/外壳分离，契约先行 |
| 2 | 无插件体系 | 只有数据驱动扩展 | 四类插件 + 生命周期 + 权限 + 隔离 |
| 3 | 异常不可控 | 只规定了「不吞异常」 | 分层兜底 + 进程隔离 + 恢复 + 上报 |
| 4 | 硬编码文案 | 未设计 | 资源化 + 语言包 + 内容本地化 |
| 5 | 平台依赖分散 | 直接调 WPF/Win32/DPAPI | 平台抽象 + 多目标 + 能力探测 + 降级 |

---

# 第一部分 架构优化

## 1. 优化原则

1. **内核可独立运行**：不启动 WPF 也能编译、执行、出结果（CLI 已验证这条路）。
2. **契约与实现分离**：跨模块只认接口与 DTO，不认具体类。
3. **组合根唯一**：对象图只在一个地方组装，其他模块不 `new` 服务。
4. **失败可隔离**：任何插件、脚本、驱动、UI 面板出错，不能拖垮内核。
5. **平台能力可探测**：缺什么降级什么，不在业务代码里写 `if (Windows)`。

## 2. 目标分层

```
┌──────────────────────────────────────────────────────────────┐
│ 组合根  LinqCode.App（唯一 new 服务的地方）                         │
│  选择 UI / CLI 宿主，装配平台实现、插件、日志、本地化          │
└───────────────┬──────────────────────────────┬───────────────┘
                │                              │
┌───────────────▼──────────────┐  ┌────────────▼──────────────┐
│ 外壳  LinqCode.UI (WPF) / LinqCode.Cli   │  │ 宿主  LinqCode.Host（脚本进程）  │
└───────────────┬──────────────┘  └────────────┬──────────────┘
                │  只依赖契约                   │
┌───────────────▼──────────────────────────────▼───────────────┐
│ 契约  LinqCode.Abstractions（接口 + DTO + 错误模型 + 插件契约）     │
└───────────────┬──────────────────────────────┬───────────────┘
                │                              │
┌───────────────▼──────────────┐  ┌────────────▼──────────────┐
│ 应用  LinqCode.Runtime             │  │ 协议  LinqCode.Protocol          │
│ 编译/执行/结果/设置/NuGet     │  │ IPC 消息与版本             │
└───────────────┬──────────────┘  └────────────┬──────────────┘
                │                              │
┌───────────────▼──────────────────────────────▼───────────────┐
│ 内核  LinqCode.Core（查询模型/对象图/纯逻辑，零 UI 零 I/O 依赖）    │
└──────────────────────────────────────────────────────────────┘

横切：
  LinqCode.Platform.Abstractions + LinqCode.Platform.{Windows,Mac,Linux}
  LinqCode.Localization
  LinqCode.Diagnostics（日志/崩溃/指标）
  LinqCode.PluginHost（发现/加载/隔离/生命周期）
```

## 3. 项目矩阵（优化后）

| 项目 | 目标框架 | 允许依赖 | 说明 |
|---|---|---|---|
| `LinqCode.Core` | `net10.0` | 仅 BCL | 查询模型、对象图、纯逻辑 |
| `LinqCode.Abstractions` | `net10.0` | Core | 接口、DTO、错误模型、插件契约 |
| `LinqCode.Protocol` | `net10.0` | Core、Abstractions | IPC 消息、版本协商 |
| `LinqCode.Runtime` | `net10.0` | Core、Abstractions、Protocol | 编译/执行/结果/设置 |
| `LinqCode.Platform.Abstractions` | `net10.0` | Abstractions | 平台能力接口 |
| `LinqCode.Platform.Windows` | `net10.0-windows` | Platform.Abstractions | DPAPI、注册表、Win32 |
| ~~`LinqCode.Platform.Mac`~~ | — | — | **已删除**：macOS 由 Arc 便携平台层承担 |
| ~~`LinqCode.Platform.Linux`~~ | — | — | **已删除**：Linux 由 Arc 便携平台层承担 |
| `LinqCode.Localization` | `net10.0` | Abstractions | 资源、语言切换、内容回退 |
| `LinqCode.Diagnostics` | `net10.0` | Abstractions | 日志、崩溃、指标、脱敏 |
| `LinqCode.PluginHost` | `net10.0` | Abstractions、Diagnostics | 插件发现/加载/隔离 |
| `LinqCode.Host` | `net10.0` | Runtime、Protocol | 脚本宿主进程 |
| `LinqCode.UI` | `net10.0-windows` | Abstractions、Protocol、Localization | WPF 外壳 |
| `LinqCode.Cli` | `net10.0` | Runtime、Protocol、Localization | LPRun 等价 |
| `LinqCode.App` | `net10.0-windows` | 全部 | 组合根与入口 |
| `LinqCode.Extensibility` | `net10.0` | Abstractions | 对外 SDK（驱动/插件作者用） |

**必须**：`LinqCode.UI` 不得引用 `LinqCode.Host`、`LinqCode.Runtime.Compilation` 内部类型，只通过 `Abstractions` 与 `Protocol`。
**必须**：`LinqCode.Core` 的 `PackageReference` 为空（测试项目除外）。

> **项目数量口径**：本表只列产品项目（16 个）；权威清单以《阶段功能与验收标准》1.1 节为准（22 个 = 19 产品 + 3 测试）。两者冲突时以后者为准。

## 4. 组合根与依赖注入

只允许 `LinqCode.App` 使用容器（`Microsoft.Extensions.DependencyInjection`）。其他项目用构造函数注入。

```csharp
// 组合根：唯一装配点
var services = new ServiceCollection();

services.AddSingleton<IPlatformServices>(_ => PlatformFactory.CreateCurrent());
services.AddSingleton<IClock, SystemClock>();
services.AddSingleton<ILocalizer>(_ => Localizer.Load(settings.UiCulture));
services.AddSingleton<IErrorReporter, ErrorReporter>();
services.AddSingleton<IPluginHost, PluginHost>();

services.AddSingleton<IQueryCompiler, RoslynQueryCompiler>();
services.AddSingleton<IExecutionEngine, ExecutionEngine>();
services.AddSingleton<IResultsFormatter, HHtmlFormatter>();

// 按宿主形态选择外壳
if (args.Ui) services.AddSingleton<IShell, WpfShell>();
else services.AddSingleton<IShell, CliShell>();
```

规则：

- **必须**：服务生命周期显式（Singleton/Scoped/Transient），禁止捕获 Scoped 到 Singleton。
- **必须**：不使用 Service Locator；需要运行时解析时注入 `Func<T>` 工厂。
- **应该**：一个接口最多一个生产实现；测试替身除外。

## 5. 跨进程协议版本化

```csharp
// LinqCode.Protocol：握手 + 版本协商
public sealed record HelloRequest(int ProtocolVersion, string HostVersion, string[] Capabilities);
public sealed record HelloResponse(int ProtocolVersion, bool Accepted, string? Reason);

public sealed record ExecuteQueryRequest(
    string QueryId,
    string AssemblyPath,
    string? PdbPath,
    string? ConnectionName,
    IReadOnlyList<string> Args);

public sealed record ResultChunk(string QueryId, long Sequence, ResultPayload Payload);
```

**必须**：协议版本不兼容时明确拒绝并提示升级，不做「尽力解析」。
**必须**：新增字段可选、有默认值；删除/改语义必须升主版本。
**应该**：消息带 `Sequence`，支持乱序检测与重放保护。

---

# 第二部分 插件体系与插件规范

## 6. 插件类型

| 类型 | 扩展点 | 典型场景 | 隔离 |
|---|---|---|---|
| 数据驱动插件 | `DataContextDriver` | MySQL/PostgreSQL/Oracle 驱动 | 独立 ALC |
| 结果渲染插件 | `IResultRenderer` | 自定义对象图渲染、图表 | 独立 ALC |
| 命令插件 | `ICommandProvider` | 新增菜单/工具栏/脚本工具 | 独立 ALC |
| 语言插件 | `ILanguageProvider` | 新语言高亮/编译/执行 | 独立 ALC（编译在宿主） |

> 主题不单独做插件：主题就是资源字典 + 颜色令牌，放 `themes/` 目录即可，避免过度设计。

### 6.1 模块内核（P1–P4 实现对齐）

外部插件与内置模块是两条链路：

| 维度 | 外部插件（`LinqCode.PluginHost`） | 内置模块（`LinqCode.Modularity`） |
|---|---|---|
| 清单 | `plugin.json`（manifestVersion 2） | `ModuleDescriptor`（代码注册） |
| 隔离 | 独立 ALC / 预留进程 | 主进程容器 |
| 实现范围 | 已实现 assembly 插件 | 已实现 `ModuleKind.Builtin` |
| 激活 | `onStartup` / `onDemand` / `onCommand:<id>` | `Startup` / `Command` / `Panel` / `Connection` / `Language` / `OnDemand` |
| 卸载 | 租约 + 弱引用 + 空闲 TTL | `Manual` / `Idle` / `Never`；UI 模块必须 `Never` |

约束：

- `LinqCode.Modularity` 只引用 `LinqCode.Abstractions`；模块工厂在激活时才创建实例。
- `ModuleKind.Plugin` / `ModuleKind.Process` 已在契约中冻结，但 v1 只注册 `BuiltinModuleLoader`；外部插件仍走 `LinqCode.PluginHost`，未适配为模块。
- 模块失败只影响自身（`Faulted`），不阻断启动；状态持久化在 `ModuleStateStore`。
- AI 是内置懒模块：`Registered` 时贡献可见，命令/面板事件触发后 `Active`；`UnloadPolicy=Never`。

## 7. 插件契约（对外冻结）

```csharp
namespace LinqCode.Extensibility;

public interface IPlugin
{
    PluginMetadata Metadata { get; }
    ValueTask InitializeAsync(IPluginContext context, CancellationToken ct);
    ValueTask ShutdownAsync(CancellationToken ct);
}

public sealed record PluginMetadata(
    string Id,
    string Name,
    string Version,
    string ApiVersion,
    PluginCapabilities Capabilities);

[Flags]
public enum PluginCapabilities
{
    None = 0,
    DataContextDriver = 1 << 0,
    ResultRenderer = 1 << 1,
    Commands = 1 << 2,
    Language = 1 << 3,
}

public interface IPluginContext
{
    IReadOnlyDictionary<string, string> Settings { get; }
    ILogger Logger { get; }
    IPlatformServices Platform { get; }
    string PluginDataFolder { get; }
    void RegisterDataContextDriver(DataContextDriver driver);
    void RegisterResultRenderer(IResultRenderer renderer);
    void RegisterCommands(IEnumerable<ICommandDescriptor> commands);
}
```

**必须**：插件只通过 `IPluginContext` 获取能力，禁止直接引用宿主内部类型。
**必须**：插件不得访问 `Application.Current`、`MainWindow`、数据库连接仓库单例。

## 8. 插件清单 `plugin.json`

```json
{
  "id": "contoso.mysql",
  "name": "MySQL Driver",
  "version": "1.0.0",
  "apiVersion": "1.0",
  "publisher": "Contoso",
  "description": "MySQL data context driver",
  "entryAssembly": "Contoso.MySql.Driver.dll",
  "entryType": "Contoso.MySql.Driver.MySqlPlugin",
  "capabilities": ["dataContextDriver"],
  "requires": {
    "host": ">=1.0 <2.0",
    "runtime": "net10.0"
  },
  "dependencies": [
    { "id": "contoso.common", "version": ">=1.2" }
  ],
  "permissions": ["fileRead", "network"],
  "signature": "base64..."
}
```

字段规则：

| 字段 | 必须 | 说明 |
|---|---|---|
| `id` | 是 | 反向域名，全局唯一，不可变 |
| `version` | 是 | SemVer |
| `apiVersion` | 是 | 插件 API 主版本；不兼容直接拒绝加载 |
| `entryType` | 是 | 实现 `IPlugin` 的类型全名 |
| `capabilities` | 是 | 声明扩展点，未声明的注册调用直接拒绝 |
| `permissions` | 是 | 默认最小权限；未声明即无权限 |
| `signature` | 否（v1） | 市场分发时必填 |

## 9. 插件生命周期状态机

```
Discovered → Validated → Loaded → Initialized → Active
                  │          │          │
                  │          │          └→ Faulted（初始化异常）
                  │          └→ Rejected（版本/权限/签名不符）
                  └→ Invalid（清单缺失/格式错误）

Active → Disabled（连续失败 N 次 / 用户禁用） → Unloaded
```

规则：

- **必须**：每个插件独立 `AssemblyLoadContext`（`isCollectible: true`）。
- **必须**：`InitializeAsync` 超时（默认 10s），超时即置 `Faulted`，不阻塞启动。
- **必须**：插件异常在边界捕获，记录后继续；连续 3 次失败自动 `Disabled`。
- **必须**：卸载前清理事件订阅与静态引用，否则记录泄漏警告。
- **应该**：插件加载失败只影响自身，UI 显示「插件不可用 + 原因」。

## 10. 插件权限模型

| 权限 | 允许行为 | 默认 |
|---|---|---|
| `fileRead` | 读用户选定目录/临时目录 | 拒绝 |
| `fileWrite` | 写插件数据目录/临时目录 | 拒绝 |
| `network` | 出站 HTTP | 拒绝 |
| `process` | 启动外部进程 | 拒绝 |
| `aiTools` | 注册 AI 工具 | 拒绝 |
| `clipboard` | 读写剪贴板 | 拒绝 |

**必须**：首次加载时展示权限清单，用户确认后才 `Active`。
**必须**：权限变更（升级后新增权限）重新征询。
**应该**：文件访问只允许「用户显式选择的目录」与「插件数据目录」，不做全盘访问。

## 11. 插件隔离与边界

| 风险 | 措施 |
|---|---|
| 依赖冲突 | 每插件独立 ALC；依赖随包分发 |
| 崩溃 | 进程内插件异常捕获；标记为不可信的可选进程外宿主 |
| 内存泄漏 | 可卸载 ALC + 卸载后弱引用检测 |
| 越权 | 能力声明 + 权限确认 + API 面最小化 |
| 供应链 | 签名校验（v2）、来源白名单、哈希记录 |
| 版本漂移 | `apiVersion` 严格匹配，`host` 范围校验 |

> 进程内插件**无法真正沙箱化**。若需要强隔离（如 AI 生成插件），走「进程外插件宿主」，通过 `LinqCode.Protocol` 通信。v1 不做，保留接口。

## 12. 插件开发规范（给插件作者）

**必须**：

1. 只引用 `LinqCode.Extensibility`，不引用 `LinqCode.UI`/`LinqCode.Host`/`LinqCode.Runtime` 内部。
2. 所有公开类型带 XML 文档注释（中文或英文均可，需一致）。
3. 不启动后台线程；需要异步用 `InitializeAsync` 并支持取消。
4. 不缓存 `IPluginContext` 之外的对象；不持有 UI 元素。
5. 不在 `InitializeAsync` 中做网络/磁盘重操作；延迟到首次使用。
6. 提供 `plugin.json` 与图标；版本遵循 SemVer。
7. 附带一个最小示例与自检（加载 → 注册 → 释放）。

**应该**：

- 提供一个 `README.md`，写清能力、权限、依赖、已知限制；
- 提供一个冒烟测试项目，验证在无 UI 环境下可加载。

## 13. 插件加载代码骨架

```csharp
public sealed class PluginHost : IPluginHost
{
    private readonly Dictionary<string, PluginHandle> _plugins = new(StringComparer.OrdinalIgnoreCase);

    public async Task LoadAllAsync(CancellationToken ct)
    {
        foreach (var dir in DiscoverPluginDirectories())
        {
            try
            {
                var manifest = PluginManifest.Load(dir);          // 校验清单
                if (!manifest.IsCompatibleWithHost()) { continue; }

                var alc = new AssemblyLoadContext(manifest.Id, isCollectible: true);
                var handle = await PluginHandle.CreateAsync(alc, manifest, ct);
                _plugins[manifest.Id] = handle;
            }
            catch (Exception ex)
            {
                // 插件边界：失败不影响其他插件与主程序
                _logger.LogError(ex, "插件加载失败：{Directory}", dir);
            }
        }
    }

    public async ValueTask UnloadAsync(string id)
    {
        if (!_plugins.Remove(id, out var handle)) return;
        await handle.ShutdownAsync();
        handle.Unload();          // 触发 ALC 卸载
        handle = null;            // 断开最后引用
        GC.Collect();             // 仅诊断模式执行
    }
}
```

---

# 第三部分 异常处理与稳定性设计

## 14. 先明确目标

**不能承诺「永不崩溃」**。可承诺的是：

1. 用户脚本崩溃 → IDE 不受影响，可继续工作；
2. UI 未处理异常 → 记录、提示、尽量继续，必要时安全重启；
3. 数据不丢：自动保存 + 崩溃恢复；
4. 每个异常都有归属、有日志、有可读提示；
5. 同一故障不反复弹窗（去重/熔断）。

## 15. 异常分层策略

| 层 | 策略 | 典型处理 |
|---|---|---|
| 脚本/用户代码 | 完全隔离 | 宿主捕获 → 结构化错误 → 结果面板红块 |
| 插件 | 边界捕获 + 熔断 | 记录 → 禁用插件 → 提示 |
| 驱动 | 边界捕获 | 连接失败提示，不崩溃 |
| 应用服务 | 可预期失败用 `Result` | 编译错误、连接失败、文件不存在 |
| UI 命令 | 统一命令包装器 | 捕获 → 提示 → 记日志 |
| 全局兜底 | 最后防线 | 记录 + 恢复 + 安全退出 |
| 进程级 | 看门狗 | 宿主崩溃自动重建；GUI 崩溃生成转储 |

## 16. 错误分类

```csharp
public enum ErrorKind
{
    Expected,     // 可预期：编译错误、连接失败、文件不存在
    Recoverable,  // 可恢复：网络超时、临时占用、限流
    Fault,        // 缺陷：空引用、越界、状态非法
    Fatal         // 致命：OOM、栈溢出、进程崩溃
}
```

| 类型 | 表达方式 | 用户看到 |
|---|---|---|
| Expected | `Result<T>` / `TryX` | 内联提示，不弹窗 |
| Recoverable | 异常 + 重试策略 | 重试进度 / 稍后重试 |
| Fault | 异常 + 日志 + 报告 | 错误对话框 + 诊断 ID |
| Fatal | 进程终止 + 转储 | 崩溃报告 + 恢复入口 |

**必须**：Expected 不用异常；Fault 不吞。
**必须**：所有面向用户的错误带 `Code`（稳定字符串）与 `MessageKey`（本地化键）；`Code` 的前缀段位见[编程与架构规范 §7.3](LINQCode-编程与架构规范.md#73-全局错误码段位)，插件沿用 `PLG###`。

```csharp
public readonly record struct ErrorDescriptor(
    string Code,            // 如 "DB.CONNECT_FAILED"
    string MessageKey,      // 如 "Error.DbConnectFailed"
    IReadOnlyList<object> Args);

public readonly record struct Result<T>(T? Value, ErrorDescriptor? Error)
{
    public bool IsSuccess => Error is null;
}
```

## 17. 全局兜底（四处都要挂）

```csharp
// 1. UI 线程
Application.Current.DispatcherUnhandledException += (_, e) =>
{
    if (!ErrorClassifier.IsFatal(e.Exception))
    {
        _reporter.Report(e.Exception, "UI");
        e.Handled = true;              // 阻断崩溃，继续运行
        _shell.ShowError(_localizer["Error.Unexpected"], _reporter.LastReportId);
    }
    else
    {
        _reporter.Report(e.Exception, "UI.Fatal");
        // 不设 Handled，让进程走崩溃恢复
    }
};

// 2. 非 UI 线程
AppDomain.CurrentDomain.UnhandledException += (_, e) =>
    _reporter.ReportFatal(e.ExceptionObject as Exception, "AppDomain");

// 3. 未观察的 Task
TaskScheduler.UnobservedTaskException += (_, e) =>
{
    _reporter.Report(e.Exception, "Task");
    e.SetObserved();                   // 防止进程终止
};

// 4. 进程退出前
AppDomain.CurrentDomain.ProcessExit += (_, _) => _reporter.Flush();
```

**必须**：`DispatcherUnhandledException` 只处理非致命异常；致命异常必须让进程进入受控退出。
**必须**：`UnobservedTaskException` 必须 `SetObserved()`，否则 .NET 可能终止进程。
**禁止**：处理完后静默继续且不留日志。

## 18. 命令级安全执行

所有 UI 命令统一经过包装器，避免每个 `Click` 各写 `try/catch`：

```csharp
public sealed class SafeCommand : ICommand
{
    private readonly Func<Task> _execute;
    private readonly IErrorReporter _reporter;
    private readonly ILocalizer _localizer;

    public async void Execute(object? parameter)   // 事件边界，唯一允许 async void
    {
        try
        {
            await _execute();
        }
        catch (OperationCanceledException) { /* 用户取消，不报错 */ }
        catch (Exception ex)
        {
            var id = _reporter.Report(ex, "Command");
            _reporter.ShowUserError(_localizer["Error.CommandFailed"], id);
        }
    }
}
```

**必须**：`async void` 只出现在事件/命令边界，且必须有 `try/catch`。
**必须**：取消异常单独处理，不当作错误弹窗。

## 19. 脚本执行隔离（稳定性核心）

```
GUI ──IPC──> Host 进程 ──> 用户代码
 │              │
 │              ├─ 未处理异常 → 序列化为 QueryError → GUI 红块
 │              ├─ 死循环 → SoftCancel → HardCancel（Kill）
 │              ├─ 栈溢出/OOM → 进程死亡 → 看门狗重建
 │              └─ 输出流中断 → 标记结果不完整
 └─ 宿主崩溃：捕获 ProcessDied → 提示 → 自动重建一次
```

**必须**：GUI 不直接执行用户代码。
**必须**：宿主进程设置内存/时间上限（可配），超限先取消后强杀。
**必须**：`HardCancel` 后重建宿主，不复用可能已损坏的进程。
**应该**：崩溃重建只自动重试一次，避免崩溃循环。

## 20. 看门狗与恢复

| 场景 | 行为 |
|---|---|
| 宿主无响应 | 心跳超时（默认 5s）→ 标记「无响应」→ 允许用户强杀 |
| 宿主崩溃 | 记录退出码/转储 → 提示 → 自动重建 1 次 |
| 连续崩溃 | 停止自动重建，进入「安全模式」（禁用插件） |
| GUI 未处理异常 | 记录 + 提示 + 继续；致命则保存会话后退出 |
| 磁盘写入失败 | 保留内存副本，提示另存 |
| 设置文件损坏 | 备份损坏文件 → 用默认值启动 → 提示 |

## 21. 崩溃恢复与数据保护

**必须**：

1. 编辑中的脚本按「变更后 2s 防抖」写入恢复缓存（`%LOCALAPPDATA%/<App>/recovery/`）；
2. 正常保存后删除对应恢复文件；
3. 启动时检测恢复文件，提示「恢复未保存的脚本」；
4. 设置/连接文件写入采用「临时文件 + 原子替换」，避免半写损坏；
5. 崩溃报告包含：版本、OS、最近操作、异常、脱敏日志尾部。

## 22. 重试与熔断（只用于 I/O）

| 操作 | 重试 | 退避 | 熔断 |
|---|---|---|---|
| HTTP（AI/NuGet） | 2 次 | 指数 0.5s/1s | 连续 5 次失败暂停 60s |
| 数据库连接 | 1 次 | 1s | 不熔断（用户可手动重试） |
| 文件读写 | 2 次（占用） | 100ms | 不熔断 |
| 进程启动 | 1 次 | 500ms | 连续 3 次失败禁用宿主 |

**禁止**：对用户代码、编译、纯计算做自动重试（结果不可预期）。

## 23. 异常可观测性

**必须**：每个错误报告有 `ReportId`，用户可复制；日志按 `ReportId` 串联。
**必须**：错误分类计数进入指标（启动、执行、驱动、插件、AI）。
**应该**：诊断模式记录首次机会异常（仅诊断构建）。
**禁止**：日志写入连接串、密码、Key、完整用户路径。

## 24. 稳定性验收

| 用例 | 期望 |
|---|---|
| 脚本 `throw` | 结果面板显示异常，IDE 正常 |
| 脚本死循环 | 可取消，10s 内停止 |
| 脚本 `StackOverflow` | 宿主退出，GUI 存活并提示 |
| 插件 `Initialize` 抛异常 | 该插件禁用，其他插件正常 |
| 驱动连接超时 | 提示可读，不崩溃 |
| 磁盘满时保存 | 提示失败，内存内容保留 |
| 设置文件损坏 | 默认值启动，备份原件 |
| 强制结束宿主进程 | 自动重建，可继续运行 |
| UI 命令抛异常 | 弹一次错误，不重复弹 |

---

# 第四部分 多语言支持

## 25. 目标与范围

| 范围 | 是否本地化 | 说明 |
|---|---|---|
| 菜单/命令/对话框/提示 | 是 | 资源文件 |
| 错误消息 | 是 | 错误码 + 消息键 |
| 帮助/示例正文 | 是 | 按语言分目录的 Markdown |
| 日志 | 否 | 固定英文，便于检索 |
| 协议/工具名/API 标识 | 否 | 稳定标识，不翻译 |
| 数据格式（CSV/日期） | 按文化 | 机器可读输出固定 invariant |
| AI 系统提示 | 是 | 与 UI 语言一致 |

## 26. 资源组织

```
src/LinqCode.Localization/
  Resources/
    Strings.resx              // 默认（en）
    Strings.zh-Hans.resx      // 简体中文
    Strings.qps-Ploc.resx     // 伪本地化（测试）
  Content/
    help/en/*.md
    help/zh-Hans/*.md
    samples/en/**
    samples/zh-Hans/**
```

规则：

- **必须**：资源键用「区域.语义」：`Command.Run`、`Error.DbConnectFailed`、`Dialog.Options.Title`。
- **必须**：键一旦发布不复用、不改语义；废弃键标记 `[Obsolete]` 保留一个版本。
- **禁止**：在 XAML/代码里写用户可见硬编码文本。
- **应该**：同类文案集中在前缀下，便于翻译交接。

## 27. 运行时访问方式

```csharp
public interface ILocalizer
{
    string this[string key] { get; }
    string Format(string key, params object[] args);
    CultureInfo UICulture { get; }
    event EventHandler? CultureChanged;
}

// 命令不存文本，只存键
public sealed record CommandDescriptor(
    string Id,
    string TextKey,
    string? Gesture,
    Func<Task> Execute);
```

**必须**：命令、菜单、按钮绑定 `TextKey`，由 UI 层解析为文本。
**必须**：错误只抛 `ErrorDescriptor`，UI 层负责本地化。
**应该**：ViewModel 暴露 `TextKey` 而非 `string`，避免语言切换后不刷新。

## 28. 文化与格式

| 用途 | Culture |
|---|---|
| UI 文案 | `CurrentUICulture` |
| 数字/日期显示 | `CurrentCulture` |
| CSV 导出（`csvi`） | `InvariantCulture` |
| 日志/协议/文件名 | `InvariantCulture` |
| SQL 字面量 | 按驱动/数据库规则，不跟随 UI |

**必须**：格式化/解析显式传 `CultureInfo`，禁止依赖隐式当前文化。
**必须**：`double`/`decimal` 的字符串互转在持久化时用 invariant。

## 29. 语言切换策略

**v1（推荐）**：切换后提示重启生效。

理由：WPF 资源与已创建控件、命令文本、缓存字符串很多，实时切换容易漏刷。重启是最小可靠实现。

**v2（保留升级路径）**：

- 所有文案走 `ILocalizer` 索引器 + `INotifyPropertyChanged`；
- 主题/语言变更发 `CultureChanged`；
- 视图订阅后刷新绑定；
- 已打开的对话框提示「关闭后生效」。

**必须**：无论哪种策略，语言偏好持久化并在下次启动生效。
**应该**：首次启动跟随系统语言，无法识别时用英文。

## 30. 本地化开发规范

**必须**：

1. 新增文案同时补 `en` 与 `zh-Hans`（允许先英文，PR 标记待翻译）。
2. 文案避免拼接句子；用占位符 `{0}`，并给翻译者写注释（`comment` 属性）。
3. 不把变量名、路径、快捷键拼进句子；用参数传入。
4. 复数/性别差异用完整句子分支，不做词形变换。
5. 中文标点用全角，英文用半角；不要混排空格错误。

**应该**：

- 用伪本地化资源跑一遍 UI，检查截断/换行；
- 截图基线覆盖中英文与 125%/150% 缩放；
- 帮助内容与 UI 版本同步更新。

## 31. 内容本地化回退

```
请求 zh-Hans → 存在则用
            → 不存在则回退 zh
            → 再回退 en
            → 仍无则显示「该主题暂无中文内容」+ 英文原文
```

**必须**：回退是逐文件/逐主题，不是整包回退。
**应该**：帮助搜索对中英文都建索引。

## 32. 验收

- 切换 en / zh-Hans，菜单、对话框、错误提示全部更新；
- 缺键时显示键名并记录警告（开发构建），发布构建回退英文；
- 日期/数字在两种文化下显示正确，CSV 始终 invariant；
- 帮助在中文缺失时回退英文且提示；
- 伪本地化下无文本截断（关键对话框）。

---

# 第五部分 跨平台平台依赖治理

## 33. 平台能力抽象

```csharp
public interface IPlatformServices
{
    PlatformKind Kind { get; }                  // Windows / Mac / Linux
    PlatformCapabilities Capabilities { get; }
    IAppPaths Paths { get; }
    IPasswordStore Passwords { get; }
    IWebViewFactory WebViews { get; }
    IFileDialogService FileDialogs { get; }
    IShellIntegration Shell { get; }
    IProcessLauncher Processes { get; }
    ISingleInstance SingleInstance { get; }
    IThemeService Theme { get; }
}

[Flags]
public enum PlatformCapabilities
{
    None = 0,
    WebView = 1 << 0,
    SecureStorage = 1 << 1,
    FileAssociation = 1 << 2,
    TrayIcon = 1 << 3,
    SystemTheme = 1 << 4,
}
```

**必须**：业务代码只依赖接口；`if (OperatingSystem.IsWindows())` 只允许出现在组合根与平台实现内部。
**必须**：能力缺失时降级并提示，不抛「不支持」后崩溃。

## 34. 平台差异对照

| 能力 | Windows | macOS | Linux | 降级策略 |
|---|---|---|---|---|
| 主 UI | WPF | Avalonia（Arc） | Avalonia（Arc） | Windows 双前端；macOS/Linux 由 Arc 提供 |
| WebView | WebView2 | WKWebView | WebKitGTK | 无则纯文本结果 |
| 安全存储 | DPAPI | Keychain | libsecret | 文件 + 主密码 |
| 路径 | `%APPDATA%` | `~/Library/Application Support` | `$XDG_CONFIG_HOME` | 统一 `IAppPaths` |
| 单实例 | 命名 Mutex | `flock` + socket | `flock` + socket | 文件锁 |
| 文件关联 | 注册表 | `Info.plist` | `.desktop` | 安装器负责 |
| 系统主题 | 注册表/UXTheme | `NSAppearance` | portal/GTK | 手动主题 |
| 托盘 | Win32 | `NSStatusItem` | AppIndicator | 无托盘 |
| 原生库 | `*.dll` | `*.dylib` | `*.so` | 每平台实现 |

## 35. 编译期多目标

| 项目 | TFM | 说明 |
|---|---|---|
| Core / Abstractions / Runtime / Protocol | `net10.0` | 无平台 API |
| UI | `net10.0-windows` | WPF |
| Platform.Windows | `net10.0-windows` | Win32/DPAPI |
| Arc.Services 便携平台层 | `net10.0` | 仅 BCL | macOS/Linux 路径、凭据、单实例、主题、文件对话框 |
| App | `net10.0-windows` | v1 入口 |

**必须**：不在 Core/Runtime 使用 `#if WINDOWS`；用接口 + 平台项目。
**应该**：确需条件编译时集中到 `Platform` 项目的一个文件，并写注释说明原因。
**必须**：`LibraryImport` 声明按平台分文件，禁止一个方法里塞三个 `DllImport`。

```csharp
// Platform.Windows/NativeMethods.cs
internal static partial class NativeMethods
{
    [LibraryImport("kernel32.dll", SetLastError = true)]
    internal static partial IntPtr GetConsoleWindow();
}

// Arc.Services/Platform/ArcPlatformServices.cs：非 Windows 平台用 BCL 实现，
// 无安全存储后端时拒绝持久化凭据（不落明文），不做 P/Invoke 互操作。
```

## 36. 运行时能力探测与降级

```csharp
public sealed class PlatformFactory
{
    public static IPlatformServices CreateCurrent()
    {
        if (OperatingSystem.IsWindows()) return new WindowsPlatformServices();
        if (OperatingSystem.IsMacOS())   return new MacPlatformServices();
        if (OperatingSystem.IsLinux())   return new LinuxPlatformServices();
        throw new PlatformNotSupportedException("Unsupported OS");
    }
}

// 使用侧：只判断能力，不判断 OS
if (platform.Capabilities.HasFlag(PlatformCapabilities.WebView))
    resultsView = platform.WebViews.Create();
else
    resultsView = new PlainTextResultsView();   // 降级
```

**必须**：降级行为对用户可见（状态栏提示「当前环境不支持富结果」）。
**必须**：平台初始化失败时进入「最小可用模式」，而不是直接退出。

## 37. 平台相关路径与进程

```csharp
public interface IAppPaths
{
    string UserData { get; }       // 漫游配置
    string LocalData { get; }      // 机器缓存
    string Temp { get; }
    string Plugins { get; }
    string Recovery { get; }
}
```

**必须**：所有路径来自 `IAppPaths`；支持环境变量覆盖（便于测试与便携模式）。
**必须**：进程启动参数按平台构造，Windows 的引号规则与 Unix 不同。
**应该**：路径拼接用 `Path.Combine`，比较时按平台大小写规则。

## 38. 跨平台测试矩阵

| 层 | Windows | macOS | Linux |
|---|---|---|---|
| Core / Runtime 单测 | 必跑 | 必跑 | 必跑 |
| CLI 集成 | 必跑 | 必跑 | 必跑 |
| 驱动（SQLite） | 必跑 | 必跑 | 必跑 |
| UI | 必跑 | 仅静态门禁（Arc 包） | 仅静态门禁（Arc 包） |
| 平台实现 | 必跑 | 按需 | 按需 |

**必须**：CI 至少三平台跑 Core/Runtime/CLI，并编译 Arc 跨平台包（Linux/macOS 只做静态门禁）。
**应该**：平台实现用接口契约测试，三平台共用同一套断言。

## 39. 跨平台验收

- Core/Runtime 在 Windows/macOS/Linux 编译零警告；
- CLI 在三平台执行同一脚本输出一致（除路径/换行）；
- 缺少 WebView 时结果降级为文本且提示；
- 缺少安全存储时拒绝保存凭据并提示，不明文落盘；
- 便携模式在三平台都能数据跟随；
- 平台相关代码无 `#if` 泄漏到 Core/Runtime。

---

# 第六部分 落地顺序

## 40. 实施优先级

> 本表是「架构增强项」的落地顺序，不是项目里程碑；与 M0–M8 的映射见 [阶段实施提示词](LINQCode-阶段实施提示词.md)。AI 不在本表，固定排在 M8。

| 阶段 | 内容 | 依赖 |
|---|---|---|
| 1 | 抽出 `LinqCode.Abstractions` + `LinqCode.Protocol`，定义 DTO 与错误模型 | 无 |
| 2 | 引入 `LinqCode.Diagnostics`（日志/错误上报/脱敏）与四处全局兜底 | 1 |
| 3 | 引入 `LinqCode.Platform.Abstractions` + Windows 实现，替换直接调用 | 1 |
| 4 | 引入 `LinqCode.Localization`，命令/错误改键，补 en/zh-Hans | 1 |
| 5 | 引入 `LinqCode.PluginHost`，先接数据驱动插件，再开放其余三类 | 1、2 |
| 6 | 崩溃恢复与看门狗（自动保存、宿主重建、安全模式） | 2、3 |
| 7 | 三平台 CI（Core/Runtime/CLI）+ Arc 跨平台包静态门禁 | 3 |
| 8 | 进程外插件宿主（仅在有强隔离需求时） | 5 |

## 41. 每阶段的最小验收

| 阶段 | 验收 |
|---|---|
| 1 | 架构测试通过：Core 无 UI/网络依赖；UI 只引用 Abstractions |
| 2 | 脚本 `throw`、UI 命令异常、未观察 Task 均被捕获且不崩溃 |
| 3 | Windows 上功能不回退；平台调用全部走接口 |
| 4 | 中英文切换生效；无硬编码文案（扫描通过） |
| 5 | 一个示例驱动插件可安装/启用/禁用/卸载，失败不影响主程序 |
| 6 | 强杀宿主可自动恢复；断电模拟可恢复未保存脚本 |
| 7 | 三平台 CI 绿 |
| 8 | 进程外插件崩溃不影响主进程 |

## 42. 风险与取舍

| 风险 | 说明 | 应对 |
|---|---|---|
| 抽象过度 | 为「可能跨平台」提前抽象一切 | 只抽象已验证的平台差异，其余保持具体 |
| 插件权限形同虚设 | 进程内插件可绕过 API | 明确「权限是契约不是沙箱」；强隔离走进程外 |
| 全局兜底掩盖缺陷 | 捕获后继续运行导致状态不一致 | 记录 + 指标 + 定期清理；致命异常不吞 |
| 本地化拖慢开发 | 每处文案两份 | 允许先英文 + 待翻译标记；CI 检查缺键 |
| 多目标增加构建复杂度 | 平台项目增多 | 只对必要的 4 个项目多目标 |
| 插件 API 过早冻结 | 后续难改 | v1 只开放驱动插件，其余标记 experimental |

---

## 43. 与现有文档的关系

| 文档 | 本文件补充的内容 |
|---|---|
| [开发架构文档](LINQCode开发架构文档.md) | 契约层、组合根、插件宿主、平台层、诊断层 |
| [四子系统深挖](LINQCode-四个子系统深挖.md) | 跨平台从「结论」细化为「能力抽象 + 降级」 |
| [编程与架构规范](LINQCode-编程与架构规范.md) | 插件开发规范、异常边界规则、本地化规则作为规范补充 |

**下一步**：先落地阶段 1–2（契约层 + 诊断/兜底），这两步不改功能但决定后续所有模块的接口形状；确认后我生成项目骨架与架构测试。
