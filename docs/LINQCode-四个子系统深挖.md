# 参考LinqPad：四个关键子系统深挖

> 配套文档：[LinqCode 开发架构文档](LINQCode开发架构文档.md)
> 版本：v0.3（决策项已收敛；M0–M8 路线图）
> 深挖对象：编辑器与语言服务、数据驱动与 SQL、AI、跨平台与部署
> 结论先行：四个子系统的技术路线已可定稿，主文档第 9 节对应决策项在本篇给出建议答案。

---

## 0. 四个子系统的界定

主文档在「待决策项」里标出了 4 个会显著影响架构的问题。本篇把它们展开为可实施的子系统设计：

| 编号 | 子系统 | 对应主文档模块 | 核心问题 |
|---|---|---|---|
| A | 编辑器与语言服务 | M05 + M06 | 用哪个编辑器控件？Actipro 的能力如何等价实现？ |
| B | 数据驱动与 SQL | M11 + M12 + M13 | 驱动 SDK 怎么定？v1 支持到哪？SQL 链路怎么走？ |
| C | AI | M15 | 支持哪些 Provider？工具与审批怎么做？外部集成要不要抄？ |
| D | 跨平台与部署 | M01 + M19 + M21 | 能不能跨平台？部署形态怎么选？ |

---

# A. 编辑器与语言服务

## A.1 参考实现拆解

### A.1.1 控件与继承链（已确认）

```
Actipro SyntaxEditor
  └─ CustomSyntaxEditor（GUI/UI/CustomSyntaxEditor.cs:18）
       implements IEditorViewTextInputEventSink, IDisposable
       └─ QueryEditor（GUI/UI/QueryEditor.cs:44）
            implements IEditorViewPointerInputEventSink,
                       ICodeSnippetTemplateSessionEventSink,
                       IEditorViewKeyInputEventSink,
                       IEditorDocumentTextChangeEventSink
```

`QueryEditor` 直接实现 4 个输入/文档事件接口，说明它把「键盘、鼠标、文本变更、代码片段」全部接管，而不是靠控件默认行为。

### A.1.2 Actipro 的耦合面

GUI 中直接 `using ActiproSoftware.*` 的文件覆盖了远超编辑器的范围：

- `DocumentManager`：文档模型、Tagging、Outlining；
- `KeyboardManager`：键位映射（依赖 `SyntaxEditor` 原语）；
- `UIProgram`：主题/控件初始化；
- `AllCommands`：命令定义里直接引用编辑器命令；
- `AI/AIAgent`、`AI/AIUtils`、`AI/Assistant/*`、`AI/ClaudeCode/*`：AI 功能直接操作 Actipro 的 `ITextSnapshot`、`ITextDocument`。

结论：**编辑器控件不是可替换的局部组件，而是 GUI 的底座**。复刻时必须在项目初期就换掉，不能等写完再换。

### A.1.3 词法层（已确认）

`GUI/UI/Lexers/` 8 个文件：

| 文件 | 作用 |
|---|---|
| `BaseSyntaxLanguage.cs` | 语言基类，统一 lexer/分类/折叠 |
| `CSharpSyntaxLanguage.cs` / `RoslynSyntaxLanguage.cs` | C# 语法与 Roslyn 语义接入 |
| `VBSyntaxLanguage.cs` / `FSharpSyntaxLanguage.cs` | VB / F# |
| `SqlSyntaxLanguage.cs` | SQL 高亮 |
| `RoslynOutliner.cs` | 基于 Roslyn 的大纲 |
| `SmartLineBasedLineCommenter.cs` | 智能行注释 |

对应资源是 `.langdef` XML（Actipro 1.0 schema）：分类样式、Lexer 状态机、正则 Token。

### A.1.4 装饰层（已确认，49 个文件）

`GUI/UI/EditorTagging/` 的 49 个类可归为 6 组：

| 组 | 代表类 | 作用 |
|---|---|---|
| 诊断 | `DiagnosticSquiggleTag`、`DiagnosticIndicator`、`DiagnosticClassificationTag`、`DiagnosticIndicator` | 波浪线、错误标记、分类着色 |
| 灯泡/代码修复 | `BulbLineIndicator`、`CodeFixBulbLineIndicator`、`NoteBulbLineIndicator` | 左侧灯泡、建议入口 |
| 断点/运行时 | `BreakpointIndicator`、`RuntimeErrorIndicatorTag`、`NumberedBookmarkIndicatorTag` | 断点、运行时错误行、书签 |
| 大纲/提示 | `TipTag`、`TipTagger`、`TipAdornmentManager`、`IPIndicatorTag` | 悬停提示、参数提示 |
| AI 内联 | `InlineInstructionManager`、`InlineInstructionTagger`、`GhostTag`/`GhostTagger`、`InsertionTag` | 内联指令、幽灵文本、插入预览 |
| Diff | `DiffHeaderTagger`、`ProposedInsertion*`、`ProposedDeletion*`、`ProposedDiffHeader*`、`ChangesPanel` | AI 改写的前后对比、接受/拒绝 |

这解释了为什么参考程序的 AI 体验好：**它不是弹窗给一段代码，而是在编辑器里做原地 diff**。复刻如果只做「侧栏聊天」，体验会差一档。

### A.1.5 Vi 模式（已确认）

`GUI/UI/Vi/` 仅 3 个文件：

- `EditMode.cs`：编辑态（Insert/Replace）
- `MotionMode.cs`：移动态（Normal/Visual）
- `ViEmulator.cs`：状态机，把按键翻译成编辑命令

说明 Vi 是「命令翻译层」，不侵入编辑器内核。复刻可以放在 P3，且实现成本可控。

## A.2 功能矩阵与实现归属

| 功能 | 参考实现位置 | 复刻方案 | 优先级 |
|---|---|---|---|
| 文本缓冲/编辑 | Actipro | AvalonEdit `TextDocument` | P0 |
| 语法高亮 | `.langdef` + `*SyntaxLanguage` | AvalonEdit `.xshd` | P0 |
| 行号/当前行/缩进线 | Actipro | AvalonEdit 内置 | P0 |
| 括号匹配/自动闭合 | Actipro + `QueryEditor` 事件 | AvalonEdit `BracketSearcher` + 自写 handler | P0 |
| 代码折叠 | Actipro Outlining | AvalonEdit `FoldingManager` | P1 |
| 补全 | Roslyn Completion + Actipro IntelliPrompt | AvalonEdit `CompletionWindow` + Roslyn | P0 |
| 签名帮助 | Roslyn SignatureHelp | AvalonEdit `OverloadInsightWindow` | P1 |
| QuickInfo | Roslyn QuickInfo | AvalonEdit `ToolTip` + `TextMarkerService` | P1 |
| 诊断波浪线 | `DiagnosticSquiggleTag` | AvalonEdit `TextMarkerService`（官方样例） | P0 |
| 灯泡/代码修复 | `BulbLineIndicator` + Roslyn CodeFix | 自绘 margin + `CodeAction` | P2 |
| 大纲 | `RoslynOutliner` | Roslyn SyntaxTree → Folding | P1 |
| 多光标/列选择 | Actipro | AvalonEdit 原生支持多选（有限） | P2 |
| Vi | `ViEmulator` | 独立状态机 + 命令映射 | P3 |
| 内联 AI diff | 49 个 Tag/Adornment 类 | AvalonEdit `BackgroundGeometryBuilder` 自绘 | P2 |
| 断点/执行行 | `BreakpointIndicator` | 自绘 margin | P1 |
| 查找替换 | Actipro | AvalonEdit `SearchPanel` | P0 |
| 缩放/字体 | Actipro | AvalonEdit `FontSize` 绑定 | P1 |

## A.3 选型对比

| 维度 | AvalonEdit | Monaco（WebView2） | Actipro（购买授权） | 自研 |
|---|---|---|---|---|
| 许可 | MIT | MIT | 商业授权 | — |
| WPF 集成 | 原生 | 需 WebView2 + JS 桥 | 原生 | 原生 |
| 高亮/折叠 | 成熟 | 极强 | 极强 | 工作量大 |
| 补全 UI | 有，需自接 Roslyn | 极强（LSP） | 极强 | 工作量大 |
| 多光标 | 基础 | 强 | 强 | 极大 |
| 断点/装饰 | 需自绘，但 API 够 | 需 JS 侧实现 | 内置 | 大 |
| 内联 diff | 可自绘 | 强（Decorations API） | 内置 | 大 |
| 与 Roslyn 同进程 | 是 | 否（跨 JS 桥） | 是 | 是 |
| 输入法/中文 | 好 | 好 | 好 | 需处理 |
| 上手成本 | 低 | 中 | 低（但付费） | 极高 |
| 长期风险 | 低 | 中（双技术栈） | 授权成本 | 高 |

**结论（建议定稿）**：v1 用 **AvalonEdit**。理由：

1. 与 Roslyn 同进程，语义信息零拷贝；
2. 断点/执行行/AI diff 都能用 `TextMarkerService` + 自绘 margin 实现；
3. MIT，无授权风险；
4. 中文输入法、IME、RTL 已经过大量项目验证。

Monaco 只在「补全体验必须对标 VS Code」时才值得，代价是引入 JS 工具链、跨桥通信、断点同步复杂。

## A.4 推荐分层架构

```
EditorHost（WPF 控件，AvalonEdit）
 ├─ DocumentLayer      TextDocument / 编码 / 换行 / 只读 / 大文件降级
 ├─ LexerLayer         .xshd 高亮 + 语义分类着色
 ├─ SemanticLayer      Roslyn Workspace/Compilation，诊断/补全/导航
 ├─ AdornmentLayer     margin（断点/执行行/灯泡）+ 文本标记（波浪线/diff）
 ├─ CommandLayer       ICommand → EditorCommand（缩进/注释/格式化/重命名）
 └─ AILayer            InlineInstruction → Ghost/Diff → 接受/拒绝
```

关键约束：**SemanticLayer 不允许直接引用 WPF**，只暴露 `Diagnostic[]`、`CompletionItem[]` 等纯数据；AdornmentLayer 负责把它们画出来。这样后续换 UI 框架（Avalonia）时语义层可整体复用。

## A.5 关键接口（建议冻结）

```csharp
// 语义服务：与 UI 解耦
public interface IEditorSemanticService
{
    Task<ImmutableArray<DiagnosticInfo>> GetDiagnosticsAsync(DocumentSnapshot doc, CancellationToken ct);
    Task<CompletionResult> GetCompletionsAsync(DocumentSnapshot doc, int caret, CancellationToken ct);
    Task<QuickInfo?> GetQuickInfoAsync(DocumentSnapshot doc, int position, CancellationToken ct);
    Task<ImmutableArray<DocumentSpan>> FindReferencesAsync(DocumentSnapshot doc, int position, CancellationToken ct);
    Task<WorkspaceEdit> RenameAsync(DocumentSnapshot doc, int position, string newName, CancellationToken ct);
    Task<ImmutableArray<CodeActionInfo>> GetCodeActionsAsync(DocumentSnapshot doc, TextSpan span, CancellationToken ct);
}

// 文档快照：值语义，便于跨线程/跨进程
public readonly record struct DocumentSnapshot(
    string FilePath, string Text, int Version, ScriptLanguage Language, QueryKind Kind);

// 装饰：纯数据，UI 层决定怎么画
public readonly record struct DiagnosticInfo(TextSpan Span, DiagnosticSeverity Severity, string Message, string Id);
public readonly record struct DocumentSpan(string FilePath, TextSpan Span, int Line, int Column);
```

## A.6 性能指标（验收基线）

| 场景 | 目标 |
|---|---|
| 10k 行文件输入延迟 | < 16 ms/键 |
| 诊断（防抖后） | < 300 ms |
| 补全弹出 | < 250 ms |
| 大文件降级阈值 | > 5 MB 关闭语义诊断，仅保留高亮 |
| 折叠计算 | 后台线程，UI 不阻塞 > 50 ms |
| 内联 diff 渲染 | < 100 ms |

## A.7 风险

1. **AvalonEdit 多光标弱**：列选择可用，但「多光标独立编辑」不如 VS Code。建议 P2 再评估是否补。
2. **Roslyn 版本绑定**：`Microsoft.CodeAnalysis.CSharp.Workspaces` 与 .NET SDK 版本有耦合，需固定版本并写升级说明。
3. **语法资源版权**：不能复制参考程序的 `.langdef`，`.xshd` 必须自写。
4. **内联 diff 工作量被低估**：参考程序 49 个装饰类大部分服务于 AI diff，这块单独就是一个小模块，排期要单列。

---

# B. 数据驱动与 SQL

## B.1 参考实现拆解

### B.1.1 驱动基类（已确认，42 个公开成员）

`DataContextDriver : MarshalByRefObject`，按职责分组：

| 组 | 成员 |
|---|---|
| 元信息 | `Name`、`Author`、`Version`、`LINQPadVersion`、`GetConnectionDescription`、`GetDescriptionForLLM` |
| 引用解析 | `GetAssembliesToAdd`、`GetNamespacesToAdd`、`GetNamespacesToRemove`、`OverrideDriverDependencies`、`GetMinimumSupportedFrameworkVersion`、`GetMaximumSupportedFrameworkVersion` |
| 上下文构造 | `GetContextConstructorParameters`、`GetContextConstructorParameterOverloads`、`GetContextConstructorArguments` |
| 生命周期 | `InitializeContext`、`OnQueryFinishing`、`TearDownContext`、`ClearConnectionPools`、`Reauthenticate` |
| 连接 | `GetIDbConnection`、`OpenConnection`、`GetProviderFactory`、`ExecuteESqlQuery`、`GetAppConfigPath`、`TestConnection`（推断） |
| UI | `ShowConnectionDialog`（两个重载）、`DisplayObjectInGrid` |
| 展示 | `GetCustomDisplayMemberProvider`、`PreprocessObjectToWrite` |
| 层级连接 | `IsParent`、`GetChildren`、`GetChildNodeName`、`MergeConnections`、`AreRepositoriesEquivalent` |
| 高级 | `CreateSaveChangesAdapter`（两个重载）、`SubscribeToConnectionMessages`、`OnCustomEvent`、`GetAccessTokenPath`、`SupportsTransactionIsolationLevels`、`AlwaysCopyLocal` |

> 这张表就是**驱动 SDK 的契约面**。复刻必须等价覆盖，否则第三方驱动无法迁移。

### B.1.2 内置驱动（已确认）

`DCDriverInfo.BuiltIn` 恰有 3 个：

| 驱动 | 显示名 | 自动创建 | 说明 |
|---|---|---|---|
| `L2SDriverInfo` | LINQ to SQL Enhanced (optimized for SQL Server) | 是 | 内置，SQL Server 专用 |
| `EFDynamicDriverInfo` | Entity Framework Core (multi-provider) | 是 | 运行时生成模型，多库 |
| `EFStaticDriverInfo` | Entity Framework Core (3.x → 11.x) | 否 | 用户已有 `DbContext` 程序集 |

驱动来源 `Location` 有 4 种：内置（空）、`NuGet`、`Portable`（xcopy 目录）、`LocalDataFolder`。

### B.1.3 隔离与加载（已确认）

- `DCDriverLoader`：每个驱动独立 `AssemblyLoadContext`，`InternalID` 标识内置驱动。
- `DriverProxy` / `DynamicDriverProxy` / `StaticDriverProxy`：跨 ALC 调用代理。
- `DCDriverInfo` 承载：`Name`、`Author`、`Version`、`IsAuto`、`Error`、`Loader`。
- 加载失败时给出明确错误（含类型全名、程序集路径、不兼容原因）。

### B.1.4 连接仓库（已确认）

- `Repository` 持久化到 `%APPDATA%\LINQPad\ConnectionsV2.xml`。
- `AppHost.FindRepository(name)` 按连接名解析，CLI `-cxname` 依赖它。
- 连接可分组、可父子（`IsParent` / `GetChildren`），支持「服务器 → 数据库」两层结构。
- 密码：`PasswordManager` + DPAPI；`AllowPasswordExpiryPrompts` 控制过期提示。

### B.1.5 SQL 执行链路（已确认）

| 组件 | 职责 |
|---|---|
| `SqlQueryRunnerBase` | 结果表写出（`WriteTables`）、消息（`AddMessage`）、影响行数（`RowsAffected`）、释放 |
| `SqlQueryRunner` | 主 SQL 执行，多结果集 |
| `SideChannelSqlRunner` | 侧通道执行，不打断主查询（Schema 刷新、AI 工具） |
| `SqlBatcher` | 批处理拆分（`GO` 分隔、参数化） |

结果经 `IDataReader` → `DataReaderNode` → 表格/网格。

## B.2 驱动生命周期时序

```
启动
 → DCDriverLoader 扫描（内置 3 + 本地目录 + NuGet + 便携目录）
 → 每个驱动独立 ALC，实例化 DataContextDriver
 → 读 DCDriverInfo / header.xml（Version）
 → 注册到驱动列表

新建连接
 → ShowConnectionDialog(cxInfo, isNew)
 → TestConnection（推断）
 → Repository 保存（ConnectionsV2.xml，密码 DPAPI）

执行查询
 → GetAssembliesToAdd / GetNamespacesToAdd / GetNamespacesToRemove
 → ResolveReferences（编译前）
 → GetContextConstructorArguments / Parameters
 → InitializeContext(cxInfo, context, executionManager)
 → [执行用户代码]
 → OnQueryFinishing（提交挂起更改）
 → TearDownContext（释放）
 → ClearConnectionPools（如需）
```

## B.3 支持范围分级（建议定稿）

| 级别 | 内容 | 里程碑 |
|---|---|---|
| v1 | EF Core 静态驱动 + SQL Server（`Microsoft.Data.SqlClient`）+ SQLite | M3 |
| v1.5 | EF Core 动态驱动（运行时生成 `DbContext`）+ 多 Provider | M4 |
| v2 | 第三方驱动 SDK 公开 + 驱动管理器 + 隔离加载 | M5 |
| v3 | LINQ to SQL 兼容、Oracle/MySQL/PostgreSQL 官方驱动包 | M6 |

理由：EF Core 静态驱动已能覆盖 80% 的「我有现成 DbContext」场景；动态驱动价值高但实现复杂（需 Roslyn 生成代码 + 反射建模型），不宜进 v1。

## B.4 SDK 契约（建议裁剪后冻结）

```csharp
public abstract class DataContextDriver : MarshalByRefObject
{
    public abstract string Name { get; }
    public abstract string Author { get; }
    public virtual Version Version => typeof(DataContextDriver).Assembly.GetName().Version!;

    // 连接
    public abstract string GetConnectionDescription(IConnectionInfo cxInfo);
    public virtual bool ShowConnectionDialog(IConnectionInfo cxInfo, ConnectionDialogOptions options) => false;
    public virtual bool TestConnection(IConnectionInfo cxInfo) => true;

    // 编译
    public virtual IEnumerable<string> GetAssembliesToAdd(IConnectionInfo cxInfo) => [];
    public virtual IEnumerable<string> GetNamespacesToAdd(IConnectionInfo cxInfo) => [];
    public virtual IEnumerable<string> GetNamespacesToRemove(IConnectionInfo cxInfo) => [];

    // 上下文
    public virtual object? CreateContext(IConnectionInfo cxInfo, QueryExecutionManager mgr) => null;
    public virtual void InitializeContext(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr) { }
    public virtual void OnQueryFinishing(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr) { }
    public virtual void TearDownContext(IConnectionInfo cxInfo, object context, QueryExecutionManager mgr) { }

    // 展示
    public virtual ICustomMemberProvider? GetCustomDisplayMemberProvider(object obj) => null;
    public virtual void PreprocessObjectToWrite(ref object obj, ObjectGraphInfo info) { }
}
```

> 与参考实现的差异：删掉 `MarshalByRefObject` 依赖（改用 RPC 代理），删掉一批 Windows 专属重载（`GetAppConfigPath`、`GetAccessTokenPath` 可后置）。**接口一旦公开就不再改**，裁剪要在公开前完成。

## B.5 Schema 模型与懒加载

参考模型的完整对象集（已确认）：`Database`、`Table`、`View`、`StoredProc`、`TableFunction`、`ScalarFunction`、`Relationship`、`Parameter`、`Column`、`TableType`、`Trigger`、`EnumType`、`EnumMember`、`ColumnAssociation`、`DbObjectKind`。

建议的懒加载契约：

```csharp
public sealed record ExplorerItem(
    string Text,
    ExplorerItemKind Kind,
    string? ToolTip = null,
    Func<CancellationToken, Task<IReadOnlyList<ExplorerItem>>>? Children = null,
    object? Tag = null);
```

要点：

1. `Children` 是异步回调，展开时才拉；
2. `Tag` 放驱动私有数据（连接、表名），UI 不解析；
3. 搜索过滤在驱动侧提供 `SearchAsync`（可选），否则 UI 侧对已加载节点过滤。

## B.6 SQL 子系统的实现要点

| 能力 | 实现 |
|---|---|
| 多结果集 | 循环 `IDataReader.NextResult()`，每个结果集独立写出 |
| `GO` 批处理 | `SqlBatcher` 按行首 `GO` 拆分，逐批执行 |
| 参数 | `DbCommand.CreateParameter()`，UI 统一参数面板 |
| 取消 | `DbCommand.Cancel()` + `CancellationToken` |
| 超时 | `CommandTimeout` 可配，默认 0（不限）但要能中断 |
| 侧通道 | 独立连接，避免污染主查询事务 |
| 事务隔离 | `SupportsTransactionIsolationLevels` 由驱动声明 |
| 错误 | `SqlException` 转结构化错误（行号、对象名、错误码） |

## B.7 安全清单

| 项 | 要求 |
|---|---|
| 密码落盘 | DPAPI `CurrentUser`，禁止明文 |
| 连接串日志 | 脱敏（`Password=`、`Pwd=`、`AccountKey=`） |
| 证书 | 默认校验证书；`TrustServerCertificate` 需显式勾选并警告 |
| 不安全连接 | `OptionsPanelConnectionSecurity` 统一开关 |
| 密码过期 | 提示续期，不静默失败 |
| 临时文件 | 连接配置不写临时目录 |
| 驱动权限 | 第三方驱动在独立 ALC，限制其访问范围（尽力而为） |

## B.8 验收

- 连接 SQL Server → 展开 Schema → 表/列/关系正确；
- 写 LINQ 查询返回 `IQueryable`，结果进网格；
- 写 SQL 多语句，返回 2 个结果集，各自成块；
- 密码错误时提示明确，不泄露连接串；
- 驱动加载失败时给出缺失依赖名；
- 侧通道查询执行时主查询不中断。

---

# C. AI 子系统

## C.1 参考实现拓扑

### C.1.1 Provider 与协议（已确认）

`AIKnownProvider` 的 5 个内置 + 1 个自定义：

| Provider | ID | CommsProtocol | ModelProtocol | 端点/通道 |
|---|---|---|---|---|
| Copilot | `Copilot` | `Copilot` | `Copilot` | 原生运行时（`ICopilot`） |
| Claude Code | `ClaudeCode` | `Anthropic` | `Anthropic` | Claude Code CLI，无 HTTP |
| OpenRouter | `OpenRouter` | `OpenRouter` | OpenAI / Anthropic（按模型前缀） | `https://openrouter.ai/api/v1/chat/completions` |
| OpenAI | `OpenAI` | `OpenAIResponses` | OpenAI | `https://api.openai.com/v1/responses` |
| Azure OpenAI | `Azure.OpenAI` | （推断 OpenAI 兼容） | OpenAI | `https://{resource}.openai.azure.com/openai/deployments/{deployment}/chat/completions` |
| 自定义 | `AddNewKnownProvider` | 继承 OpenRouter | 按模型 | 用户填 `CustomEndpoint` |

`AIProvider` 关键字段（已确认）：`Instance`、`ApiKey`（推断）、`AuthHeaderName`、`AdditionalHeaders`、`CustomEndpoint`、`Protocol`、`AzureResource`、`AzureDeployment`、`AzureApiVersion`、`GitHubHost`、`ManualCompletionModelOverride`、`AutomaticCompletionModelOverride`、`ChatModelOverride`。

`AIModel` 关键字段（已确认）：`ID`、`Name`、`Category`、`Warning`、`SystemRoleName`、`ContextWindowLimit`、`OutputTokenLimit`、`SupportsTemperature`、`SupportsReasoningHints`、`SupportedEffortLevels`、`AdditionalRequestParams`、`IsLowCost`、`Predefined`、`Hidden`、`OriginalIndex`。

### C.1.2 会话与 Agent（已确认）

| 类型 | 职责 |
|---|---|
| `AIAgent` | 一轮对话的执行器：组消息 → 调模型 → 处理 tool_call → 回填 |
| `ChatInput` | 输入参数：`AllowNativeTools`、`ApprovalAgentName`、`ApprovalRequestingContext` |
| `ChatMessage` | 消息（文本/角色/工具结果） |
| `ChatSessionHolder` | 会话持有：`Fingerprint`、`InProgress` |
| `IChatClient` | 抽象聊天客户端，Provider 各自实现 |
| `ToolDefinition` | 工具定义：名称、描述、是否需审批、委托 |
| `ToolCallLedger` | 工具调用账本 + 审批回调 |
| `ToolApprovalCategory` | 审批分类：`Verb`/`Noun`/`Imperative`/`IsNonDestructive` |
| `ApprovalOutcome` | 批准/拒绝/记住 |
| `ToolCallException` / `ToolFault` | 工具失败传播 |

### C.1.3 GUI 结构（已确认）

| 目录/文件 | 职责 |
|---|---|
| `UI/AI/Assistant/` | 聊天面板、`ChatPanel`、`PromptSaver`、`EditorCheckpoint`、`CurrentScriptPromptBuilder` |
| `UI/AI/Tools/` | 28 个工具实现 + `ToolApprovalManager`（推断） |
| `UI/AI/ClaudeCode/` | `ClaudeCodeSession`、`ClaudeCodeInlineSession`、`ClaudeCodeMcpSession`、`McpConnection`、`McpPipeListener`、`ClaudeCodeInstallDialog`、`ClaudeCodeTerminalControl` |
| `UI/AI/Copilot/` | 补全（LSP 通道，推断） |
| `UI/AI/ModelSelector` | 模型选择 |
| `RT/AI/AISettings.cs` | 持久化配置 |
| `RT/AI/PredefinedModels.cs` | 预置模型清单 |
| `RT/AI/ModelSpecifics.cs` | 各模型偏好（默认补全/聊天模型） |

## C.2 工具清单（28 个，已确认）

> **v1 只实现 5 个**：读脚本、写脚本、取编译错误、取 Schema、运行脚本。其余 23 个列 v2/Backlog，映射与理由见《阶段功能与验收标准》第 12 节。本表仅作为参考程序的能力全集。

| 分类 | 工具 | 需审批 | 说明 |
|---|---|---|---|
| 帮助 | `get_linqpad_help` | 否 | 按主题取帮助（含 API/示例） |
| 数据 | `get_datacontext_schema` | 是 | 当前连接 Schema |
| 数据 | `get_datacontext_table` | 是 | 指定表列定义 |
| 脚本读 | `read_current_script` | 否 | 读全文 |
| 脚本写 | `write_current_script` | 否 | 全文替换 |
| 脚本写 | `patch_current_script` | 否 | 补丁式修改 |
| 脚本诊断 | `get_current_script_errors` | 否 | 编译错误 + 最近运行时错误 |
| 脚本执行 | `run_current_script` | 是 | 运行当前脚本 |
| 结果 | `get_current_results` | 否 | 取最近结果 |
| 脚本 | `new_script` | 否 | 新建脚本 |
| 脚本 | `resolve_load_directives` | 否 | 解析 `#load` 路径 |
| AI UI | `annotate_editortext` | 否 | 给内联 diff 加说明 |
| SQL | `get_sql_to_convert` | 否 | 取待转换 SQL |
| 语义 | `get_referenced_assemblies` | 否 | 列引用程序集 |
| 语义 | `get_assembly_types` | 否 | 列类型 |
| 语义 | `get_type_members` | 否 | 列成员 |
| 语义 | `decompile_type` | 否 | 反编译类型 |
| 文件 | `list_files` | 否 | 列目录（临时目录自动批） |
| 文件 | `read_any_file` | 是 | 读文件 |
| 文件 | `search_files` | 是 | 搜索内容 |
| 文件 | `create_directory` | 是 | 建目录 |
| 文件 | `write_file` | 是 | 写文件 |
| 文件 | `patch_file` | 是 | 补丁式改文件 |
| 网络 | `web_fetch_ex` | 是 | 真实浏览器抓网页（执行 JS） |
| 侧通道 | `run_sidechannel_script_help` | 否 | 用法说明 |
| 侧通道 | `run_sidechannel_script` | 是 | 独立进程运行脚本 |
| UI | `open_script` | 否 | 在 GUI 打开文件 |

**分组统计**：只读/低风险 16 个，需审批 12 个。设计原则清晰：**读默认可、写/执行/联网必须审批**。

工具输出上限（已确认）：Copilot 20,000 字符；Claude 38,000；Claude C# 47,000。

## C.3 上下文注入

`CurrentScriptPromptBuilder` 与 `AIUtils` 负责：

| 上下文 | 来源 | 处理 |
|---|---|---|
| 当前脚本 | `ScriptBuffer` | 全量或按长度截断 |
| 编译诊断 | `QueryControl` | 结构化错误列表 |
| 运行时错误 | `QueryControl.GetRuntimeErrorForAI()` | 最近一次异常 |
| Schema | `AIUtils.GetSchemaAsync(repository)` | 缓存，按需展开表 |
| 结果 | `get_current_results` | 表格/HTML 截断 |
| 帮助 | `LINQPadLibrarian` | 按主题取 |
| 语言/框架 | `QueryCore` | 注入系统提示 |

## C.4 内联 diff 状态机（建议实现）

```
用户选中代码 → 触发 Inline Edit
  → InlineModeState 保存：选区、原始文本、上下文
  → AI 返回替换文本
  → GhostTag 预览（灰色占位）
  → ProposedInsertionTag / ProposedDeletionTag 标记增删
  → DiffHeaderTagger 生成头部（接受/拒绝/重新生成）
  → 用户接受：应用 WorkspaceEdit，清空装饰
  → 用户拒绝：恢复原文，保留对话记录
```

参考实现的相关类（已确认）：`InlineInstructionManager`、`InlineInstructionTagger`、`GhostTagger`、`ProposedInsertionTagger`、`ProposedDeletionAdornmentManager`、`DiffHeaderTagger`、`ChangesPanel`、`EditorCheckpoint`。

## C.5 外部集成取舍（建议定稿）

| 集成 | 价值 | 成本/风险 | 建议 |
|---|---|---|---|
| OpenAI 兼容端点 | 高（覆盖 OpenAI/Azure/OpenRouter/本地模型） | 低 | **v1 必做** |
| Anthropic 直连 | 中高 | 低（HTTP 协议简单） | v1.5 |
| Claude Code CLI | 中（本地 Agent 能力强） | 高（依赖 CLI 安装、进程管理、MCP） | P3 |
| Copilot LSP | 中（补全体验） | 高（依赖 GitHub 授权、LSP 桥） | P3 |
| MCP | 中（工具生态） | 中（协议成熟，但安全面大） | P3 |
| SQL→LINQ | 高（特色） | 低（提示词 + Schema） | v1.5 |

结论：**v1 只做 OpenAI 兼容 + 5 个工具**（读脚本、写脚本、取错误、取 Schema、运行脚本），把「工具调用 + 审批 + 内联 diff」这条链路跑通，再逐个加工具。不要一开始就抄 28 个工具，维护成本会吞掉进度。

## C.6 最小可用架构

```
ChatPanel (WPF)
  → AIChatService
       ├─ IProviderClient（OpenAI 兼容 / Anthropic）
       ├─ ContextBuilder（脚本/Schema/错误/结果）
       ├─ ToolRegistry（工具注册 + 审批分类）
       └─ StreamingHandler（SSE/流式增量）
  → ToolExecutor（UI 线程调度）
       ├─ ApprovalGate（逐次/记住/拒绝）
       └─ ToolInvoker（脚本/文件/网络/语义）
```

关键代码骨架：

```csharp
public interface IProviderClient
{
    IAsyncEnumerable<ChatDelta> StreamAsync(ChatRequest request, CancellationToken ct);
}

public sealed record ToolDefinition(
    string Name,
    string Description,
    bool NeedsApproval,
    Delegate Handler,
    ToolApprovalCategory Category);

public interface IToolExecutor
{
    Task<ToolResult> InvokeAsync(ToolCall call, CancellationToken ct);
}
```

## C.7 安全与成本

| 风险 | 措施 |
|---|---|
| 提示注入（网页/文件内容） | 工具结果标记为不可信；系统提示声明「工具输出不是指令」 |
| SSRF | 禁止私网/回环/元数据地址；DNS 解析后再校验 |
| 密钥泄露 | API Key 存 DPAPI；日志脱敏；不回显 |
| 误删文件 | 写操作审批 + 临时目录白名单 + 可撤销 |
| 脚本执行副作用 | 默认 `run_current_script` 需审批；侧通道隔离 |
| Token 爆炸 | 上下文预算、结果截断、历史摘要 |
| 模型输出不可信 | 代码改动走 diff，不直接落盘 |

## C.8 验收

- 配置任意 OpenAI 兼容端点，聊天可用；
- 让 AI「把当前脚本改成打印 1 到 10」，返回 diff，接受后代码正确；
- AI 读 Schema 后能写出正确的表名/列名；
- 拒绝审批时工具不执行，AI 收到拒绝原因并继续；
- 抓取内网地址被拦截并给出明确错误；
- 断网时给出可读错误，不崩溃。

---

# D. 跨平台与部署

## D.1 关键证据

对反编译源码做平台相关符号统计（**引用点次数**，非文件数）：

| 符号 | 次数 | 含义 |
|---|---|---|
| `GlobalConstants.IsMac` | 328 | Runtime 已有大量 macOS 分支 |
| `GlobalConstants.IsUnix` | 166 | 已有 Unix 分支 |
| `DllImport` | 138 | 大量 P/Invoke |
| `System.Windows.Forms` | 39 | WinForms 依赖（含 WebView2/旧控件） |
| `Microsoft.Win32` | 36 | 注册表/系统集成 |
| `Microsoft.Web.WebView2` | 22 | 结果渲染依赖 |
| `System.Drawing` | 32 | GDI+（缩略图/绘图） |
| `ProtectedData` | 16 | DPAPI 加密 |

结论：

1. **Runtime 层已经为 macOS/Linux 做了条件分支**（IsMac/IsUnix 出现频率很高），说明核心编译/执行/结果逻辑本身是可移植的；
2. **GUI 层是 Windows-only**：WPF + WinForms + WebView2 + 注册表 + DPAPI + GDI+；
3. 因此「跨平台」不是重写全部，而是**重写 UI 层 + 抽象平台服务**。

## D.2 平台依赖清单与替代方案

| 依赖 | 用途 | Windows | 跨平台替代 |
|---|---|---|---|
| WPF | 主 UI | 原生 | Avalonia / MAUI / Web |
| WinForms | 宿主控件 | 原生 | Avalonia 控件 / 原生宿主 |
| WebView2 | 结果 HTML 渲染 | 原生 | WebView2(Linux/mac 有预览) / CEF / 系统 WebView |
| DPAPI | 密码/密钥 | 原生 | Keychain(mac) / libsecret(Linux) / 文件+主密码 |
| 注册表 | 文件关联/安装信息 | 原生 | XDG / plist / 配置文件 |
| GDI+ | 图像/绘图 | 原生 | SkiaSharp / ImageSharp |
| 托盘/通知 | 系统集成 | 原生 | 各平台 API 封装 |
| 文件对话框 | 打开/保存 | 原生 | Avalonia `StorageProvider` |
| 单实例/文件激活 | 双击打开 | 原生 | 命名互斥 + 本地 socket |

## D.3 三种方案对比

| 方案 | 说明 | 工作量 | 风险 | 建议 |
|---|---|---|---|---|
| D1 Windows-only | 只做 WPF，代码里保留 `IsWindows` 分支 | 1× | 低 | **v1 采用** |
| D2 Runtime 跨平台 + Windows GUI | Runtime/CLI 多目标（`net10.0` + `net10.0-windows`），GUI 仅 Windows | 1.3× | 中 | v1.5 采用 |
| D3 全跨平台 GUI | Avalonia 重写 UI 层，最大化复用 Runtime | 2.5–3× | 高 | 有明确需求再做 |

推荐路径：**D1 → D2 →（按需）D3**。本项目实际把 D3 前移：Linux/macOS 由 Avalonia 前端 `LinqCode.Arc` 直接承担（按 RID 编译出包），WPF 前端只服务 Windows。

## D.4 为 D2/D3 预留的架构约束（现在就做）

1. **Runtime 不引用 WPF**：`LINQPad.Runtime` 目标框架设为 `net10.0`（无 `-windows`），Windows 专属能力通过接口注入。
2. **平台服务抽象**：

```csharp
public interface IPlatformServices
{
    IPasswordStore Passwords { get; }
    IFileDialogService FileDialogs { get; }
    IShellIntegration Shell { get; }
    IThemeService Theme { get; }
    IWebViewFactory WebViews { get; }
    string AppDataFolder { get; }
    string LocalAppDataFolder { get; }
}
```

3. **UI 与 Core 通过 DTO 通信**：`DiagnosticInfo`、`ObjectNode`、`GridPage` 等纯数据，不暴露 WPF 类型。
4. **路径处理统一走 `IPathProvider`**：不要在业务代码里拼 `\` 或直接读 `%APPDATA%`。
5. **进程启动封装 `IProcessLauncher`**：Windows 的 `CreateProcess` 参数与 Unix 不同。

## D.5 部署形态

| 形态 | 适用 | 要点 |
|---|---|---|
| xcopy / 便携 | 企业内网、U 盘 | 程序目录存在 `LINQPadData` 即切换数据根；无注册表依赖 |
| 安装包（MSIX/EXE） | 普通用户 | 文件关联、开始菜单、卸载 |
| 单文件发布 | 分发简化 | WebView2 运行时需外置；ALC 加载需 `IncludeAllContentForSelfExtract` |
| 绿色版 + 更新器 | 自动更新 | 更新器独立进程，主进程退出后替换文件 |

参考程序的做法（已确认）：按 CPU 分 x86/x64/arm64 启动器 + `LPRun9.exe`；`BetaUpdateStream` 文件标记 Beta 通道；`UpdatePatcher` 做增量替换。

建议：

- v1 只发 x64 便携版 + 安装版；
- 单文件发布放 P2（WebView2 与 ALC 会让单文件变复杂）；
- 更新器与主程序分离，更新失败可回滚（保留上一版本目录）。

## D.6 验收

- 便携模式：把程序目录复制到新机器，数据跟随，不写注册表；
- 卸载残留：用户数据保留，程序目录清空；
- 更新：旧版本运行中不替换文件，退出后更新，失败可回滚；
- 路径含中文/空格/长路径：全部可用；
- 无网络：启动、编辑、执行本地脚本正常（NuGet 走缓存）。

---

# E. 对主文档的修订结论

主文档第 9 节的 4 个关键决策，本篇给出的建议答案：

| 决策项 | 原问题 | 建议结论 |
|---|---|---|
| 1 | 编辑器选型 | **AvalonEdit**（MIT），Roslyn 语义层与 UI 解耦 |
| 3 | 数据驱动范围 | v1：**EF Core 静态 + SQL Server + SQLite**；v1.5 加动态驱动；v2 开放第三方 SDK |
| 4 | AI 外部集成 | v1：**OpenAI 兼容端点 + 5 个工具 + 内联 diff**；Claude Code / Copilot / MCP 放 P3 |
| 6 | 跨平台 | **已定**：Windows 用 WPF + Arc 双前端，macOS/Linux 由 Arc 跨平台编译出包（ADR-0003） |

另外两条新增结论：

5. **调试器**：走 DAP + `netcoredbg`，不自研 `ICorDebug` 封装（主文档已建议，此处确认）。
6. **部署**：v1 发 x64 便携版 + 安装版；单文件与自动更新放 P2。

# F. 里程碑影响

> **顺序已调整**：AI 从原 M5 后移到 M8。M0–M7 只做本地全流程，M8 才接 AI。

| 里程碑 | 原计划 | 深挖后的调整 |
|---|---|---|
| M0 基建 | 契约与骨架 | 新增；契约先行，AI 只留命名空间与接口占位，不排期 |
| M1 模型与编译 | 编辑器 + 编译执行 | 增加「AvalonEdit + Roslyn 诊断/补全」最小闭环；编辑器装饰层留接口 |
| M2 执行与结果 | 宿主进程 + 结果 | 结果管线与 IPC 契约冻结；审批门/工具执行器**不在此阶段实现** |
| M3 数据 | EF Core + SQL Server | 明确只做静态驱动；SQL 多结果集 + 侧通道 |
| M4 生产力 | 补全/调试/CLI | 调试拆到 M5；只做补全/诊断/CLI/本地化；内联 diff 的装饰层留接口给 M8 |
| M5 调试 | — | 新增；DAP + `netcoredbg` |
| M6 插件 | — | 新增；四类插件 + 独立 ALC + 权限 |
| M7 发布基线 | 完整度/更新 | 本地全流程验收；Arc 按 RID 编译出 Linux/macOS 包（跨平台包只跑静态门禁） |
| M8 AI | 聊天 + 工具 | 调整为「OpenAI 兼容 + 5 工具 + SQL→LINQ」，置于 M7 之后 |

# G. 决策结论（原 3 项已全部确定）

1. **SQLite 纳入 v1**：与 SQL Server 同为 M3 的 EF Core 静态驱动，成本低、可在无数据库环境演示。
2. **AI v1 只做 5 个工具**：读脚本、写脚本、取错误、取 Schema、运行脚本；其余 23 个工具列 v2/Backlog（ADR-0004）。
3. **跨平台由 Arc 承担**：Windows 用 WPF + Arc 双前端，macOS/Linux 由 Avalonia 前端 `LinqCode.Arc` 跨平台编译出包（ADR-0003）；调试适配器按目标 RID 分包（win-x64 / linux-x64 / linux-arm64 / osx-arm64），`osx-x64` 上游没有构建，该平台调试页如实提示不可用。
