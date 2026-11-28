# 参考LinqPad：编程与架构规范

> 配套文档：
> [LinqCode 开发架构文档](LINQCode开发架构文档.md) ·
> [LINQCode-四个子系统深挖.md](LINQCode-四个子系统深挖.md) ·
> [安全与隐私规范](LINQCode-安全与隐私规范.md) ·
> [发布与运维手册](LINQCode-发布与运维手册.md)
> 版本：v1.2（挂接安全/运维文档；§7.3 错误码段位）
> 适用范围：本仓库全部源码、脚本、配置、测试与文档
> 约束等级：**必须**（违反即阻断合入） / **应该**（违反需在 PR 说明理由） / **可以**（建议）

## 0. 规范怎么用

### 0.1 三条底线

1. **能删不写**：新增代码前先确认「是否必须存在、是否已有实现、标准库/框架是否已覆盖」。
2. **边界清晰**：层与层、进程与进程、UI 与核心之间只通过约定契约通信。
3. **可验证**：任何非平凡逻辑必须留下一个能在失败时报警的检查。

### 0.2 深度标注

文档与注释统一标注理解深度，避免把「概念」当「实现」：

- **L1 概念**：是什么、为什么。
- **L2 设计**：接口、职责、约束。
- **L3 运行代码**：可直接编译运行的片段。

### 0.3 与「懒资深开发者」准则的关系

本规范不是让你写更多代码，而是让你**少写且写对**：

- 不引入未要求的抽象、依赖、配置项；
- 优先删除、复用、内联；
- 最短可行 diff，但必须先理解完整调用链；
- 简化必须留痕：`// ponytail: <上限>；升级路径：<做法>`。

---

# 第一部分 编程规范

## 1. 项目与文件组织

### 1.1 项目划分

| 项目 | 职责 | 允许依赖 |
|---|---|---|
| `LinqCode.Core` | 领域模型、查询模型、纯逻辑、DTO | 无（仅 BCL） |
| `LinqCode.Abstractions` | 执行/结果/错误契约、跨进程 DTO | Core |
| `LinqCode.Protocol` | IPC 消息、握手、序列化、版本 | Abstractions、Core |
| `LinqCode.Runtime` | 编译、执行、结果对象图、设置、NuGet | Core |
| `LinqCode.Platform.Abstractions` | 平台能力接口 | Core |
| `LinqCode.Platform.Windows` | DPAPI、注册表、Win32、WebView2、单实例 | Platform.Abstractions |
| `LinqCode.Arc.Services/Platform` | macOS/Linux 便携平台层：路径、凭据（无安全后端则拒存）、单实例、主题、文件对话框 | BCL（不引用 `LinqCode.Platform.*`） |
| `LinqCode.Diagnostics` | 日志、脱敏、上报、全局兜底 | BCL |
| `LinqCode.Localization` | 资源、本地化器、内容回退 | BCL |
| `LinqCode.PluginHost` | 插件发现、清单、加载、权限、健康 | Abstractions、Extensibility |
| `LinqCode.Extensibility` | 驱动/插件/命令/渲染/语言 SDK（对外发布） | Core、Abstractions |
| `LinqCode.Drivers.EFCore` | EF Core 驱动 | Extensibility |
| `LinqCode.Modularity` | 模块内核：注册、图/校验、懒激活、租约/卸载 | Abstractions |
| `LinqCode.AI` | Provider、Chat、工具、审批、内联编辑、Safety | Abstractions（仅契约，不引用 UI/Runtime） |
| `LinqCode.InstructionAssistant` | 独立进程的指令助手（EXE） | Core、Localization |
| `LinqCode.Debugger` | DAP 客户端、调试会话 | Abstractions |
| `LinqCode.Host` | 脚本宿主进程入口 | Runtime、Protocol |
| `LinqCode.UI` | WPF、编辑器、面板、对话框 | Core、Abstractions、Protocol、Localization、Platform.Abstractions；AI 只依赖 Abstractions 契约 |
| `LinqCode.Cli` | LPRun 等价命令行 | Runtime、Protocol |
| `LinqCode.App` | 组合根、生命周期、单实例、更新 | 全部（仅组合，不含业务逻辑） |
| `LinqCode.*.Tests` | 单元/集成/架构测试 | 被测项目 |

> 项目数量与类型以[阶段文档 1.1](LINQCode-阶段功能与验收标准.md#11-项目清单)为唯一权威，本节只重复依赖约束。

**必须**：`LinqCode.Extensibility` 不得引用 `LinqCode.UI`、`LinqCode.Host`、`LinqCode.AI`。
**必须**：`LinqCode.Core` 不得引用任何 UI、数据库驱动、网络库。
**必须**：`LinqCode.UI` 不得引用 `LinqCode.Runtime`、`LinqCode.Host`、`LinqCode.Modularity`、`LinqCode.Diagnostics`、`LinqCode.PluginHost`、`LinqCode.Debugger`；AI 面板只依赖 `LinqCode.Abstractions.Ai` 契约，实现由 `LinqCode.App` 注入。
**必须**：`LinqCode.AI` 只引用 `LinqCode.Abstractions`，不引用 UI/Runtime/Host；Provider、工具、审批、diff 的实现细节不得泄漏到 UI。
**必须**：异常捕获底座（`LinqCode.Diagnostics` 的 `ErrorReporter`/全局兜底）在容器构建前安装，不随模块禁用；`DiagnosticsModule` 只负责诊断面板、导出与策略，禁用后文件 Sink 仍记录。

### 1.2 目录约定

```
src/
  LinqCode.Core/
    Queries/           查询模型（QueryDocument、QueryKind）
    Results/           结果对象图（ObjectNode 及子类）
    Text/              文本/编码/换行工具
  LinqCode.Runtime/
    Compilation/
    Execution/
    ObjectGraph/Formatters/
    Settings/
  LinqCode.UI/
    Shell/             MainWindow、布局
    Editor/            编辑器宿主、装饰层
    Editor/Semantic/   Roslyn 服务（禁止引用 WPF）
    Results/           结果面板、网格
    AIPanel/           AI 侧栏（只依赖 LinqCode.Abstractions.Ai 契约）
    Dialogs/
  LinqCode.Modularity/       模块内核：ModuleManager/Validator/Lease/Contribution
  LinqCode.AI/               Providers、Chat、Tools、Approval、InlineEdit、Safety
  LinqCode.InstructionAssistant/  独立进程的指令助手
tests/
  LinqCode.Core.Tests/
  LinqCode.Runtime.Tests/
  LinqCode.Architecture.Tests/
  LinqCode.AI.Tests/
  LinqCode.Modularity.Tests/
```

**必须**：一个文件一个公开类型（嵌套类型、`record` 的小伴生类型除外）。
**应该**：文件名 = 类型名；部分类仅在生成代码或 UI 设计器需要时使用。

### 1.3 仓库与构建约定

```
LinqCode.sln
src/                产品项目
tests/              测试项目
samples/            自研示例脚本（不复制参考程序文本）
build/              CI、打包、签名脚本
docs/               现有文档
docs/adr/           架构决策记录
.github/workflows/  CI
Directory.Build.props
Directory.Packages.props
global.json
.editorconfig
```

**必须**：

1. `global.json` 固定 SDK `10.0.x`，`rollForward: latestPatch`，避免机器差异。
2. 版本集中在 `Directory.Packages.props`（`ManagePackageVersionsCentrally=true`）；csproj 禁止写 `Version`。
3. 各项目启用 NuGet 锁文件，CI 用 `dotnet restore --locked-mode`。
4. 解决方案文件夹按层划分：`Kernel`、`Application`、`Platform`、`Shell`、`Tests`。
5. 版本号 SemVer：开发期 `0.x.y`，发布打 `vX.Y.Z` 标签；程序集版本与标签一致。
6. 分支：`main` 受保护，`feature/*` 短生命周期；合入用 squash。
7. 提交前缀：`feat` / `fix` / `refactor` / `test` / `docs` / `chore` / `build`。
8. 构建产物统一输出 `artifacts/`，不入库。

**应该**：`build/` 脚本可本地复现 CI 的构建、测试、打包三步。

## 2. 命名

| 元素 | 规则 | 示例 |
|---|---|---|
| 类型/方法/属性/事件 | PascalCase | `QueryDocument`、`RunAsync` |
| 私有字段 | `_camelCase` | `_session` |
| 局部变量/参数 | camelCase | `queryKind` |
| 接口 | `I` + 名词/能力 | `IQuerySession`、`IPasswordStore` |
| 异步方法 | `Async` 后缀 | `CompileAsync` |
| 泛型参数 | `T` + 语义 | `TResult` |
| 常量 | PascalCase | `MaxRows` |
| 布尔 | 肯定语义 | `isDirty`、`canRun`（禁止 `notReady`） |
| DTO/值对象 | 名词或 `...Info`/`...Options` | `DiagnosticInfo`、`GridOptions` |
| 事件 | 过去式或 `On...` | `QueryFinished`、`OnResultsReceived` |

**禁止**：拼音命名、无意义缩写（`mgr`、`svc`、`tmp` 除局部短生命周期外）、类型名带 `Helper`/`Util`/`Manager` 而无明确职责。

> `Util` 仅在「无状态、跨模块、纯函数集合」时允许，且必须按领域拆分（`PathUtil`、`HtmlUtil`），禁止上帝工具类。

## 3. 类型与成员设计

### 3.1 类型选择

| 场景 | 选择 |
|---|---|
| 不可变数据载体 | `record` 或 `readonly record struct` |
| 小型值语义（Span、坐标） | `readonly struct` |
| 有身份、有生命周期 | `class` |
| 需要继承扩展 | `abstract class`（仅框架/驱动基类） |
| 纯行为契约 | `interface` |
| 判别联合 | `abstract record` + 派生（不引第三方库） |

**必须**：默认可变类型加 `sealed`；仅为扩展点保留继承。
**必须**：公开 API 的参数与返回值优先不可变类型。

### 3.2 类规模（用户约定）

| 指标 | 上限 | 说明 |
|---|---|---|
| 单个类 | **300 行** | 超过即拆分职责，不是拆文件 |
| 单个方法 | 40 行 | 超过提取私有方法 |
| 方法参数 | 5 个 | 超过用参数对象 |
| 圈复杂度 | 10 | 超过用策略/早返回 |
| 嵌套深度 | 3 层 | 超过用早返回/提取 |

**应该**：一个类只有一个变化原因（SRP）；「一个类不超过 300 行」是结果，不是目标。

### 3.3 继承与组合

**必须**：优先组合；继承仅用于「is-a + 需要多态」。
**必须**：驱动基类、会话基类等扩展点使用模板方法，但钩子不超过 7 个。
**禁止**：为复用代码而继承（应用组合或静态函数）。

## 4. 不可变与空值

**必须**：启用 `<Nullable>enable</Nullable>`，禁止 `!` 抑制符（除非紧跟判空且有注释说明）。
**必须**：集合返回值用 `IReadOnlyList<T>`/`ImmutableArray<T>`，禁止暴露可变 `List<T>` 字段。
**应该**：跨线程/跨进程的数据一律不可变。
**禁止**：`null` 表示「空集合」；用空数组/`Array.Empty<T>()`。

## 5. 方法与表达式

**必须**：早返回替代嵌套 `if`。
**应该**：单行纯转换用表达式体；含分支/副作用用块体。
**禁止**：一个方法同时做「取数据 + 转换 + 写结果 + 记日志」。
**应该**：LINQ 用于声明式转换；出现副作用、复杂 `let` 链、性能敏感循环时改 `foreach`。

## 6. 异步与并发

### 6.1 异步

**必须**：全链路 `async`/`await`，禁止 `.Result`、`.Wait()`、`.GetAwaiter().GetResult()`（除进程入口的极少数边界，并注释）。
**必须**：所有可取消的公开异步方法接受 `CancellationToken` 并向下传递。
**应该**：库代码使用 `ConfigureAwait(false)`；UI 事件处理器内不使用。
**禁止**：`async void`，唯一例外是事件处理器，且内部必须 `try/catch` 兜底。
**应该**：高频、可同步完成的小方法用 `ValueTask`；其余用 `Task`。

```csharp
// ✅ 正确：取消令牌贯穿，异常不吞
public async Task<QueryResult> RunAsync(QueryDocument doc, CancellationToken ct)
{
    var compiled = await _compiler.CompileAsync(doc, ct).ConfigureAwait(false);
    return await _session.ExecuteAsync(compiled, ct).ConfigureAwait(false);
}
```

```csharp
// ❌ 反例：UI 线程同步等待 → 死锁 + 界面冻结
public void Run() => RunAsync(_doc, CancellationToken.None).Wait();
```

### 6.2 并发

**必须**：共享可变状态必须有明确归属（单线程/加锁/原子）。
**必须**：锁内不做 I/O、不调用外部回调、不 `await`。
**应该**：优先「每会话一个执行上下文」，避免全局锁。
**禁止**：`lock(this)`、`lock(typeof(X))`、锁公共对象。
**必须**：UI 元素只在 UI 线程访问；跨线程用 `Dispatcher` 调度，禁止直接触碰控件。

### 6.3 UI 线程规则

```csharp
// ✅ 统一调度入口，参考程序的 StampDispatcherMarshaler 思路
static Func<Func<Task<T>>, Task<T>> CreateMarshaler(Dispatcher dispatcher) =>
    work => dispatcher.CheckAccess()
        ? work()
        : dispatcher.InvokeAsync(work).Task.Unwrap();
```

**必须**：后台线程不得直接访问 `QueryEditor`、树、结果面板。
**应该**：长时间操作显示可取消进度，不用 `Thread.Sleep` 占位。

## 7. 异常与结果

### 7.1 原则

- **异常**用于「意外/不可恢复」；**返回值**用于「可预期的失败」（如编译错误、连接失败）。
- 编译诊断不用异常表达，用 `Diagnostic` 集合。
- 只有系统边界（用户输入、文件、网络、数据库、脚本）做防御性校验。

### 7.2 规则

**必须**：捕获后要么处理、要么包装并保留 `InnerException`、要么重抛；禁止空 `catch {}`。
**必须**：禁止 `catch (Exception)` 后静默继续（顶层崩溃兜底除外，且必须记日志）。
**应该**：自定义异常少而精（`QueryCompilationException`、`DriverLoadException`），不按每个方法造异常。
**必须**：异常消息面向用户可读，技术细节进日志/`Data`。
**禁止**：用异常做流程控制。

```csharp
// ✅ 可预期失败用 Try 模式
public bool TryLoadHeader(string path, out QueryDocument? doc, out string? error);
```

```csharp
// ❌ 反例：吞掉驱动加载异常，用户只看到「连接失败」
try { driver = LoadDriver(path); }
catch { /* ignore */ }
```

### 7.3 全局错误码段位

`ErrorDescriptor.Code` 是**稳定字符串**，一旦发布不得复用或改义。按归属分配前缀，禁止跨段借用：

| 前缀 | 归属项目 | 示例 |
|---|---|---|
| `CORE.*` | `LinqCode.Core`（解析、对象图、文本、上限） | `CORE.PARSE_FAILED` |
| `RT.*` | `LinqCode.Runtime`（编译、执行、结果、设置、NuGet、查询文件） | `RT.COMPILE_FAILED` |
| `PRO.*` | `LinqCode.Protocol`（握手、版本、序列化） | `PRO.HANDSHAKE_TIMEOUT` |
| `HOST.*` | `LinqCode.Host`（宿主启动、IPC 服务端、输出捕获） | `HOST.START_FAILED` |
| `DB.*` | `LinqCode.Drivers.EFCore` 及后续驱动（连接、Schema、SQL） | `DB.CONNECT_FAILED` |
| `UI.*` | `LinqCode.UI`（窗口、编辑器、网格、对话框） | `UI.GRID_EXPORT_FAILED` |
| `SET.*` | 设置、配置文件、恢复快照 | `SET.CORRUPT` |
| `PLG###` | 插件体系，**冻结为 `PLG001`–`PLG017`**，定义见[插件规范](LINQCode-插件规范.md) | `PLG004` |
| `AI###` | `LinqCode.AI`（`AiErrorCodes`：`AI001`–`AI013`） | `AI002`（未授权）、`AI008`（文档已变化） |
| `UNEXPECTED` | 未分类兜底，仅全局兜底使用 | — |

已登记的具体错误码（新增必须先加到此表）：

| Code | 产生场景 | MessageKey |
|---|---|---|
| `UNEXPECTED` / `UI.UNEXPECTED` | 全局兜底；UI 未分类异常 | `Error.Unexpected` |
| `UI.NUGET_FAILED` | UI 侧触发 NuGet 还原失败 | `Error.NuGetFailed` |
| `UI.CONNECTION_RESOLVE_FAILED` | 连接解析失败或未配置解析器 | `Error.ConnectionResolveFailed` |
| `UI.CONNECTION_REQUIRED` | SQL 查询未选择连接 | `Error.SqlNeedsConnection` |
| `UI.DEBUG_START_FAILED` | 调试会话启动失败 | `Error.DebugFailed` |
| `UI.DEBUG_UNSUPPORTED` | 对 SQL 查询启动调试 | `Error.DebugUnsupported` |
| `RT.COMPILE_FAILED` | 编译失败或诊断输出 | `Error.CompileFailed` |
| `RT.UNSUPPORTED` | 编译器不支持的查询形态（诊断码） | — |
| `DB.QUERY_FAILED` | SQL 执行失败 | `Error.QueryFailed` |
| `HOST.QUERY_FAILED` | 进程内执行用户代码失败 | `Error.QueryFailed` |
| `HOST.PROCESS_EXITED` | 宿主进程异常退出 | `Error.HostFailed` |

> `DB.*` / `HOST.*` 两条由 `LinqCode.Runtime` 的执行器产生，前缀按**故障域**（数据库、宿主进程）登记，便于日志定位；其余 UI 码统一走 `LinqCode.UI` 的 `ResultChunkFactory.UiError`。

**必须**：

1. 新增错误码先在本表登记段位，再在代码使用；不得出现表外前缀。
2. `Code` 面向日志与支持定位，`MessageKey` 面向用户；UI 只显示本地化文案 + 可复制的 `Code`。
3. 同一 `Code` 的语义不变；行为变化用新码，旧码保留（可标 `[Obsolete]`）。
4. 插件错误码继续沿用 `PLG###`，不并入 `LP` 或 `RT` 段。
5. 验收：新增错误码必须同时有 `MessageKey` 的 zh-Hans 与 en 资源，否则门禁不通过。

## 8. 资源与生命周期

**必须**：持有 `IDisposable`/`IAsyncDisposable` 的字段，类型本身实现对应接口，或用 `using`。
**必须**：进程、管道、`AssemblyLoadContext`、数据库连接、文件句柄必须有确定释放路径。
**应该**：优先 `await using`；`Dispose` 幂等。
**禁止**：在 `Dispose` 中抛异常。
**必须**：卸载 `AssemblyLoadContext` 前清理静态引用，否则内存泄漏（写注释说明）。

## 9. 注释与文档

### 9.1 语言与内容

**必须**：注释用中文（用户约定）。
**必须**：注释解释「为什么」，不复述「是什么」。
**必须**：公开 SDK（`LinqCode.Extensibility`）的公开成员写 XML 文档注释。
**应该**：复杂算法/协议在方法头写 3–6 行说明输入、输出、边界。

### 9.2 标记

```csharp
// ponytail: 全局锁串行化编译，上限是 8 核以上无收益；升级路径：按 QueryDocument 哈希分片加锁
```

**必须**：所有已知上限的简化都留 `ponytail:` 注释，写清「上限」与「升级路径」。
**禁止**：`// TODO` 无责任人/无 issue；应写 `// TODO(#123): ...`。

## 10. 日志与可观测性

**必须**：结构化日志（`Microsoft.Extensions.Logging`），禁止字符串拼接日志。
**必须**：日志脱敏：连接串、密码、API Key、令牌、用户路径中的用户名。
**必须**：关键路径带耗时（编译、启动宿主、执行、结果首屏）。
**应该**：日志级别语义稳定：`Trace` 逐步、`Debug` 诊断、`Info` 用户可见里程碑、`Warn` 可恢复异常、`Error` 失败。
**禁止**：循环内逐条 `Info` 刷屏。

## 11. 配置与常量

**必须**：魔法数字具名；时间、大小、上限集中在 `Limits`/`Options`。
**必须**：配置项有默认值、作用域、是否需重启、说明。
**应该**：配置对象不可变，变更走「复制 + 替换」。
**禁止**：业务代码直接读环境变量/注册表；统一走 `IPlatformServices`。

## 12. 测试

### 12.1 分层

| 层级 | 范围 | 工具 |
|---|---|---|
| 自检 | 单文件算法/解析器 | `Debug.Assert` 或最小 `Main` 自检 |
| 单元 | 纯逻辑（对象图、头部解析、CSV、路径） | xUnit |
| 集成 | 编译+执行、驱动、SQL（可用本地容器/SQLite） | xUnit + 固定样例脚本 |
| 架构 | 依赖方向、命名空间禁令 | 反射断言 |
| 回归 | `samples/*.linq` 全量执行对比 | xUnit 理论数据 |

**必须**：非平凡逻辑至少一个失败即报警的检查（用户约定）。
**必须**：测试命名 `方法_场景_预期`。
**禁止**：测试依赖网络、真实用户目录、系统时间（用注入时钟/临时目录）。
**应该**：每个模块配 3–5 个示例脚本作为可执行验收用例。

### 12.2 UI 自动化

| 规则 | 说明 |
|---|---|
| 框架 | FlaUI（MIT）驱动 WPF；不引入商业 UI 测试工具 |
| 覆盖 | 只覆盖 P0 路径：新建→编辑→F5→结果、取消、宿主崩溃重连、连接→网格、恢复未保存 |
| 隔离 | 每个用例独立临时数据目录；启动前清理 Settings/Recovery |
| 稳定性 | 等待用条件轮询，不用固定 `Sleep`；失败自动截图 + 附日志 |
| 标记 | 不稳定用例打 `ui-flaky` 标签并进隔离队列，禁止长期 `Skip` |

**必须**：UI 自动化只断言用户可见结果（文本、控件状态），不反射内部实现。

### 12.3 样例脚本库

- `samples/` 全部**自研**，禁止复制参考程序示例文本。
- 目录按验收编号组织：`samples/core/qm-01.linq`、`samples/runtime/cmp-01.linq`。
- 每个样例配 `expected/<同名>.json` 快照（结果文本 + 关键状态）。
- 回归 = 样例全量执行 + 快照比对；新增 AC 必须同步新增样例。
- 样例同时作为 AI（M8）的上下文与工具验证素材。

### 12.4 性能基准

| 指标 | 测法 | 基线 |
|---|---|---|
| 冷启动到可交互 | 进程外计时，10 次取中位数 | 见规范第 21 节 |
| F5 到首结果 | 进程外计时，固定脚本 | 见规范第 21 节 |
| Schema 单节点懒加载 | 驱动层埋点 | < 300 ms |
| 纯逻辑吞吐 | BenchmarkDotNet（对象图、格式化、解析） | 不劣化 20% |

**必须**：基准项目与单元测试分离，CI 只在 `perf` 标签或夜间跑。
**必须**：超标 20% 视为失败，需附原因或调整基线（调整基线要改文档）。

### 12.5 测试数据

**必须**：临时目录 + 注入时钟；数据库用 SQLite 文件或本地容器；密码用假值。
**禁止**：读取真实用户配置、真实连接串、真实 API Key；禁止提交生产数据。

## 13. 代码风格与工具

**必须**：`.editorconfig` 统一缩进/换行/命名；CI 执行 `dotnet format --verify-no-changes`。
**必须**：`<Nullable>enable</Nullable>`、`<ImplicitUsings>enable</ImplicitUsings>`、`<AnalysisLevel>latest-recommended</AnalysisLevel>`。
**应该**：`src` 开启 `TreatWarningsAsErrors`；生成代码/迁移文件排除。
**必须**：文件级命名空间（`namespace X;`），禁止块级嵌套命名空间。
**必须**：`using` 排序由格式化器处理，不手工维护。

`Directory.Build.props` 建议：

```xml
<Project>
  <PropertyGroup>
    <LangVersion>latest</LangVersion>
    <Nullable>enable</Nullable>
    <ImplicitUsings>enable</ImplicitUsings>
    <AnalysisLevel>latest-recommended</AnalysisLevel>
    <EnforceCodeStyleInBuild>true</EnforceCodeStyleInBuild>
    <TreatWarningsAsErrors Condition="'$(Configuration)'=='Release'">true</TreatWarningsAsErrors>
    <Deterministic>true</Deterministic>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
</Project>
```

`Directory.Packages.props` 只放版本，不重复写依赖：

```xml
<Project>
  <PropertyGroup>
    <ManagePackageVersionsCentrally>true</ManagePackageVersionsCentrally>
  </PropertyGroup>
  <ItemGroup>
    <PackageVersion Include="AvalonEdit" Version="[6.3.1]" />
    <PackageVersion Include="Microsoft.CodeAnalysis.CSharp.Workspaces" Version="[4.14.0]" />
    <!-- 版本必须与《依赖与许可证台账》一致 -->
  </ItemGroup>
</Project>
```

---

# 第二部分 架构规范

## 14. 分层与依赖方向

```
        ┌─────────────────────────────┐
        │ UI (WPF) / CLI              │
        └──────────────┬──────────────┘
                       │ 只依赖契约
        ┌──────────────▼──────────────┐
        │ Execution（会话/IPC 契约）   │
        └──────────────┬──────────────┘
                       │
        ┌──────────────▼──────────────┐
        │ Runtime（编译/执行/结果）    │
        └──────────────┬──────────────┘
                       │
        ┌──────────────▼──────────────┐
        │ Core（领域模型/DTO）         │
        └─────────────────────────────┘

  横向：Extensibility（SDK）只依赖 Core；Drivers 依赖 Extensibility。
  模块：Modularity 只依赖 Abstractions；AI 只依赖 Abstractions，由 App 组合注入宿主端口。
  进程：Host 依赖 Runtime + Execution，不依赖 UI。
```

**必须**：依赖只能向下，禁止反向引用与循环引用。
**必须**：UI 不得直接 `new` 宿主/编译器；通过接口注入。
**必须**：Core 不含 `System.Windows`、`Microsoft.Win32`、`System.Data.SqlClient`、`HttpClient`。

## 15. 模块契约

### 15.1 契约冻结

**必须**：对外 SDK（驱动、工具、结果节点）在 v1 发布前定稿；发布后只增不改。
**必须**：契约变更走版本化（`DataContract` 命名空间/`Version` 字段），不做破坏性修改。
**应该**：新增成员提供默认实现（接口默认方法或基类虚方法），避免破坏实现方。

### 15.2 DTO 规则

**必须**：跨层/跨进程传输只用 DTO，不传 `DataTable`、`DbConnection`、`UIElement`、闭包。
**必须**：DTO 可序列化、无行为、无框架类型。
**应该**：DTO 命名 `...Info`/`...Snapshot`/`...Request`/`...Result`。

### 15.3 结果对象图

**必须**：`Dump` 先在宿主侧构建 `ObjectNode` 树，再格式化为 HTML/网格数据；禁止在 `Dump` 内直接拼 HTML。
**必须**：格式化器可替换（`IFormatter`），HTML/文本/CSV 共用同一棵树。
**应该**：节点构建有深度、元素数、字符串长度上限（防爆内存）。

## 16. 进程边界

**必须**：GUI 与脚本执行分离进程；GUI 不因脚本崩溃退出。
**必须**：跨进程调用全部异步 + 超时 + 取消；默认超时可配。
**必须**：跨进程异常序列化为结构化错误（类型、消息、堆栈摘要），不直接抛原始异常对象。
**必须**：大对象分页/分块传输；单次消息设上限。
**必须**：宿主进程有独立工作目录与环境变量副本。
**应该**：宿主预热池，空闲回收；崩溃后自动重建一次。
**禁止**：跨进程持有对方对象引用（除显式代理）；代理必须有生命周期与失效检测。

## 17. UI 架构

**必须**：MVVM；View 不写业务逻辑，ViewModel 不引用控件类型。
**必须**：命令集中注册（ID → 执行体/快捷键/可见性），禁止散落 `Click +=`。
**必须**：长任务可取消，UI 不阻塞超过 100 ms。
**应该**：面板与文档解耦；关闭标签只释放视图，不销毁查询模型。
**应该**：主题/尺寸走资源与绑定，禁止硬编码颜色。

**必须**（双前端）：界面与功能分离是硬约束，新增前端只能经 `LinqCode.Abstractions` 的契约接入功能层；
前端工程之间**不得相互引用**（`LinqCode.Arc` 不引 `LinqCode.UI`/`LinqCode.App`），也不得绕开组合根自建内核装配。
**必须**：每个前端自带组合根（`LinqCode.App/Composition` 与 `LinqCode.Arc/Services`），
注册的实现必须来自同一批程序集——否则「两个界面的行为不一致」会被当成 UI bug 排查。
**应该**：新增前端同时补三条架构测试：不引其他前端、引用功能层关键契约、不引宿主内核。

## 18. 扩展与插件

**必须**：每个第三方驱动独立 `AssemblyLoadContext`。
**必须**：加载失败给出「缺哪个依赖/哪个类型」的可操作错误。
**必须**：插件不得影响主程序启动；失败降级为「该驱动不可用」。
**应该**：插件 SDK 单独发包并附最小示例。
**禁止**：插件直接修改主程序静态状态。

## 19. 持久化与兼容

**必须**：用户数据与机器缓存分离（漫游 vs 本地）。
**必须**：`.linq` 头部只写非默认值；未知元素保留，避免旧版本破坏新文件。
**必须**：读写保留 BOM/换行/编码。
**必须**：密码、令牌用 DPAPI（Windows）或平台等价物，禁止明文。
**应该**：所有持久化格式带版本号，迁移可回滚。
**禁止**：把绝对路径写入可共享文件（用相对路径或连接名）。

## 20. 安全

| 面 | 规则 |
|---|---|
| 凭据 | DPAPI 加密；日志脱敏；不回显完整 Key |
| 脚本执行 | 明确告知风险；默认隔离进程；危险操作需确认 |
| AI 工具 | 写/执行/联网默认审批；临时目录白名单；可记忆但可撤销 |
| 网络抓取 | 禁止私网/回环/链路本地/元数据地址；DNS 后二次校验；限制重定向 |
| 驱动 | 独立 ALC；声明依赖；不自动执行安装脚本 |
| 更新 | 签名校验；HTTPS；失败回滚 |
| 文件 | 路径规范化后再校验；禁止 `..` 逃逸 |

**必须**：安全校验放在系统边界，且集中实现（`SsrfGuard`、`PathGuard`），禁止每个调用点各写一份。

## 21. 性能预算（验收基线）

| 场景 | 目标 |
|---|---|
| 冷启动到可输入 | < 2.5 s |
| 热启动 | < 1.5 s |
| 按键响应 | < 16 ms |
| 补全弹出 | < 250 ms |
| 诊断刷新（防抖后） | < 300 ms |
| 宿主启动（预热命中） | < 150 ms |
| 结果首屏 | < 100 ms |
| 空闲内存 | < 300 MB |
| 大结果 | 只渲染可视区，行数上限可配 |

**必须**：任何「全量扫描/全量序列化/全量渲染」都要有上限与降级。
**应该**：性能关键路径加计时日志，回归对比。

## 22. 可测试性与可观测性

**必须**：核心逻辑不依赖静态单例；时间、文件系统、进程、网络可注入。
**必须**：`IPlatformServices`、`IClock`、`IFileSystem`（必要时）作为边界抽象；不要为每个类造接口。
**应该**：每个进程有实例 ID、会话 ID，日志可串联。
**应该**：错误报告包含版本、OS、驱动、最近操作（脱敏）。

## 23. 架构决策记录（ADR）

**必须**：影响面超过一个模块的技术选择写 ADR（一页以内）：

```markdown
# ADR-0001 编辑器控件选用 AvalonEdit
## 背景
## 决策
## 备选方案
## 后果（正面/负面）
## 复审条件
```

**应该**：ADR 存放在 `docs/adr/`，编号递增，不修改已接受的历史 ADR，只新增「取代」记录。

已定决策：

| 编号 | 决策 | 状态 | 影响阶段 |
|---|---|---|---|
| ADR-0001 | 编辑器采用 AvalonEdit，不用 Actipro | 已接受 | M4 |
| ADR-0002 | IPC 用 `StreamJsonRpc` over Named Pipe；`Framing` 仅结果大载荷旁路 | 已接受 | M0/M2 |
| ADR-0003 | Windows 用 WPF + Arc 双前端；macOS/Linux 由 Avalonia 前端 `LinqCode.Arc` 跨平台编译出包 | 已接受 | M7 |
| ADR-0004 | AI 后置 M8；工具从 28 个裁剪到 5 个 | 已接受（工具数由 ADR-0007 取代） | M8 |
| ADR-0005 | v1 不含授权/订阅校验；商业化单列 M9 | **待产品确认** | M7 |
| ADR-0006 | `.linq` 兼容参考格式；未知元素/字段原样保留 | 已接受 | M1 |
| ADR-0007 | AI v1.1 扩展为 16 个受控工具 + 提示词技能 + 长期记忆；仍不引入任意代码/文件/进程执行，MCP 后置 | 已接受 | M8 |
| ADR-0008 | MCP 双传输（stdio 不继承环境）+ 双闸门（启动审批 / 每次调用审批，绑定配置指纹）；服务器自称只读不免审批 | 已接受 | M8 |
| ADR-0009 | MCP HTTP 端点只做字符串级守卫，**接受 DNS 重绑定残余风险**；私有网段有意放行，靠 https + 审批可见性兜底 | 已接受（含已知限制） | M8 |
| ADR-0010 | 共享内核原语（`ModuleGraph`/`ModuleHealth`/`ModuleStateStore`/`ContributionRegistry`）下沉 `LinqCode.Abstractions.Modules`，内核与插件宿主共用；插件版本范围校验留在插件层 | 已接受 | P2/P3/P4 |
| ADR-0011 | 进程插件 = 独立进程 + 命名管道 JSON-RPC，v1 只贡献命令；目录内入口自动可信、插件另起的进程仍走白名单；命令集必须与清单一致 | 已接受 | P4 |
| ADR-0012 | 插件作为模块：描述符在组合期进 `ModuleRegistry`（`PluginModuleLoader`/`PluginModuleAdapter`），程序集仍由插件宿主加载；内核卸载=挂起到 `Registered`、`IPluginManager.UnloadAsync`=终态；禁用只写 `plugin-state.json` | 已接受 | P2/P4 |

---

# 第三部分 编程范式要求

## 24. 采用哪些范式，用在哪里

| 模块 | 主导范式 | 说明 |
|---|---|---|
| Core 领域模型 | 面向对象 + 值对象 | 不可变 record，行为内聚 |
| 结果对象图 | 函数式 + 访问者 | 纯转换，节点不可变，格式化器可替换 |
| 编译/执行 | 管道 + 异步 | 阶段清晰，取消贯穿 |
| 会话/宿主 | 面向对象 + 契约 | 生命周期显式，边界清晰 |
| UI | MVVM + 事件驱动 | 数据绑定，命令集中 |
| 结果流 | 生产者/消费者（流式） | 执行中增量到达 |
| 驱动 | 插件 + 模板方法 | 稳定基类 + 少量钩子 |
| AI | Agent 循环 + 策略模式 | 工具注册、审批策略、Provider 策略 |
| 设置 | 不可变 + 写时复制 | 读多写少，变更可追踪 |

**必须**：每个模块在 README/ADR 中声明主导范式，避免同一问题出现两种风格。

## 25. 面向对象规则

**必须**：封装不变量；属性不暴露可变集合。
**必须**：构造完成即有效（无「先 new 再 Init」的两阶段对象，框架要求除外）。
**应该**：优先「小对象 + 组合」；避免继承层次超过 3 层。
**禁止**：贫血模型 + 上帝 Service 同时存在；行为应靠近数据。

## 26. 函数式规则

**必须**：纯函数不修改入参、不读全局状态、不产生 I/O。
**必须**：转换优先 `Select/Where/ToDictionary`，但热路径避免多次枚举。
**应该**：用 `Result<T>`/`TryX` 表达可预期失败，不用异常。
**禁止**：在 LINQ 链中做副作用（写日志除外，且要谨慎）。
**禁止**：为「函数式」引入第三方库；BCL 足够。

## 27. 事件驱动与流式

**必须**：事件发布者不假设订阅者同步完成；异常在订阅者内部消化。
**必须**：事件订阅有解除路径，避免长生命周期对象泄漏。
**应该**：结果流用 `IAsyncEnumerable<T>` 或显式回调接口，二选一，不混用。
**禁止**：用事件实现请求/响应（应使用 `Task`）。

## 28. 异步范式

**必须**：`Task` 表示「一次异步操作」，`IAsyncEnumerable` 表示「异步流」。
**必须**：取消是协作式的；不可取消的阻塞调用必须隔离到独立进程/线程并设置强杀兜底。
**禁止**：用 `Task.Run` 包装 I/O；用线程休眠模拟等待。

## 29. 契约式设计

**必须**：公开 API 明确前置条件（参数校验）与后置保证（返回值语义）。
**必须**：信任内部调用，不重复校验；只在边界校验。
**应该**：不变量用类型表达（如 `NonEmptyString`、`PositiveInt` 仅在确有价值时引入，避免过度包装）。
**禁止**：用断言替代用户输入校验。

## 30. 明确禁止的范式

| 反范式 | 表现 | 替代 |
|---|---|---|
| Service Locator | 到处 `Container.Resolve<T>()` | 构造函数注入 |
| 静态可变全局 | `public static List<X> Cache` | 实例状态或注入缓存 |
| 上帝类 | `MainForm` 承担全部逻辑 | 拆分为 Shell + 各面板 |
| 时间耦合 | 必须先调 A 再调 B 才正确 | 构造函数/状态机保证顺序 |
| 隐式副作用 | 属性 getter 写文件/发请求 | 显式方法 |
| 双重真相 | UI 与模型各存一份状态 | 单一数据源 + 绑定 |
| 异常流控 | `throw` 表示「没找到」 | `TryX`/可空 |
| 复制粘贴抽象 | 为两处相似代码造基类 | 先重复，第三次再抽象 |

---

# 第四部分 落地与门禁

## 31. 代码评审清单（PR 必过）

**设计**

- [ ] 改动是否最小？有没有更简单的复用/删除方案？
- [ ] 是否引入未要求的抽象、依赖、配置项？
- [ ] 依赖方向是否正确（UI → Execution → Runtime → Core）？
- [ ] 公开契约是否破坏兼容？是否需要 ADR？

**正确性**

- [ ] 边界输入（空、超长、非法路径、null）是否处理？
- [ ] 异步是否全链路？是否传递 `CancellationToken`？
- [ ] 异常是否被吞？消息是否可读、是否保留内部异常？
- [ ] 资源是否确定释放（进程/管道/ALC/连接/文件）？
- [ ] 跨进程是否只传 DTO？是否有超时与上限？

**质量**

- [ ] 单类 ≤300 行、单方法 ≤40 行、参数 ≤5？
- [ ] 命名是否表意？布尔是否肯定语义？
- [ ] 注释是否解释「为什么」？简化是否留 `ponytail:`？
- [ ] 日志是否脱敏？是否无循环刷屏？

**验证**

- [ ] 是否留下一个失败即报警的检查？
- [ ] 是否跑过 `dotnet build` / `dotnet test` / `dotnet format`？
- [ ] 涉及 UI 是否验证了键盘、中文输入、DPI、深色主题？
- [ ] 涉及数据是否验证了 SQL Server 与 SQLite 两条路径？

## 32. CI 门禁

```bash
dotnet build -c Release -warnaserror
dotnet format --verify-no-changes
dotnet test -c Release --no-build
```

**必须**：以下任一失败即阻断：

1. 编译警告（src）；
2. 格式不符；
3. 单元/集成测试失败；
4. 架构测试失败（禁止的引用/命名空间）；
5. 公开 API 基线变更未声明。

**应该**：PR 模板附「影响模块 / 风险 / 回滚方式 / 验证命令」。

## 33. 架构测试（轻量实现）

不引第三方架构测试库，用反射做最小断言：

```csharp
[Fact]
public void Core_不得引用UI与网络()
{
    var asm = typeof(QueryDocument).Assembly;
    var banned = new[] { "PresentationFramework", "System.Windows.Forms", "System.Net.Http" };
    var refs = asm.GetReferencedAssemblies().Select(a => a.Name);
    Assert.Empty(refs.Intersect(banned));
}
```

**必须**：至少覆盖 3 条：Core 无 UI 依赖、Extensibility 无 UI 依赖、UI 不引用 Host 内部类型。

## 34. 度量与例外

| 度量 | 目标 | 处理 |
|---|---|---|
| 类行数 P95 | ≤ 300 | 超出需 PR 说明 |
| 方法圈复杂度 P95 | ≤ 10 | 超出拆分 |
| 测试覆盖（Core/Runtime） | ≥ 70% | 低于需说明 |
| 编译警告 | 0 | 阻断 |
| 新增依赖 | 需评审 | 说明替代方案 |

**应该**：例外记录在 PR 描述，不写进代码注释（`ponytail:` 只记录技术上限，不记录流程豁免）。

---

# 第五部分 反例总表

> 三要素：错误代码（症状）→ 根因 → 正确做法。检测手段用于 CI/评审。

| # | 症状 | 根因 | 正确做法 | 检测 |
|---|---|---|---|---|
| 1 | UI 卡死、偶发死锁 | UI 线程 `.Wait()` 异步 | 全链路 `await` | 评审 + 分析器 |
| 2 | 脚本崩溃导致 IDE 退出 | 执行未隔离进程 | 宿主进程 + 崩溃重建 | 集成测试 |
| 3 | 结果面板空白/错乱 | 跨进程传 `DataTable`/控件 | 传 `ObjectNode` DTO | 架构测试 |
| 4 | 改了代码不生效 | 编译缓存键缺项 | 键含源码/引用/选项/版本 | 单元测试 |
| 5 | 内存持续上涨 | ALC 卸载残留静态引用 | 清理静态 + 卸载测试 | 长跑测试 |
| 6 | 大结果卡死 | 全量序列化/渲染 | 分页 + 虚拟化 + 上限 | 性能测试 |
| 7 | 脚本静默连错库 | 连接重命名未更新引用 | 重命名级联 + 校验 | 集成测试 |
| 8 | 密码出现在日志 | 连接串未脱敏 | 统一脱敏器 | 日志断言 |
| 9 | AI 读取内网服务 | 未做 SSRF 防护 | 集中 `SsrfGuard` | 安全测试 |
| 10 | AI 误删文件 | 写操作默认放行 | 审批 + 白名单 | 工具测试 |
| 11 | 中文文件名乱码 | 未保留编码/BOM | 读写保留编码 | 文件测试 |
| 12 | 旧版本破坏新文件 | 头部未知元素被丢弃 | 解析保留未知节点 | 兼容测试 |
| 13 | 驱动升级需重启 | 未使用可卸载 ALC | 独立 ALC + 卸载 | 集成测试 |
| 14 | 插件加载失败无提示 | 异常被吞 | 结构化错误（缺依赖名） | 评审 |
| 15 | 上帝类 3000 行 | 职责未拆 | 按变化原因拆分 | 行数统计 |

---

## 35. 与其他文档的关系

| 文档 | 关系 |
|---|---|
| [LinqCode 开发架构文档](LINQCode开发架构文档.md) | 模块与功能范围；本规范约束其实现方式 |
| [LINQCode-四个子系统深挖.md](LINQCode-四个子系统深挖.md) | 四个子系统的技术选型；本规范提供落地约束 |
| ADR（`docs/adr/`） | 记录本规范未覆盖的重大决策 |

**下一步**：确认第 14 节的项目划分与第 31 节评审清单；确认后我生成 `.editorconfig`、`Directory.Build.props` 与架构测试骨架。
