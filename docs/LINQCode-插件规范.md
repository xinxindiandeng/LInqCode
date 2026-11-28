# 参考LinqPad：插件规范（接口定义与加载机制）

> 配套文档：
> [架构增强设计](LINQCode-架构增强设计.md) ·
> [项目与验收标准](LINQCode-阶段功能与验收标准.md) ·
> [编程与架构规范](LINQCode-编程与架构规范.md)
> 版本：v1.0
> 范围：四类插件的公开接口、清单格式、加载/初始化/注册/卸载全流程、权限执行点、错误码、示例与测试。
> 原则：**插件只依赖 `LinqCode.Extensibility`；契约程序集由宿主提供；每个插件独立可卸载 ALC；失败只影响自身。**

---

## 1. 术语与边界

| 术语 | 含义 |
|---|---|
| 插件 | 一个目录，含 `plugin.json` + 入口程序集 + 依赖 |
| 入口类型 | 实现 `IPlugin` 的公开无参构造类型 |
| 契约程序集 | `LinqCode.Extensibility`、`LinqCode.Abstractions`、`LinqCode.Core`、`LinqCode.Protocol`、`LinqCode.Diagnostics` |
| 插件 ALC | 每个插件一个 `AssemblyLoadContext`，`isCollectible: true` |
| 能力（Capability） | 插件声明要扩展的点：驱动/渲染/命令/语言 |
| 权限（Permission） | 插件声明要访问的资源：文件/网络/进程/剪贴板 |

**边界**：

- 插件**不能**引用 `LinqCode.UI`、`LinqCode.Host`、`LinqCode.Runtime` 内部类型。
- 插件**不能**直接访问 UI 控件、主窗口、连接仓库单例。
- 插件**不能**自带契约程序集副本（构建时 `Private=false`）。
- 插件权限是**契约约束**，不是安全沙箱；强隔离走进程外宿主（预留）。

---

## 2. 插件类型与能力矩阵

| 能力标志 | 值 | 注册方法 | 典型用途 |
|---|---|---|---|
| `DataContextDriver` | `1 << 0` | `RegisterDataContextDriver` | 数据库驱动 |
| `ResultRenderer` | `1 << 1` | `RegisterResultRenderer` | 自定义结果渲染 |
| `Commands` | `1 << 2` | `RegisterCommandProvider` | 菜单/工具栏命令 |
| `Language` | `1 << 3` | `RegisterLanguageProvider` | 新语言支持 |

规则：

1. 注册前校验能力声明，未声明直接抛 `PluginCapabilityException`。
2. 同一能力可注册多个实现；宿主按 `Id` 去重，重复即失败。
3. 语言插件的编译仍在宿主侧完成，插件只提供词法与编译参数。

---

## 3. 公开接口（`LinqCode.Extensibility`）

### 3.1 入口

```csharp
namespace LinqCode.Extensibility;

/// <summary>插件入口。实现类型必须公开、非抽象、有无参构造。</summary>
public interface IPlugin
{
    /// <summary>清单中的元数据，宿主加载后校验一致性。</summary>
    PluginMetadata Metadata { get; }

    /// <summary>初始化：只做注册，不做耗时 I/O。超时 10 秒。</summary>
    ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken);

    /// <summary>关闭：释放资源、解除订阅。超时 5 秒。</summary>
    ValueTask ShutdownAsync(CancellationToken cancellationToken);
}
```

### 3.2 元数据与能力

```csharp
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

[Flags]
public enum PluginPermissions
{
    None = 0,
    FileRead = 1 << 0,
    FileWrite = 1 << 1,
    Network = 1 << 2,
    Process = 1 << 3,
    Clipboard = 1 << 4,
}
```

### 3.3 插件上下文

```csharp
public interface IPluginContext
{
    string PluginId { get; }
    Version HostVersion { get; }
    IPluginLogger Logger { get; }

    /// <summary>插件专属数据目录，已创建，可读写（无需 fileWrite 权限）。</summary>
    string DataFolder { get; }
    /// <summary>插件专属临时目录，退出时可清理。</summary>
    string TempFolder { get; }

    IPluginSettings Settings { get; }

    /// <summary>未授予 FileRead/FileWrite 时访问即抛 PluginPermissionException。</summary>
    IPluginFileSystem Files { get; }
    /// <summary>未授予 Network 时访问即抛 PluginPermissionException。</summary>
    IPluginHttpClient Http { get; }
    /// <summary>未授予 Process 时访问即抛 PluginPermissionException。</summary>
    IPluginProcessHost Processes { get; }
    /// <summary>未授予 Clipboard 时访问即抛 PluginPermissionException。</summary>
    IPluginClipboard Clipboard { get; }

    bool HasPermission(PluginPermissions permission);

    void RegisterDataContextDriver(string id, Func<DataContextDriver> factory);
    void RegisterResultRenderer(IResultRenderer renderer);
    void RegisterCommandProvider(ICommandProvider provider);
    void RegisterLanguageProvider(ILanguageProvider provider);
}
```

### 3.4 受限服务

```csharp
public interface IPluginLogger
{
    void Debug(string message);
    void Info(string message);
    void Warn(string message, Exception? exception = null);
    void Error(string message, Exception? exception = null);
}

public interface IPluginSettings
{
    string? Get(string key);
    void Set(string key, string value);
    void Save();
}

public interface IPluginFileSystem
{
    /// <summary>只允许访问用户显式选择的目录与 DataFolder/TempFolder。</summary>
    bool CanAccess(string fullPath);
    string ReadAllText(string fullPath);
    Task<string> ReadAllTextAsync(string fullPath, CancellationToken cancellationToken);
    void WriteAllText(string fullPath, string contents);
    Task WriteAllTextAsync(string fullPath, string contents, CancellationToken cancellationToken);
    IReadOnlyList<string> EnumerateFiles(string directory, string pattern, bool recursive);
}

public interface IPluginHttpClient
{
    /// <summary>仅允许 http/https；私网/回环/元数据地址被 SsrfGuard 拒绝。</summary>
    Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}

public interface IPluginProcessHost
{
    /// <summary>只允许启动已知白名单可执行文件；参数需显式传入。</summary>
    Task<int> RunAsync(string fileName, IReadOnlyList<string> arguments, CancellationToken cancellationToken);
}

public interface IPluginClipboard
{
    string? GetText();
    void SetText(string text);
}
```

### 3.5 扩展点接口

```csharp
/// <summary>命令插件：返回一组命令，宿主负责挂到菜单/工具栏/命令面板。</summary>
public interface ICommandProvider
{
    IEnumerable<PluginCommand> GetCommands();
}

public sealed record PluginCommand(
    string Id,
    string TextKey,                 // 本地化键，不存显示文本
    string? DefaultGesture,         // 例如 "Ctrl+Alt+T"
    Func<PluginCommandContext, CancellationToken, Task> Execute);

public sealed record PluginCommandContext(
    string? CurrentFilePath,
    string? CurrentScriptText,
    Func<string, CancellationToken, Task> ReplaceScriptTextAsync);

/// <summary>结果渲染插件：只处理自己能识别的对象图。</summary>
public interface IResultRenderer
{
    string Id { get; }
    bool CanRender(ObjectNode node);
    /// <summary>返回 HTML 片段；禁止返回脚本，宿主会清洗。</summary>
    string Render(ObjectNode node);
}

/// <summary>语言插件：只提供词法与编译参数，编译由宿主执行。</summary>
public interface ILanguageProvider
{
    string Id { get; }
    string DisplayNameKey { get; }
    IReadOnlyList<string> FileExtensions { get; }
    ILexer CreateLexer();
    LanguageCompileOptions GetCompileOptions();
}

public interface ILexer
{
    IReadOnlyList<LexToken> Tokenize(string text);
}

public readonly record struct LexToken(int Start, int Length, string Classification);

public sealed record LanguageCompileOptions(
    string RoslynLanguage,          // "CSharp" / "VisualBasic" / 自定义
    IReadOnlyList<string> DefaultNamespaces);
```

### 3.6 宿主侧接口（`LinqCode.PluginHost`，不对插件作者公开）

```csharp
namespace LinqCode.PluginHost;

public interface IPluginHost
{
    IReadOnlyList<PluginDescriptor> Plugins { get; }
    Task<PluginLoadReport> LoadAllAsync(CancellationToken cancellationToken);
    Task<PluginLoadResult> LoadAsync(string pluginDirectory, CancellationToken cancellationToken);
    Task EnableAsync(string pluginId, CancellationToken cancellationToken);
    Task DisableAsync(string pluginId, CancellationToken cancellationToken);
    Task UnloadAsync(string pluginId, CancellationToken cancellationToken);
}

public sealed record PluginDescriptor(
    string Id,
    string Name,
    string Version,
    string ApiVersion,
    PluginCapabilities Capabilities,
    PluginPermissions Permissions,
    PluginState State,
    string? ErrorCode,
    string? ErrorMessage);

public enum PluginState
{
    Discovered,
    Rejected,
    Loaded,
    Active,
    Faulted,
    Disabled,
    Unloaded,
}

public sealed record PluginLoadResult(
    string PluginId,
    bool Success,
    PluginState State,
    string? ErrorCode,
    string? ErrorMessage);

public sealed record PluginLoadReport(IReadOnlyList<PluginLoadResult> Results);
```

---

## 4. 清单 `plugin.json`

### 4.1 完整示例

```json
{
  "manifestVersion": 2,
  "id": "contoso.mysql",
  "name": "MySQL Driver",
  "version": "1.2.0",
  "apiVersion": "1.0",
  "kind": "assembly",
  "unload": "manual",
  "activation": ["onStartup"],
  "publisher": "Contoso",
  "description": "MySQL data context driver",
  "entryAssembly": "Contoso.MySql.Driver.dll",
  "entryType": "Contoso.MySql.Driver.MySqlPlugin",
  "capabilities": ["dataContextDriver"],
  "contributions": [
    { "kind": "dataContextDrivers", "id": "contoso.mysql" }
  ],
  "permissions": ["fileRead", "network"],
  "requires": {
    "host": ">=1.0 <2.0",
    "runtime": "net10.0"
  },
  "dependencies": [
    { "id": "contoso.common", "version": ">=1.2 <2.0" }
  ],
  "signature": "base64..."
}
```

### 4.2 字段约束

| 字段 | 必须 | 类型 | 约束 |
|---|---|---|---|
| `id` | 是 | string | 反向域名，`^[a-z0-9]+(\.[a-z0-9-]+)+$`，≤ 100 字符 |
| `name` | 是 | string | ≤ 100 字符 |
| `version` | 是 | string | SemVer 2.0 |
| `apiVersion` | 是 | string | 主版本必须与宿主一致；清单契约当前为 2 |
| `manifestVersion` | 否 | int | 缺省按 v1 解析；当前支持 1/2 |
| `kind` | 否 | string | `assembly`（默认）或 `process`；其它值拒绝（`PLG002`）。`process` 要求 `manifestVersion: 2` |
| `unload` | 否 | string | `manual`（默认）/`idle`/`never`；UI 插件必须 `never` |
| `activation` | 否 | string[] | `onStartup`（默认）、`onDemand`、`onCommand:<id>`；未知事件拒绝（`PLG002`） |
| `contributions` | 否 | object[] | `{kind,id,textKey?}`；kind 必须与能力匹配，见 4.4 |
| `entryAssembly` | assembly 必填 | string | 相对路径，禁止 `..`，必须在插件目录内；`process` 插件不得声明 |
| `entryType` | assembly 必填 | string | 类型全名；`process` 插件不得声明 |
| `entryExecutable` | process 必填 | string | 插件目录内相对路径的可执行文件；禁止 `..`、盘符与 `.dll` |
| `capabilities` | 是 | string[] | 至少 1 项，大小写不敏感 |
| `permissions` | 是 | string[] | 可为空数组；未声明即无权限 |
| `publisher` | 否 | string | ≤ 100 字符 |
| `description` | 否 | string | ≤ 500 字符 |
| `requires.host` | 是 | string | 版本范围表达式 |
| `requires.runtime` | 是 | string | TFM，如 `net10.0` |
| `dependencies` | 否 | object[] | 只允许引用其他插件 `id` |
| `signature` | 否 | string | v1 可选；市场分发必填 |

### 4.3 版本范围语法

只支持四种形式，避免引入完整语义解析：

| 形式 | 含义 |
|---|---|
| `1.2.3` | 精确等于 |
| `>=1.2 <2.0` | 左闭右开区间 |
| `^1.2.0` | 兼容：`>=1.2.0 <2.0.0` |
| `*` | 任意 |

非法表达式 → `PLG003`，拒绝加载。

### 4.4 清单 v2：贡献点与激活事件

- **贡献点**：`commands`、`dataContextDrivers`、`resultRenderers`、`languages`。宿主在发现阶段即登记贡献，插件未加载时菜单可见；首次命中激活事件才加载程序集。
- **禁止的贡献点**：`panel`/`panels`/`ui`/`xaml`/`toolWindow(s)` 直接拒绝（`PLG002`），防止插件把 WPF 控件钉进 ALC。
- **激活事件**：插件清单当前只支持 `onStartup`、`onDemand`、`onCommand:<id>`；`onCommand` 的目标必须出现在 `commands` 贡献中。面板/连接/语言事件保留给模块内核的内置模块，不在插件清单中开放。
- **卸载策略**：`manual` 允许用户显式卸载；`idle` 在无租约且空闲 TTL 到期后卸载；`never` 拒绝卸载（UI 模块必须选此项）。
- **v1 兼容**：缺少 `manifestVersion/kind/unload/activation/contributions` 的旧清单按 `1 / assembly / manual / ["onStartup"] / []` 解析，行为与 v1 一致；v1 清单声明 `contributions` 会被拒绝（`PLG002`）。
- **校验**：清单声明的命令与运行时注册不一致返回 `PLG019`（进程内与进程插件同一口径）。

### 4.5 进程插件（`kind: process`）

进程插件把命令实现放进独立可执行文件，通过命名管道上的 JSON-RPC 与宿主通信；
插件崩溃只丢自己的命令，不带走宿主进程。适配场景是"依赖冲突严重或需要强隔离"的命令插件。

**清单**（只贡献命令，`permissions` 必须含 `process`）：

```json
{
  "manifestVersion": 2,
  "id": "contoso.formatter",
  "name": "Formatter",
  "version": "1.0.0",
  "apiVersion": "1.0",
  "kind": "process",
  "unload": "idle",
  "activation": ["onCommand:contoso.format"],
  "entryExecutable": "Contoso.Formatter.exe",
  "capabilities": ["commands"],
  "permissions": ["process"],
  "contributions": [
    { "kind": "commands", "id": "contoso.format", "textKey": "Plugin.Formatter.Format" }
  ],
  "requires": { "host": ">=1.0 <2.0", "runtime": "net10.0" }
}
```

**协议**（v1，`LinqCode.Protocol.Plugins`）：

| 方向 | 方法 | 说明 |
|---|---|---|
| 宿主 → 插件 | `HelloAsync(token, hostVersion, apiVersion)` | 插件回 `pluginId/pluginVersion/apiVersion/commands`；`pluginId` 必须与清单一致，主版本不兼容即拒绝 |
| 宿主 → 插件 | `ExecuteCommandAsync(commandId, filePath, scriptText)` | 回 `success/message/scriptText`；`scriptText` 非空时替换当前编辑器内容 |
| 宿主 → 插件 | `CancelAsync(commandId)` | 超时或用户取消时调用，插件应尽快返回 |

启动细节：

- 宿主为每次激活创建一条命名管道，管名与 128 位随机 token 通过 `--pipe` / `--token` 两个参数传入；
  参数用 `ArgumentList` 传，不拼命令行字符串。
- `commands` 必须与清单 `contributions` 的 `commands` **完全一致**（顺序无关）；不一致按 `PLG019` 拒绝整插件，
  因为菜单来自清单，多/少一条都会点到不存在的命令。
- 可执行文件必须落在插件目录内（`PLG017`）；解析后的路径自动加入启动白名单，
  与"加载插件程序集"属于同一信任层级。插件**另外**调起的进程仍需登记在 `PluginHostOptions.ProcessWhitelist`。
- 退出码、stderr 摘要与 `ReportId` 进结构化报告（`Source=Process`），同时命令层再报一条 `Source=Plugin`，
  诊断面板可以据此区分"进程死了"和"命令失败"。
- v1 进程插件只支持 `commands`；驱动/渲染器/语言需要跨进程序列化宿主对象，明确不支持（`PLG008`）。

示例工程：`samples/plugins/Sample.ProcessCommand`（构建后把输出拷到插件目录即可用）。

### 4.6 插件在模块表里的位置

插件不只出现在插件管理对话框里，也出现在内核的模块表中。**插件作者不需要做任何事**，
下面这张表说明"清单字段会被内核怎么看"，便于排查"模块面板里为什么是 Faulted/Disabled"：

| 清单字段 | 内核侧表现 |
|---|---|
| `id` / `name` / `version` / `apiVersion` | `ModuleDescriptor` 同名字段；`Kind = Plugin`，`SourcePath` = 插件目录 |
| `unload` | `manual` → `Manual`（可手动卸载）、`idle` → `Idle`（空闲 TTL 后挂起）、`never` → `Never` |
| `activation` | 映射为 `ActivationEvent`；`onStartup` 的插件在启动期由内核拉起，其余保持 `Registered` 等首次使用 |
| `contributions` | 映射到 `command`/`driver`/`renderer`/`language` 四个贡献点（仅供内核与诊断展示；实际注册仍由宿主完成） |
| `dependencies` | 映射为 `ModuleDependency`，进内核依赖图；**循环/缺失** 由内核判 `MOD003`/`MOD002`，**版本范围** 仍由插件宿主判 `PLG012` |
| `kind` | 只体现在描述符的 tag 上；进程内与进程插件走同一条模块链路 |

三条容易踩的边界：

1. **内核卸载 ≠ 插件卸载**。内核按 `idle`/手动卸载时，插件退回 `Registered`（下次可再激活）；
   用户在对话框点"卸载"才是本次运行内的终态卸载。
2. **"禁用"只有一份真相**（`plugin-state.json`）。被禁用的插件不进模块表，所以模块面板里看不到它——
   去插件管理对话框看。
3. **坏插件不会拖垮启动**：清单无效、ID 与内置模块冲突、依赖自身的插件只会被跳过并写一条日志，
   主窗口与其它模块照常启动。

依据 [ADR-0012](adr/ADR-0012-plugin-modules-in-kernel.md)。

---

## 5. 加载机制

### 5.1 时序

```
启动
  → Discover（扫描目录，读清单）
  → Validate（格式/字段/版本/权限/签名）
  → ResolveDependencies（拓扑排序，缺失即拒绝）
  → CreateContext（可卸载 ALC）
  → Instantiate（反射创建 IPlugin）
  → RequestPermissions（首次加载征询）
  → InitializeAsync（10s 超时）
  → Register（能力校验 + 注册到宿主）
  → Active（健康监控开始）
```

### 5.2 发现规则

| 项 | 规则 |
|---|---|
| 扫描根 | `<UserData>/plugins`、`<Portable>/plugins`、外置目录（可配） |
| 深度 | 最多 2 层：`plugins/<plugin-folder>/plugin.json` |
| 忽略 | 以 `.` 开头、`bin`、`obj`、`node_modules` |
| 排序 | 按 `id` 升序，保证加载确定性 |
| 重复 | 同 `id` 以优先级高者为准：用户目录 > 便携目录 > 外置；冲突记 `PLG014` |
| 上限 | 单目录 200 个插件、单插件 500 MB |

### 5.3 校验流水线

| 步骤 | 失败错误码 | 处理 |
|---|---|---|
| JSON 解析 | `PLG001` | 拒绝 |
| 必填/格式 | `PLG002` / `PLG003` | 拒绝 |
| `apiVersion` | `PLG004` | 拒绝 |
| `requires.host` | `PLG005` | 拒绝 |
| 入口文件存在 | `PLG006` | 拒绝 |
| 依赖声明 | `PLG012` | 拒绝 |
| 签名（若启用） | `PLG013` | 拒绝 |
| 权限声明 | `PLG009` | 拒绝（非法权限名） |

> 校验阶段**不执行**插件代码，只做静态检查。

### 5.4 ALC 策略（关键）

每个插件一个可卸载上下文；**契约程序集必须回落到默认上下文**，否则会出现类型同一性问题（宿主的 `IPlugin` ≠ 插件的 `IPlugin`）。

```csharp
internal sealed class PluginLoadContext : AssemblyLoadContext
{
    // 契约程序集：始终由宿主提供，插件目录中的副本被忽略
    private static readonly HashSet<string> SharedAssemblies = new(StringComparer.OrdinalIgnoreCase)
    {
        "LinqCode.Core",
        "LinqCode.Abstractions",
        "LinqCode.Extensibility",
        "LinqCode.Protocol",
        "LinqCode.Diagnostics",
        "Microsoft.Extensions.Logging.Abstractions",
    };

    private readonly AssemblyDependencyResolver _resolver;

    public PluginLoadContext(string pluginId, string entryAssemblyPath)
        : base($"Plugin:{pluginId}", isCollectible: true)
    {
        _resolver = new AssemblyDependencyResolver(entryAssemblyPath);
    }

    protected override Assembly? Load(AssemblyName assemblyName)
    {
        if (SharedAssemblies.Contains(assemblyName.Name!))
        {
            return null;   // 返回 null → 回落到 Default ALC
        }

        var path = _resolver.ResolveAssemblyToPath(assemblyName);
        return path is null ? null : LoadFromAssemblyPath(path);
    }

    protected override IntPtr LoadUnmanagedDll(string unmanagedDllName)
    {
        var path = _resolver.ResolveUnmanagedDllToPath(unmanagedDllName);
        return path is null ? IntPtr.Zero : LoadUnmanagedDllFromPath(path);
    }
}
```

依赖解析规则：

1. 插件私有依赖从插件目录加载；
2. 契约程序集永远共用宿主版本；
3. 原生库按 RID 子目录查找（`runtimes/<rid>/native`）；
4. 解析失败 → `PLG012`，消息包含「缺少哪个程序集、查找过哪些路径」。

### 5.5 实例化与初始化

```csharp
private async Task<PluginHandle> CreateAsync(
    string pluginDirectory,
    PluginManifest manifest,
    CancellationToken cancellationToken)
{
    var entryPath = Path.GetFullPath(Path.Combine(pluginDirectory, manifest.EntryAssembly));
    EnsureInside(pluginDirectory, entryPath);              // 防目录逃逸

    var alc = new PluginLoadContext(manifest.Id, entryPath);
    var assembly = alc.LoadFromAssemblyPath(entryPath);

    var type = assembly.GetType(manifest.EntryType, throwOnError: false)
        ?? throw new PluginLoadException("PLG007", $"入口类型不存在：{manifest.EntryType}");

    if (!typeof(IPlugin).IsAssignableFrom(type) || type.IsAbstract)
    {
        throw new PluginLoadException("PLG007", $"入口类型未实现 IPlugin：{type.FullName}");
    }

    var plugin = (IPlugin)Activator.CreateInstance(type)!;

    // 清单与代码声明必须一致
    if (!string.Equals(plugin.Metadata.Id, manifest.Id, StringComparison.Ordinal))
    {
        throw new PluginLoadException("PLG008", "Metadata.Id 与清单不一致");
    }
    if (plugin.Metadata.Capabilities != manifest.Capabilities)
    {
        throw new PluginLoadException("PLG008", "能力声明与清单不一致");
    }

    var context = new PluginContext(manifest, alc);

    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
    timeout.CancelAfter(TimeSpan.FromSeconds(10));

    try
    {
        await plugin.InitializeAsync(context, timeout.Token).AsTask()
            .WaitAsync(timeout.Token).ConfigureAwait(false);
    }
    catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
    {
        throw new PluginLoadException("PLG010", "初始化超时（10 秒）");
    }
    catch (Exception ex)
    {
        throw new PluginLoadException("PLG011", "初始化异常", ex);
    }

    return new PluginHandle(manifest, alc, plugin, context);
}
```

### 5.6 注册与能力校验

```csharp
public void RegisterCommandProvider(ICommandProvider provider)
{
    RequireCapability(PluginCapabilities.Commands);

    if (!_commandIds.Add(provider.GetType().FullName!))
    {
        throw new PluginCapabilityException("PLG008", "同一命令提供者重复注册");
    }

    _host.Commands.Add(provider);
}
```

规则：

- 注册方法只能在 `InitializeAsync` 期间调用，之后调用抛 `InvalidOperationException`；
- 注册的每个 `PluginCommand.Id` 全局唯一，冲突即 `PLG008`；
- 渲染器返回的 HTML 由宿主清洗（去 `<script>`、事件属性、外链脚本）。

### 5.7 权限征询与执行

**征询时机**：首次加载、升级后权限集合变化。

| 权限 | 执行点 | 未授权行为 |
|---|---|---|
| `FileRead`/`FileWrite` | `IPluginFileSystem` 每个方法入口 | 抛 `PluginPermissionException`（`PLG009`） |
| `Network` | `IPluginHttpClient.SendAsync` | 抛异常 + SSRF 校验 |
| `Process` | `IPluginProcessHost.RunAsync` | 抛异常 + 白名单校验 |
| `Clipboard` | `IPluginClipboard` | 抛异常 |

**必须**：权限判定集中在服务实现内部，不在插件代码里判断。

### 5.8 健康监控与熔断

```csharp
public sealed class PluginHealthMonitor
{
    private readonly Dictionary<string, Queue<DateTime>> _failures = new();

    public bool RecordFailure(string pluginId, DateTime nowUtc)
    {
        // ponytail: 固定窗口 5 分钟内 3 次失败；升级路径：滑动窗口 + 指数退避
        var queue = _failures.TryGetValue(pluginId, out var q) ? q : _failures[pluginId] = new();
        queue.Enqueue(nowUtc);
        while (queue.Count > 0 && nowUtc - queue.Peek() > TimeSpan.FromMinutes(5)) queue.Dequeue();
        return queue.Count >= 3;
    }
}
```

触发后：`State = Disabled`，写日志 `PLG016`，通知 UI 刷新。

### 5.9 卸载

```csharp
public async Task UnloadAsync(string pluginId, CancellationToken cancellationToken)
{
    if (!_handles.Remove(pluginId, out var handle)) return;

    using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
    try
    {
        await handle.Plugin.ShutdownAsync(timeout.Token).AsTask()
            .WaitAsync(timeout.Token).ConfigureAwait(false);
    }
    catch (Exception ex)
    {
        _logger.LogWarning(ex, "插件关闭异常：{PluginId}", pluginId);
    }

    handle.Context.Dispose();     // 解除宿主事件订阅、清空注册
    handle.ClearReferences();     // 置空插件实例/上下文
    handle.LoadContext.Unload();

    var probe = handle.WeakReference;
    for (var i = 0; i < 10 && probe.IsAlive; i++)
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
    }

    if (probe.IsAlive)
    {
        _logger.LogWarning("PLG015 插件未能完全卸载，将在重启后释放：{PluginId}", pluginId);
    }
}
```

卸载检查清单：

1. `ShutdownAsync` 完成或超时；
2. 事件订阅解除；
3. 静态字段无引用；
4. 定时器/线程已停止；
5. 弱引用在 10 次 GC 后失效。

任一不满足 → `PLG015`，UI 标记「需重启释放」。

### 5.10 进程外插件（预留）

| 项 | 说明 |
|---|---|
| 触发条件 | 插件标记 `"isolation": "process"` 或连续崩溃 |
| 通信 | 复用 `LinqCode.Protocol`，新增 `PluginInvokeRequest/Response` |
| 生命周期 | 独立 EXE，随宿主启停 |
| 限制 | 只能使用序列化 DTO，不能直接传对象 |
| 阶段 | v1 不实现，接口与消息号预留 |

---

## 6. 状态机

```
Discovered ──校验失败──> Rejected
    │
    └──校验通过──> Loaded ──初始化失败──> Faulted
                        │
                        └──初始化成功──> Active
                                            │
                    连续 3 次失败 ──────────> Disabled
                    用户禁用 ──────────────> Disabled
                                            │
                    启用 ──────────────────> Active
                    卸载 ──────────────────> Unloaded
```

| 状态 | 可执行操作 |
|---|---|
| `Rejected` | 查看原因、删除目录 |
| `Loaded` | 无（瞬时态） |
| `Active` | 禁用、卸载、调用扩展点 |
| `Faulted` | 重试、禁用、卸载 |
| `Disabled` | 启用、卸载 |
| `Unloaded` | 需重启才能重新加载（同一 ID） |

---

## 7. 错误码

| 码 | 含义 | 用户可见 |
|---|---|---|
| `PLG001` | 清单缺失/JSON 非法 | 是 |
| `PLG002` | 必填字段缺失/格式错误 | 是 |
| `PLG003` | 版本或范围表达式非法 | 是 |
| `PLG004` | `apiVersion` 不兼容 | 是 |
| `PLG005` | 宿主版本不满足 | 是 |
| `PLG006` | 入口程序集不存在 | 是 |
| `PLG007` | 入口类型不存在/未实现 `IPlugin` | 是 |
| `PLG008` | 能力/元数据不一致或重复注册 | 是 |
| `PLG009` | 权限未授予 | 是 |
| `PLG010` | 初始化超时 | 是 |
| `PLG011` | 初始化异常 | 是（含摘要） |
| `PLG012` | 依赖缺失 | 是（含程序集名） |
| `PLG013` | 签名无效 | 是 |
| `PLG014` | 插件 ID 冲突 | 是（含保留项） |
| `PLG015` | 卸载泄漏（警告） | 是（提示重启） |
| `PLG016` | 连续失败已禁用 | 是 |
| `PLG017` | 清单路径逃逸 | 是 |

---

## 8. 版本与兼容

| 变更类型 | `apiVersion` | 处理 |
|---|---|---|
| 新增可选成员/接口默认实现 | 不变 | 兼容 |
| 新增能力/权限枚举值 | 次版本 | 兼容 |
| 修改语义/删除成员 | 主版本 | 拒绝旧插件 |
| 清单字段新增（可选） | 不变 | 兼容 |

**必须**：

1. 宿主只加载 `apiVersion` 主版本相同的插件；
2. 插件升级新增权限时重新征询；
3. 同一 `id` 同时只允许一个版本处于 `Active`；
4. 版本比较用 SemVer，预发布版本低于同号正式版。

---

## 9. 安全要求

| 面 | 要求 |
|---|---|
| 路径 | 入口与资源必须在插件目录内，规范化后校验，禁止 `..` 与符号链接逃逸 |
| 程序集 | 只从插件目录加载；拒绝网络路径与 UNC |
| 签名 | v2 起市场插件强制；校验清单规范化 JSON 的 SHA-256 + 公钥签名 |
| 依赖 | 只允许插件间依赖，不允许拉取 NuGet（避免供应链） |
| 网络 | 走 `SsrfGuard`，禁止私网/回环/元数据 |
| 进程 | 可执行文件白名单，参数显式传递，禁止 shell 拼接 |
| 安装 | 禁止执行安装脚本；解压即用 |
| 日志 | 插件日志带 `pluginId` 前缀，禁止写入敏感信息 |

---

## 10. 最小示例插件

### 10.1 `plugin.json`

```json
{
  "id": "sample.insert-template",
  "name": "Insert Template",
  "version": "1.0.0",
  "apiVersion": "1.0",
  "publisher": "Lp Samples",
  "description": "Inserts a code template into the current script",
  "entryAssembly": "Sample.InsertTemplate.dll",
  "entryType": "Sample.InsertTemplate.InsertTemplatePlugin",
  "capabilities": ["commands"],
  "permissions": [],
  "requires": { "host": ">=1.0 <2.0", "runtime": "net10.0" }
}
```

### 10.2 入口实现

```csharp
using LinqCode.Extensibility;

namespace Sample.InsertTemplate;

public sealed class InsertTemplatePlugin : IPlugin
{
    public PluginMetadata Metadata { get; } = new(
        Id: "sample.insert-template",
        Name: "Insert Template",
        Version: "1.0.0",
        ApiVersion: "1.0",
        Capabilities: PluginCapabilities.Commands);

    public ValueTask InitializeAsync(IPluginContext context, CancellationToken cancellationToken)
    {
        context.RegisterCommandProvider(new TemplateCommands(context));
        return ValueTask.CompletedTask;
    }

    public ValueTask ShutdownAsync(CancellationToken cancellationToken) => ValueTask.CompletedTask;
}

internal sealed class TemplateCommands : ICommandProvider
{
    private readonly IPluginContext _context;

    public TemplateCommands(IPluginContext context) => _context = context;

    public IEnumerable<PluginCommand> GetCommands()
    {
        yield return new PluginCommand(
            Id: "sample.insert-template.hello",
            TextKey: "Plugin.InsertTemplate.Hello",
            DefaultGesture: null,
            Execute: ExecuteAsync);
    }

    private async Task ExecuteAsync(PluginCommandContext command, CancellationToken cancellationToken)
    {
        const string template = "void Hello() => Console.WriteLine(\"Hello\");";
        await command.ReplaceScriptTextAsync(template, cancellationToken);
        _context.Logger.Info("已插入示例模板");
    }
}
```

### 10.3 工程文件

```xml
<Project Sdk="Microsoft.NET.Sdk">
  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <CopyLocalLockFileAssemblies>true</CopyLocalLockFileAssemblies>
  </PropertyGroup>

  <ItemGroup>
    <!-- 契约程序集不复制，由宿主提供 -->
    <ProjectReference Include="..\..\src\LinqCode.Extensibility\LinqCode.Extensibility.csproj"
                      Private="false" />
  </ItemGroup>

  <ItemGroup>
    <None Include="plugin.json" CopyToOutputDirectory="PreserveNewest" />
  </ItemGroup>
</Project>
```

---

## 11. 插件测试规范

| 测试 | 方法 | 判定 |
|---|---|---|
| 清单校验 | `PluginManifest.Validate()` | 缺字段返回对应错误码 |
| 正常加载 | `LoadAsync(dir)` | `State=Active`，能力已注册 |
| 初始化异常 | 构造抛异常的插件 | `PLG011`，主程序可用 |
| 初始化超时 | 插件 `await Task.Delay(Timeout.Infinite)` | 10s 后 `PLG010` |
| 能力越权 | 未声明 `Commands` 却注册 | `PLG008` |
| 权限拒绝 | 未授予 `Network` 访问 `Http` | `PLG009` |
| 路径逃逸 | `entryAssembly="../../x.dll"` | `PLG017` |
| 版本不兼容 | `apiVersion="9.0"` | `PLG004` |
| 依赖缺失 | 引用不存在插件 | `PLG012` |
| 卸载 | 卸载后 `WeakReference.IsAlive=false` | 10 次 GC 内回收 |
| 熔断 | 连续 3 次失败 | `State=Disabled`、`PLG016` |
| 重复 ID | 两个目录同 ID | 高优先级生效、`PLG014` |

**约定**：每个错误码至少一个单测；加载/卸载各一个集成测试。

---

## 12. 验收清单（对应 `AC-PLG-*`）

| 编号 | 验收项 | 判定 |
|---|---|---|
| AC-PLG-01 | 示例命令插件加载 | 列表显示、状态 Active |
| AC-PLG-02 | 执行插件命令 | 脚本内容被替换为模板 |
| AC-PLG-03 | 示例驱动插件 | 出现在连接类型列表并可查询 |
| AC-PLG-04 | 初始化异常 | 该插件 Faulted，其他正常 |
| AC-PLG-05 | 连续 3 次失败 | 自动 Disabled |
| AC-PLG-06 | 卸载回收 | 弱引用失效，无新增线程 |
| AC-PLG-07 | 版本不兼容 | 拒绝并提示原因 |
| AC-PLG-08 | 权限拒绝 | 网络/文件访问被拒并记录 |
| AC-PLG-09 | 路径逃逸 | 拒绝加载 |
| AC-PLG-10 | 重复 ID | 按优先级保留并告警 |
| AC-PLG-11 | 权限升级 | 重新征询 |
| AC-PLG-12 | 启动开销 | 5 个插件增加 < 500 ms |

---

## 13. 与现有文档的关系

| 文档 | 本文件补充 |
|---|---|
| [架构增强设计](LINQCode-架构增强设计.md) | 把第 2 部分的插件规范落到接口与加载实现 |
| [项目与验收标准](LINQCode-阶段功能与验收标准.md) | `LinqCode.PluginHost`、`LinqCode.Extensibility` 模块的方法与验收细化 |
| [编程与架构规范](LINQCode-编程与架构规范.md) | 插件作者需遵守的命名、异常、资源与注释规则 |

**下一步**：如需，我可以按本规范生成 `LinqCode.Extensibility` 的接口文件与 `LinqCode.PluginHost` 的加载骨架（含 12 条测试）。
