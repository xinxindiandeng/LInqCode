# 参考LinqPad开发架构文档

> 版本：v0.3（决策项收敛为 ADR；路线图 M0–M8，AI 固定 M8）
> 探测对象：`demo/LINQPad9-Beta`（LINQPad 9.12.4 Beta 汉化版，无源码）
> 探测日期：2026-11-11
> 文档目的：把参考程序拆解为「模块 → 具体功能 → 关键类型 → 复刻要点」，作为后续开发排期与验收的基线。
> 深挖续篇：[LINQCode-四个子系统深挖.md](LINQCode-四个子系统深挖.md)（编辑器、数据驱动与 SQL、AI、跨平台与部署）
> 实施规范：[LINQCode-编程与架构规范.md](LINQCode-编程与架构规范.md)（编程规范、架构规范、编程范式、评审门禁）
> 架构增强：[LINQCode-架构增强设计.md](LINQCode-架构增强设计.md)（插件体系、异常稳定性、多语言、跨平台依赖）
> 项目与验收：[LINQCode-阶段功能与验收标准.md](LINQCode-阶段功能与验收标准.md)（解决方案 → 项目 → 模块 → 方法，含阶段门禁）
> 插件规范：[LINQCode-插件规范.md](LINQCode-插件规范.md)（接口定义、清单格式、加载/卸载机制、错误码）
> 阶段提示词：[LINQCode-阶段实施提示词.md](LINQCode-阶段实施提示词.md)（每阶段可复制的提示词、重点、可忽略项、联动项）
> 文件格式：[LINQCode-文件格式与配置规范.md](LINQCode-文件格式与配置规范.md)（`.linq`、settings、连接仓库、恢复快照）
> 依赖合规：[LINQCode-依赖与许可证台账.md](LINQCode-依赖与许可证台账.md)（许可证、版本锁定、SBOM/NOTICE）
> 安全与隐私：[LINQCode-安全与隐私规范.md](LINQCode-安全与隐私规范.md)（密钥、脱敏、出网、AI 写入）
> 发布与运维：[LINQCode-发布与运维手册.md](LINQCode-发布与运维手册.md)（安装、更新、回滚、故障处置）

---

## 0. 阅读前必看

### 0.1 探测方法与证据强度

| 证据来源 | 内容 | 强度 |
|---|---|---|
| `LINQPad.GUI.dll` 反编译 | 686 个文件，约 2,583 个有效类型 / 135,941 行 | A（可直接读到实现） |
| `LINQPad.Runtime.dll` 反编译 | 871 个文件，约 2,225 个有效类型 / 92,714 行 | A |
| `dict.json` | 726 条中文翻译，按菜单分组 | A（功能命名的最全清单） |
| 资源清单 / 示例包 / 帮助脚本 | 语法定义、样例 `.linq`、CLI 用法 | A |
| 内嵌 `.bin` 程序集 | ScriptHost、Debugger、Drivers.*、SqlParser、Copilot 等 | C（加密打包，**不做破解**，仅从调用点推断契约） |

标记约定：

- **已确认**：有类名/方法名/字段名直接证据。
- **推断**：由调用点、字符串、命名空间推断，未读到内部实现。
- **待定**：无法从编译产物确认，需要产品决策。

### 0.2 重要合规前提

参考程序是商业软件。本复刻只做「行为与架构的独立实现」，不复用其二进制、不破解其加密程序集、不复制其受版权保护的资源（图标、帮助正文、示例文本）。UI 文案、图标、示例内容需自行产出。授权/订阅校验必须自研，不沿用其保护机制。

---

## 1. 产品定位与形态

LINQPad 本质是「**多语言脚本 IDE + 即时数据查询工作台**」，不是通用 IDE。它的差异化在于：

1. 打开即写、按 F5 出结果，无项目文件、无编译等待感；
2. 结果不是控制台文本，而是可展开的对象图 / 表格 / 图表 / 图片 / HTML；
3. 内置数据库连接与 Schema 浏览器，LINQ / SQL / EF Core 直接可用；
4. 一个脚本文件（`.linq`）自带运行所需的全部元数据（引用、NuGet、连接、命名空间）。

复刻的形态建议保持一致：

- **桌面端**：Windows，WPF 为主，WinForms 仅用于必须的宿主控件（WebView2、旧版网格）。
- **运行时**：.NET 10。
- **语言**：C#（主）、VB、F#、SQL；表达式 / 语句 / 程序三种 C# 形态。
- **进程模型**：GUI 与脚本执行分离，脚本在独立宿主进程运行，GUI 不因脚本崩溃而退出。

---

## 2. 总体架构

### 2.1 分层拓扑

```
┌──────────────────────────────────────────────────────────────┐
│ 启动层  LINQPad.exe / LPRun.exe（按 CPU 架构分 x86/x64/arm64）│
│  - 选择 .NET 运行时、配置 AssemblyLoadContext、转发参数        │
└───────────────────────────┬──────────────────────────────────┘
                            │
┌───────────────────────────▼──────────────────────────────────┐
│ 表现层  GUI（WPF）                                            │
│  MainForm / 菜单命令 / Schema Explorer / 查询标签 / 编辑器     │
│  结果面板 / 网格 / 调试器 UI / AI 侧栏 / 设置对话框            │
└───────────────────────────┬──────────────────────────────────┘
                            │ 进程内调用（GUI 侧 Host）
┌───────────────────────────▼──────────────────────────────────┐
│ 应用服务层  Runtime                                          │
│  QueryCore / RunnableQuery / 编译 / 会话 / 结果写入 / 驱动 SDK │
│  NuGet / 设置 / 仓储 / AI Provider / SQL 解析                  │
└───────────────────────────┬──────────────────────────────────┘
                            │ FastChannel（共享内存 + 自定义 RPC）
┌───────────────────────────▼──────────────────────────────────┐
│ 脚本宿主进程  ScriptHost                                      │
│  加载用户程序集、执行查询、写结果、维护网格服务、调试目标      │
└──────────────────────────────────────────────────────────────┘
```

### 2.2 程序集职责

| 程序集 | 规模 | 职责 | 复刻归属 |
|---|---|---|---|
| `LINQPad.exe`（启动器） | 小 | 运行时选择、ALC 配置、加载 GUI、启动 UI | 启动层 |
| `LINQPad.GUI.dll` | 15.6 MB | 全部 WPF UI、编辑器、对话框、命令、AI 侧栏、调试 UI | 表现层 |
| `LINQPad.Runtime.dll` | 41.7 MB | 查询模型、编译、执行、结果格式化、驱动 SDK、设置、CLI、AI 客户端 | 应用服务层 |
| `LINQPad.ScriptHost`（内嵌加密） | — | 子进程入口，承载用户脚本 | 宿主层 |
| `LINQPad.ScriptHost.XPF` | — | WPF 脚本的 STA 宿主 | 宿主层 |
| `LINQPad.Debugger`（内嵌，ClrDebug） | — | 托管调试器引擎 | 调试模块 |
| `LINQPad.Drivers.LinqToSql` | — | LINQ to SQL 动态驱动 | 数据驱动 |
| `LINQPad.Drivers.EFCore` | — | EF Core 静态/动态驱动 | 数据驱动 |
| `LINQPad.SqlParser(.Generated)` | — | SQL 解析（T-SQL 方言） | SQL 模块 |
| `LINQPad.Copilot` | — | Copilot 原生运行时桥接 | AI 模块 |
| `LINQPad.Patcher` | — | 增量更新 | 部署模块 |

### 2.3 启动链路（已确认）

```
LINQPad.exe
  → 选择匹配当前 CPU 的运行时
  → 创建 AssemblyLoadContext（隔离 GUI 与 Runtime）
  → 加载 LINQPad.Runtime.dll
  → 加载 LINQPad.GUI.dll
  → （汉化版）注入 dict.json 翻译，覆盖 370/392 条命令
  → LINQPad.UI.UILoader.Main(args)
  → UIProgram.Start(args)
  → MainForm.Show()
```

> 复刻时不必做「启动器 + 加密注入」这一套。直接一个 `Program.Main` + WPF `Application` 即可；但**保留 ALC 隔离**有价值：用户脚本引用的程序集版本与 IDE 自身依赖可能冲突。

### 2.4 进程与通信模型（已确认）

- GUI 侧：`ProcessServer` / `AppHost`，持有子进程句柄、预热池。
- 子进程：`ChildAppHost` + `ProcessClient`，以 `*:PS` 参数启动。
- 通道：`FastChannel`，消息类型为 `Activation / Deactivation / MethodCall / ReturnValue / ReturnException / ProcessDied / CustomMessage`，内部维护代理表与待回复表。
- 双工契约：`IServer`（GUI → 宿主）与 `IClient`（宿主 → GUI）。
- 进程隔离开关：`AppHost.UseProcessIsolation`；GUI 为 `true`，命令行（LPRun）为 `false`。

`IServer` 关键成员（已确认）：

| 成员 | 作用 |
|---|---|
| `Initialize` | 初始化宿主、下发查询与编译产物 |
| `ExecuteSqlQuery` | 执行 SQL 查询 |
| `ExecuteClrQuery` | 执行已编译的 CLR 查询 |
| `SoftCancel` / `HardCancel` | 协作式取消 / 强杀 |
| `RunSideChannelSqlQuery` | 侧通道 SQL（不打断主查询） |

`IClient` 关键回调（已确认）：

| 成员 | 作用 |
|---|---|
| `OnExecutionStarting` | 执行开始，GUI 切换状态 |
| `OnResultsReceived` | 结果块到达 |
| `OnQueryStatusChanged` | 状态栏/进度 |
| `OnGridServerCreated` | 网格服务就绪，返回 `Proxy<IGridServer>` |
| `OnReadLineRequested` | 脚本调用 `ReadLine()`，GUI 弹输入 |

> 复刻建议：不要自研序列化协议。优先用 `System.IO.Pipes` + `MessagePack`/`protobuf-net`，或直接 `StreamJsonRpc`（VS 同款）。`FastChannel` 的性能优化点（共享内存、对象池）在 v1 可选。

---

## 3. 模块清单总览

| ID | 模块 | 参考位置 | 复刻优先级 |
|---|---|---|---|
| M01 | 应用外壳与窗口框架 | `UI/MainForm.cs`、`GuiWindow.cs` | P0 |
| M02 | 命令系统 / 菜单 / 快捷键 | `UI/Commands`、`dict.json` | P0 |
| M03 | 三棵树（Schema / My Scripts / Samples） | `SchemaTree`、`MyQueries`、`SampleQueries` | P0 |
| M04 | 查询文档模型与 `.linq` 格式 | `QueryCore`、`RunnableQuery` | P0 |
| M05 | 编辑器 | `QueryEditor`、`Lexers`、`Vi`、`EditorTagging` | P0 |
| M06 | 语言服务（Roslyn） | `LanguageServices`、`RoslynQuoter` | P0 |
| M07 | 编译与执行引擎 | `QueryCompiler`、`Client`、`Server` | P0 |
| M08 | 进程隔离与 IPC | `ExecutionModel/*` | P0 |
| M09 | 结果呈现与 Dump | `ObjectGraph`、`IO`、`ResultsWebBrowser2` | P0 |
| M10 | 数据网格 | `RemoteGrid`、`GridServer` | P1 |
| M11 | 数据上下文驱动 SDK | `Extensibility/DataContext` | P1 |
| M12 | 连接仓库 / Schema / 密码 / 安全 | `Schema`、`Security`、`Dialogs` | P1 |
| M13 | SQL 支持 | `SqlParser`、`SqlQueryRunner` | P1 |
| M14 | 调试器 | `UI/Debugger`、`Debugging` | P2 |
| M15 | AI 子系统 | `AI`、`UI/AI` | P2 |
| M16 | NuGet 与引用 | `NuGetInterop`、`NuGetUI` | P1 |
| M17 | 帮助 / 示例 / 文档库 | `LINQPadResearchTools`、Samples | P2 |
| M18 | 设置系统 | `Settings`、`OptionsPanel*` | P1 |
| M19 | 命令行 LPRun | `Cmd/ArgParser`、`CmdLineAppHost` | P1 |
| M20 | 扩展性与插件 | `Extensibility` | P2 |
| M21 | 更新 / 授权 / 部署 | `UpdatePatcher`、`RegisterWindow` | P2 |
| M22 | 诊断与日志 | `Log`、`ProcessMonitorWindow` | P2 |
| M23 | 辅助能力 | `Spreadsheet`、`Drawing`、`Uncapsulator`、`SumTypes` | P3 |

---

## 4. 模块详细设计

### M01 应用外壳与窗口框架

**职责**：承载所有 UI，管理窗口生命周期、布局持久化、单实例、DPI、主题。

**参考实现（已确认）**

- `MainForm : GuiWindow : WindowEx`，WPF 窗口，WPF + WinForms 混排。
- 主布局 `grdMaster` 由 5 层组成：
  1. `panTopBackground`（高 25px）+ `panMainBackground`：顶部背景条；
  2. `panContent`：`btnShowExplorer`（左）+ `splitMain`；
  3. `infoPanelBorder`：信息面板（阴影浮层）；
  4. `splash`：启动画面；
  5. `dialogHost`：模态对话框宿主（`ContentPresenter` + 阴影，居中）。
- `splitMain : MainSplitContainer`
  - `Panel1 = panLeft`：`splitTrees : SchemaQueriesSplitter`
    - `TopPanel = schemaTree : SchemaTree`
    - `BottomPanel = tcQueryTrees : MyQueriesSamplesTabControl`
      - Tab「My Scripts」→ `MyQueries`
      - Tab「Samples」→ `SampleQueries`
      - 顶部工具行：Collapse to Roots / Collapse to 1 Folder Level / Add/Manage Folders... / Open Folder / Navigate-Search
  - `Panel2 = panQueries`：`panFrameworkUpdates` + `panAppMessage` + `lblPasswordContext` + `tcQueries : QueryTabControl`
  - 初始比例：400px : 300(star)

**功能清单**

| 功能 | 说明 | 优先级 |
|---|---|---|
| 主窗口 | 标题显示当前脚本名、连接名、修改标记 | P0 |
| 左侧树区 | Schema / My Scripts / Samples 三段可折叠 | P0 |
| 隐藏/显示 Explorer | `ToggleExplorerVisibility`，右侧浮动按钮 | P1 |
| 查询标签区 | 多标签、拖拽重排、关闭、右键菜单 | P0 |
| 信息面板 | 右下角浮层显示进度、警告、更新提示 | P1 |
| 启动画面 | 首次加载占位 | P2 |
| 模态宿主 | 统一对话框容器，避免多窗口抢焦点 | P1 |
| 布局持久化 | 窗口位置/大小/分隔条/树宽度写入 `WindowLayoutOptions` | P1 |
| 单实例与文件关联 | 双击 `.linq` 交给已运行实例打开 | P1 |
| DPI / 主题 | 浅色/深色、系统主题跟随、Per-Monitor DPI | P2 |
| 多显示器 | 副屏打开、窗口位置修正 | P2 |

**复刻要点**

- WPF 原生即可，不必复刻 `WindowEx` 的自绘边框；用 `WindowChrome` 做无边框 + 阴影。
- 三棵树的分隔条建议用 `GridSplitter` + 可折叠 `Grid` 列，别自研 `SchemaQueriesSplitter`。
- 对话框宿主可用 `AdornerLayer` 或 `ContentControl + 半透明遮罩`，比多 `Window` 简单。
- 布局持久化直接序列化一个 `record` 到 JSON，不要上 `Settings` 框架。

---

### M02 命令系统 / 菜单 / 快捷键

**职责**：所有用户动作的唯一入口，支持菜单、工具栏、快捷键、右键菜单、命令面板统一分发。

**参考实现（已确认）**

- 392 条命令，`dict.json` 覆盖 370 条翻译。
- 菜单分组（来自 `dict.json` 与 `AllCommands`）：
  - 顶栏：File / Edit / Navigate / AI / Refactor & Outline / Bookmarks / Multi-Cursor / Lines & Formatting / View / Run / Script Tools / Debug / Tools / Help
  - 连接与数据：Connections / Schema / Data Context
  - 设置弹窗：General / Editor / Execution / Results / Queries / Folders / Keyboard / NuGet / Debugger / Connection Security / Web Proxy / Vi / Data Formatting
- 命令 ID 通过 `AllCommands.Xxx` 常量引用，`KeyboardExtensions.GetGestureString(AllCommands.X)` 生成提示。
- 快捷键可自定义（`AddKeyBindingWindow`、`OptionsPanelKeyboard`）。

**功能清单（按菜单）**

| 菜单 | 具体命令 |
|---|---|
| File | New Script、New Query、Open、Open Recent、Save、Save As、Save All、Close、Close All、Export、Share、Print、Exit |
| Edit | Undo/Redo、Cut/Copy/Paste、Delete、Duplicate Line、Comment/Uncomment、Indent/Outdent、Complete Word、Surround With、Convert to LINQ |
| Navigate | Go to Line、Navigate to Script、Navigate Back/Forward、Go to Definition、Find References、Next/Prev Member、Next/Prev Error |
| AI | Open AI Chat、Inline Edit、Explain、Fix、Generate、SQL→LINQ、Model Selector、New Conversation |
| Refactor & Outline | Rename、Extract Method、Change Signature、Organize Usings、Format Document、Outline 折叠/展开 |
| Bookmarks | Toggle Bookmark、Next/Prev Bookmark、Clear Bookmarks |
| Multi-Cursor | Add Caret Above/Below、Select Next Occurrence、Select All Occurrences、Column Selection |
| Lines & Formatting | Sort Lines、Trim Trailing Whitespace、Convert Tabs/Spaces、To Upper/Lower、Join/Split Lines |
| View | Explorer、Results Pane、Output、Status Bar、Zoom、Full Screen、Theme |
| Run | Run、Run Without Debugger、Stop、Cancel、Run Selection、Run to Cursor、Benchmark、Compile Only |
| Script Tools | Properties、References、NuGet、Connection、Password、Query Kind、Language、Framework Version、Command Line Args |
| Debug | Start Debugging、Attach、Breakpoints、Step Over/Into/Out、Continue、Pause、Threads、Call Stack、Watch、Locals、Exception Settings |
| Tools | Options、Extensions、Driver Manager、Process Monitor、Import/Export Settings、Snippets |
| Help | Help、Samples、What's New、Check for Updates、About、Report Bug、License |

**复刻要点**

- 用 MVVM 的 `ICommand` + `RoutedCommand` 都可以，但**必须集中注册**：一个 `CommandRegistry`（ID → 执行体 + 快捷键 + 可见性条件 + 显示名）。不要在每个控件里散写 `Click +=`。
- 显示名走资源文件（`.resx`），便于后续本地化；参考程序用注入字典做汉化，我们原生做 `zh-CN` 资源即可。
- 快捷键用 `InputBinding` + 可配置映射表，冲突检测在设置面板里做。

---

### M03 三棵树

**职责**：左侧导航。Schema 树浏览数据库；My Scripts 浏览脚本文件夹；Samples 浏览内置示例。

**参考实现（已确认）**

- `SchemaTree`：连接 → 数据库 → 表/视图/存储过程/表函数/标量函数/关系，节点类型来自 `ExplorerItem`（`ExplorerItemKind`）。
- `MyQueries`：多根文件夹、折叠按钮、`NavigateToQuery()`、`SetMyScriptsFolder`、`OpenMyScriptsFolder`。
- `SampleQueries`：内置示例包（zip 解压到 `Samples` 目录）。
- 三者共享 `SchemaQueriesSplitter` 布局。

**功能清单**

| 功能 | 说明 |
|---|---|
| 连接树 | 按分组展示连接；右键：连接、编辑、重命名、删除、刷新、复制连接字符串 |
| Schema 懒加载 | 展开节点时才取子节点，避免大库卡顿 |
| 节点拖拽 | 拖表名到编辑器生成查询片段 |
| 搜索过滤 | 树内增量搜索 |
| 脚本树 | 文件夹/脚本层级、重命名、删除、在资源管理器打开、新建脚本 |
| 示例树 | 分类、搜索、双击打开、示例说明 |
| 上下文菜单 | 与命令系统共用 |
| 记忆展开状态 | 重启后恢复 |

**复刻要点**

- 树节点模型统一抽象成 `ITreeNode { Name, Kind, Children, Commands }`，三棵树共用一个 `VirtualizingTreeView`，不要写三套。
- Schema 懒加载必须做；一次拉全库在 SQL Server 上会秒级卡死。
- `ExplorerItem` 是驱动 SDK 的公开契约，直接沿用其字段设计即可（见 M11）。

---

### M04 查询文档模型与 `.linq` 格式

**职责**：一个脚本 = 代码 + 元数据（语言、类型、连接、引用、NuGet、命名空间、运行时版本）。

**参考实现（已确认）**

- `QueryCore`：字段包含 `QueryKind`、`Repository`、`ToDataGrids`、`AdditionalReferences`、`NuGetReferences`、`AdditionalNamespaces`、`RemoveNamespaces`、`AppConfig`、`IncludeL2S`、`IncludeAspNet`、`RuntimeVersion`、`CommandLineArgs`。
- `GetXmlHeader()` 生成 `.linq` 文件头。
- `RunnableQuery : QueryCore`：附加 `Client`、`QuerySession`、调试状态、断点集合。
- `.linq` 结构：XML 头 + 空行 + 代码正文。

**文件格式（已确认）**

```xml
<Query Kind="Program">
  <Reference>System.Xml</Reference>
  <NuGet>Newtonsoft.Json@13.0.3</NuGet>
  <Connection>MyDb</Connection>
  <Namespace>System.Text</Namespace>
  <RemoveNamespace>System.IO</RemoveNamespace>
  <AppConfig>app.config</AppConfig>
  <IncludeLinqToSql>true</IncludeLinqToSql>
  <IncludeAspNet>true</IncludeAspNet>
  <RuntimeVersion>9.12.4</RuntimeVersion>
  <CommandLineArgs>-x 1</CommandLineArgs>
</Query>

void Main() { ... }
```

**QueryKind 取值（已确认/推断）**

- `Expression`（表达式，直接返回值）
- `Statements`（语句，可调用 `Dump()`）
- `Program`（完整程序，含 `Main`）
- `SQL`（纯 SQL）
- `C# Expression` / `C# Statements` / `C# Program` / `VB Expression` / `F# Program` 等语言细分（推断自 `ScriptLanguage` 枚举与样例）

**功能清单**

| 功能 | 说明 |
|---|---|
| 新建查询 | 选择语言 + 类型 + 连接 |
| 打开/保存 | 保留 XML 头；纯文本编辑不破坏头 |
| 修改查询属性 | `QueryPropsWindow`：语言、类型、连接、引用、命名空间、AppConfig |
| 另存为模板 | 保存当前元数据组合 |
| 未保存提示 | `SaveChanges` 对话框 |
| 编码与换行 | 保留原文件编码/BOM/CRLF |
| 最近文件 | 最近脚本列表 |
| 只读保护 | 来自网络路径/版本控制时提示 |

**复刻要点**

- 不要用 XML 序列化整个对象（会引入大量可选字段噪音）。手写 `GetXmlHeader()` / `ParseHeader()`，只写非默认值，保持文件可读、diff 友好。
- 头解析要容错：未知元素忽略但保留，避免新版本文件被旧版本破坏。
- 文件读写必须保留 BOM 与换行风格，否则用户 diff 会炸。

---

### M05 编辑器

**职责**：代码编辑、语法高亮、补全、诊断、折叠、多光标、Vi 模式、内联 AI diff。

**参考实现（已确认）**

- `QueryEditor : CustomSyntaxEditor : SyntaxEditor`（Actipro）。
- 语法定义：`.langdef` XML（Actipro 1.0 schema），含分类样式、Lexer 状态机、正则 Token；C#/VB/F#/SQL 各一份。
- `EditorTagging`：诊断波浪线、灯泡、断点、当前执行行、内联 AI diff、搜索结果高亮。
- Roslyn 语言服务接入：补全、QuickInfo、Rename、代码修复。
- `FormatCode()`、`RenameSymbol()`、`SetQuickInfoSession()`、`UpdateDiagnostics()`。
- Vi 模式：`UI/Vi` 目录 + `OptionsPanelVi`。

**功能清单**

| 功能 | 优先级 |
|---|---|
| 语法高亮（C#/VB/F#/SQL/XML/JSON） | P0 |
| 行号、当前行高亮、缩进参考线 | P0 |
| 括号匹配、自动闭合、智能缩进 | P0 |
| 代码折叠（区域/方法/注释） | P1 |
| 补全（Roslyn Completion） | P0 |
| 签名帮助、QuickInfo | P1 |
| 诊断波浪线 + 错误列表 | P0 |
| 灯泡 / 代码修复 | P2 |
| 重命名符号 | P2 |
| 查找/替换、正则、全文件/全脚本搜索 | P0 |
| 多光标 / 列选择 | P2 |
| Vi 模式 | P3 |
| 内联 AI diff（接受/拒绝） | P2 |
| 断点边栏、执行行标记 | P1 |
| 大纲（成员列表） | P1 |
| 书签 | P2 |
| 缩放、字体、Tab 宽度 | P1 |
| 大文件保护（>5MB 关闭高亮） | P2 |

**复刻要点（重要决策点）**

- Actipro `SyntaxEditor` 是**商业控件**，复刻不能直接买来当护城河，也不应复制其 `.langdef` 资源。
- 推荐替代：
  1. **AvalonEdit**（MIT，成熟，补全/折叠/高亮齐全，Roslyn 集成案例多）；
  2. **Roslyn + Monaco（WebView2）**（补全体验最好，但跨 WebView 通信成本高，断点/多光标难做）；
  3. 自研 `TextBox` 虚拟化（不推荐，工作量巨大）。
- 建议 v1 用 AvalonEdit，语法高亮用 `.xshd` 自定义（不是 `.langdef`），Roslyn 只做语义层。
- 行内 AI diff 用 AvalonEdit 的 `BackgroundGeometryBuilder` 自绘，别引入第二套编辑器。

---

### M06 语言服务（Roslyn）

**职责**：把 Roslyn 的语义能力包装成编辑器可消费的服务。

**参考实现（已确认/推断）**

- `LanguageServices` 命名空间；`QueryCompiler` 内部持有 Roslyn `Compilation`。
- 诊断、补全、QuickInfo、Rename、CodeFix、格式化、Go to Definition、Find References。
- `RoslynQuoter` 目录：把表达式转成 Roslyn API 调用代码（LINQPad 特色功能）。
- `AutoFixer`：编译失败时自动补引用/命名空间。

**功能清单**

| 功能 | 说明 |
|---|---|
| 诊断 | 实时语法 + 语义诊断，映射到编辑器波浪线 |
| 补全 | 基于 `CompletionService`，含关键字/符号/片段 |
| 签名帮助 | 参数提示 |
| QuickInfo | 悬停显示类型/文档 |
| Go to Definition | 跳转到源码或反编译视图 |
| Find References | 查找引用 |
| Rename | 解决方案内重命名 |
| Code Fix | 灯泡建议 |
| Format | 文档/选区格式化 |
| AutoFix | 缺 using/引用时自动修复 |
| Roslyn Quoter | 选中表达式 → 生成 `SyntaxFactory` 代码 |

**复刻要点**

- 直接引用 `Microsoft.CodeAnalysis.CSharp.Workspaces`，不要自己写解析器。
- 补全必须做防抖（150–250ms）+ 取消令牌，否则大文件会卡。
- `AutoFixer` 是体验分水岭：编译错误里出现「未找到类型 X」时，自动在所有已引用程序集里搜同名类型并补 using。建议 v1 就做。

---

### M07 编译与执行引擎

**职责**：把脚本编译成程序集并执行，管理会话、取消、缓存。

**参考实现（已确认）**

执行链路：

```
QueryControl.Run(...)
  → RunnableQuery.Run()
  → Client.StartAsync()
      ├─ SQL  → RunSqlQueryAsync()
      └─ CLR  → RunClrQueryAsync()
  → QueryCompiler（Roslyn 解析/编译）
  → QuerySession.Create(query)
      ├─ ProcessQuerySession（隔离）
      └─ LocalQuerySession（进程内）
  → Server.ExecuteClrQuery(...)
  → ClrQueryRunner（反射调用 Main / 表达式求值）
  → 结果写回 ResultsWriter
```

`QueryControl.Run` 参数（已确认）：

```csharp
Run(bool compileOnly, bool step, LineColumn runToCursor, bool noDebugger,
    string alternateEntryPoint, bool forceExecuteSelection, bool benchmark)
```

**功能清单**

| 功能 | 说明 |
|---|---|
| 编译 | Roslyn 编译到内存/临时 DLL，输出 `LINQPadQuery.dll` |
| 编译缓存 | 按源码+引用+选项哈希缓存，命中直接执行 |
| 自动补引用 | `AutoFixer` |
| 执行 | 表达式求值 / 调用 `Main` / 顶层语句 |
| 取消 | `SoftCancel`（协作）→ `HardCancel`（强杀进程） |
| 超时 | 可配置执行超时 |
| 基准测试 | `benchmark` 模式，多次运行统计 |
| 仅编译 | `compileOnly` |
| 执行选区 | `forceExecuteSelection` |
| 运行到光标 | `runToCursor` |
| 备用入口点 | `alternateEntryPoint` |
| 结果流式输出 | 执行中 `Dump()` 实时到达 GUI |
| 异常展示 | 格式化异常 + 堆栈 + 内部异常展开 |
| 退出码/耗时 | 状态栏显示 |

**复刻要点**

- 编译产物放临时目录，文件名带哈希；不要每次覆盖同名 DLL（会被占用）。
- 取消策略：先 `CancellationToken`，1–2 秒未停再 `Process.Kill`。脚本里死循环是常态。
- 缓存键要包含：源码、语言、QueryKind、引用集合、NuGet 版本、运行时版本、编译选项。少一项就会出现「改了没生效」的鬼故事。

---

### M08 进程隔离与 IPC

**职责**：让用户脚本崩溃/死循环/改环境变量不影响 IDE。

**参考实现（已确认）**

- `AppHost` 抽象，派生出 `GuiAppHost`、`CmdLineAppHost`、`AutomatedAppHost`、`ChildAppHost`、`UnknownAppHost`。
- `ProcessServer` / `ProcessClient` 负责子进程生命周期。
- 进程预热：`RunInCachedDriverProcess`，提前拉起宿主减少首跑延迟。
- `ProcessLauncher` 缓存进程；宿主退出与 GUI 联动。
- 通道：`FastChannel`（共享内存 + 管道），自定义 `FastSerializer`。

**功能清单**

| 功能 | 说明 |
|---|---|
| 子进程启动 | 传入查询、引用、编译产物路径 |
| 进程池/预热 | 保留空闲宿主，降低冷启动 |
| 心跳与崩溃检测 | `ProcessDied` 消息，GUI 提示并清理 |
| 双向 RPC | `Proxy<T>` 代理，方法调用/返回值/异常 |
| 大对象传输 | 结果对象图序列化，超出阈值走共享内存/临时文件 |
| 网格服务代理 | `Proxy<IGridServer>` |
| 取消与强杀 | 软取消 + 进程终止 |
| 调试模式 | 宿主以调试目标启动 |
| 隔离开关 | GUI 默认开，CLI 默认关 |

**复刻要点**

- 建议 `StreamJsonRpc` + `NamedPipeServerStream`，成熟且支持双向、取消、异常传播。
- 结果对象不要跨进程传原始对象图（不可序列化）。参考程序的做法是**在宿主侧格式化成 `ObjectNode` 树再传**，这个设计必须沿用。
- 宿主进程要设独立的工作目录与环境变量副本；用户脚本改 `Environment.CurrentDirectory` 不能影响 GUI。
- 预热进程在空闲 60s 后回收，避免常驻内存。

---

### M09 结果呈现与 Dump

**职责**：把任意 .NET 对象变成可读、可展开、可交互的结果。

**参考实现（已确认）**

- `Extensions.Dump<T>(...)` 重载 + `DumpCore` + `DumpTell`。
- `DumpContainer`：`Content`、`ContentChanged/Appended`、`Style`、`UpdateContent`（支持执行中更新）。
- `ObjectGraph` 节点：`ObjectNode`、`ListNode`、`MemberNode`、`DataReaderNode`、`JsonObjectNode`、`XmlObjectNode`、`DifNode`、`RawHtml`、`ImageRef`、`PivotWrapper`。
- 格式化：`HHtmlFormatter.Format(ObjectNode node, bool inline)`，`MaxStringLength = 1,000,000`。
- 渲染：`ResultsWebBrowser2`（WebView2）承载 HTML；`ResultsDockWindow` / `OutputToolBar` 管理面板。
- 网格：`GridServer` + `RemoteGrid`（Actipro DataGrid）。

**功能清单**

| 功能 | 说明 | 优先级 |
|---|---|---|
| `Dump()` | 任意对象输出 | P0 |
| 表格化 | `IEnumerable<T>` 自动转表格，列推断 | P0 |
| 对象展开 | 成员树、嵌套对象、集合 | P0 |
| 内联 vs 块级 | `inline` 参数控制 | P1 |
| 多结果块 | 每次 Dump 一个块，带序号/耗时 | P0 |
| `DumpContainer` | 可变结果，执行中更新 | P1 |
| HTML 原样输出 | `Util.RawHtml` / `RawHtml` 节点 | P1 |
| 图片 | `ImageRef`，路径/字节/流 | P2 |
| JSON / XML | 树形展示 + 折叠 | P1 |
| DataReader | `IDataReader` 直接表格化 | P1 |
| 对象差异 | `DifNode`（前后对比） | P3 |
| 透视 | `PivotWrapper` | P3 |
| 导出 | CSV / JSON / HTML / Excel | P1 |
| 复制 | 单元格/行/列/表格/HTML | P1 |
| 结果搜索 | 面板内查找 | P2 |
| 结果上限 | 行数/字符数上限，防爆内存 | P0 |
| 大结果虚拟化 | 只渲染可视行 | P1 |
| 异常结果 | 红色块 + 堆栈折叠 | P0 |

**复刻要点**

- 核心是**先建对象图中立层，再渲染**。直接在 `Dump` 里拼 HTML 会导致网格、导出、复制全部没法复用。
- HTML 生成要转义；`RawHtml` 是显式逃生口，必须与普通字符串区分。
- WebView2 承载结果有代价：每次 Dump 都刷新整页会闪。参考程序的做法是追加 DOM 片段。复刻可用 `postMessage` 增量插入。
- 表格列类型推断只采样前 N 行（参考程序 `MaxRowsToInferColumnType`），不要全量扫描。

---

### M10 数据网格

**职责**：大数据量结果的虚拟化展示、排序、筛选、复制、导出。

**参考实现（已确认）**

- `GridServer`：`Display`、`MaxTextLengthFastMode`、`MaxRows`、`MaxRowsToInferColumnType`。
- `IGridServer` 跨进程代理，GUI 侧 `RemoteGrid`。
- GUI 目录 `UI/RemoteGrid`。

**功能清单**

| 功能 | 说明 |
|---|---|
| 虚拟化 | 百万行不卡 |
| 列排序 | 客户端/服务端排序 |
| 列宽/列顺序 | 可调整、持久化 |
| 筛选 | 每列过滤 |
| 单元格复制 | 单值/区域 |
| 导出 CSV | 全量/选中 |
| 类型格式化 | 日期、数值、布尔、枚举、null |
| 超长文本截断 | 点击查看完整值 |
| 分组统计 | 可选 |

**复刻要点**

- v1 直接用 WPF `DataGrid` + `VirtualizingStackPanel`，数据源实现 `IList` 懒加载即可。
- 不要引入 Actipro DataGrid；`DataGrid` 在 10 万行级别足够。
- 跨进程场景下，服务端只传「当前视窗 + 少量预取」的数据页，不要整表序列化。

---

### M11 数据上下文驱动 SDK

**职责**：让第三方/内置驱动把任意数据源接入 LINQPad，提供连接、Schema、查询执行。

**参考实现（已确认）**

- `DataContextDriver`（抽象基类）关键成员：
  - 元信息：`Name`、`Author`、`GetConnectionDescription`
  - 生命周期：`InitializeContext`、`OnQueryFinishing`、`TearDownContext`
  - 展示：`GetCustomDisplayMemberProvider`、`PreprocessObjectToWrite`、`DisplayObjectInGrid`
  - 数据：`GetIDbConnection`、`ExecuteESqlQuery`、`TestConnection`
  - 编译：`ResolveReferences`
- 变体：`StaticDataContextDriver`、`DynamicDataContextDriver`
- 加载：`DCDriverLoader`（隔离加载）、`DriverProxy`、`DCDriverInfo`、`DriverDependencyInfo`
- 内置驱动名：`LINQPad.Drivers.LinqToSql.DynamicDriver`、`LINQPad.Drivers.EFCore.StaticDriver`、`LINQPad.Drivers.EFCore.DynamicDriver`
- Schema 模型：`Database` / `Table` / `View` / `StoredProc` / `TableFunction` / `ScalarFunction` / `Relationship` / `Parameter` / `Column` / `TableType` / `Trigger` / `EnumType`
- 展示模型：`ExplorerItem`、`ExplorerItemKind`、`ExplorerIcon`、`GridOptions`、`ObjectGraphInfo`

**功能清单**

| 功能 | 说明 |
|---|---|
| 驱动发现 | 扫描插件目录，读取 `DCDriverInfo` |
| 驱动隔离 | 独立 ALC，避免依赖冲突 |
| 连接创建 | 驱动自定义连接对话框（`DCDriverWindow`） |
| 连接测试 | `TestConnection` |
| Schema 获取 | 静态（预生成）或动态（运行时反射） |
| 引用解析 | 驱动告诉编译器需要哪些程序集 |
| 上下文初始化 | 每次查询创建/复用 DataContext |
| 查询收尾 | `OnQueryFinishing` 刷挂起更改、释放连接 |
| 自定义展示 | 驱动可覆盖对象在网格/HTML 中的呈现 |
| 动态 Schema | 运行时 SQL 查询生成类型（EF Core 动态驱动） |
| 网格显示 | `DisplayObjectInGrid` |

**复刻要点**

- 这是**插件契约**，一旦发布就要保持稳定。建议 v1 就把接口冻结，并写一份 SDK 文档。
- 驱动隔离用 `AssemblyLoadContext` 每驱动一个，卸载时 `Unload()`；否则升级驱动必须重启 IDE。
- 动态驱动（EF Core）的难点是「运行时生成强类型模型」：参考程序用 Roslyn 编译生成 `DbContext`。复刻可先只支持静态驱动，动态驱动放 P2。
- `ExplorerItem` 的懒加载回调要设计成 `Func<Task<IEnumerable<ExplorerItem>>>`，避免同步阻塞 UI。

---

### M12 连接仓库 / Schema / 密码 / 安全

**职责**：管理连接定义、凭据、Schema 缓存、连接安全策略。

**参考实现（已确认）**

- `Repository`：连接仓库，持久化到 `%APPDATA%\LINQPad\ConnectionsV2.xml`。
- `AppHost.FindRepository(name)`：按连接名查找，CLI `-cxname` 用。
- 连接 UI：`OrganizeConnectionsWindow`、`ConnectionGroupUI`、`LinqToSqlCxWindow`、`DCDriverWindow`、`DCDriverListControl`。
- 密码：`PasswordManager`、`GetPasswordWindow`、`UpdatePasswordWindow`、`ManagePasswordsWindow`、`OptionsPanelConnectionSecurity`。
- 云认证：Azure MSAL（推断自 `Security` 目录与连接窗口）。
- 安全门：`Security/` 命名空间，含 SSRF 防护（`SsrfGuard`、`NavigationGuard`，用于 AI 抓网页）。
- Schema 缓存：`Schema` 命名空间 + `LINQPadData` 目录。

**功能清单**

| 功能 | 说明 |
|---|---|
| 新建连接 | 选择驱动 → 填连接串 → 测试 → 保存 |
| 连接分组 | 文件夹/分组管理 |
| 重命名/删除 | 同步更新引用该连接的脚本 |
| 密码存储 | Windows DPAPI 加密，按用户隔离 |
| 密码提示 | 打开连接时按需输入 |
| 连接安全 | 禁止不安全连接、证书校验、SSRF 白名单 |
| Schema 刷新 | 手动/自动，缓存到磁盘 |
| 连接字符串编辑 | 明文/隐藏切换 |
| 导入/导出连接 | 迁移到另一台机器 |

**复刻要点**

- 连接串里的密码**绝不明文落盘**：用 `ProtectedData.Protect`（DPAPI，CurrentUser scope）。
- 连接名是 CLI 与脚本的稳定引用，重命名必须做引用更新，否则脚本静默连错库。
- Schema 缓存要带版本号（驱动版本 + 数据库版本），否则升级后会读到过期结构。

---

### M13 SQL 支持

**职责**：SQL 脚本的编辑、高亮、执行、结果网格、SQL→LINQ 转换。

**参考实现（已确认/推断）**

- `ScriptLanguage.SQL`；`SqlQueryRunner`、`SideChannelSqlRunner`、`SqlBatcher`。
- `LINQPad.SqlParser(.Generated)`：T-SQL 解析器（内嵌加密）。
- `RunSideChannelSqlQuery`：侧通道执行，不打断主查询（用于 Schema 刷新、AI 工具）。
- 结果走 `IDataReader` → `DataReaderNode` → 网格。
- `SqlToLinqAgent` + `get_sql_to_convert` 工具：AI 把 SQL 转 LINQ。

**功能清单**

| 功能 | 说明 |
|---|---|
| SQL 编辑 | 高亮、补全（表名/列名） |
| 执行 | 多语句批处理，返回多结果集 |
| 结果网格 | 每结果集一个标签/块 |
| 参数化 | `?` / `@p` 参数输入 |
| 执行计划 | 可选（数据库相关） |
| 行数限制 | 防大结果 |
| 取消 | 数据库命令取消 |
| SQL→LINQ | AI 转换，带表结构上下文 |
| 方言 | T-SQL 优先；其他方言按驱动扩展 |

**复刻要点**

- v1 不必自研 SQL 解析器：高亮用正则/轻量 lexer，补全靠驱动提供的 Schema 元数据（表/列名）。
- 多结果集用 `IDataReader.NextResult()` 循环，别只取第一个。
- 参数输入用统一 `ParametersWindow`，不要为每种数据库写一套。

---

### M14 调试器

**职责**：断点、单步、调用栈、变量、监视、线程。

**参考实现（已确认）**

- `UI/Debugger`：`DebugControl`、`StackControl`、`ThreadsControl`、`VariablesControl`、`WatchDisplayItem`、`FrameDisplayItem`、`ThreadDisplayItem`、`VariableDisplayItem`、`SubVariableCollection`、`DebugViewModel`、`DebugOptions`、`ExceptionHelper`、`UpdateOptimizer`。
- `LINQPad.Debugger`（内嵌，ClrDebug）：托管调试引擎。
- 编辑器侧：断点边栏、当前执行行标记、`runToCursor`、`step`。

**功能清单**

| 功能 | 说明 |
|---|---|
| 断点 | 行断点、条件断点、命中次数 |
| 启动调试 | 编译时生成调试符号（Portable PDB） |
| 单步 | Step Over / Into / Out |
| 运行到光标 | `runToCursor` |
| 继续/暂停/停止 | 调试控制 |
| 调用栈 | 帧列表 + 切换帧 |
| 局部变量 | 树形展开，懒加载子成员 |
| 监视 | 表达式求值 |
| 线程 | 线程列表 + 切换 |
| 异常设置 | 首次机会异常、中断条件 |
| 值修改 | 调试中改变量（可选） |
| 即时窗口 | 执行表达式（可选） |

**复刻要点**

- 托管调试不要自己写调试引擎。两条路：
  1. **`ICorDebug`（ClrDebug / Microsoft.Diagnostics.Runtime）**：功能全，工作量大；
  2. **`vsdbg` / DAP（Debug Adapter Protocol）**：接现成调试适配器，成本低，但要处理进程通信。
- 建议 v1 只做「断点 + 单步 + 局部变量 + 调用栈」，用 DAP + `netcoredbg` 起步；条件断点、监视放 P2。
- 调试会话必须与执行宿主进程解耦：调试的是宿主进程，不是 GUI。

---

### M15 AI 子系统

**职责**：聊天助手、内联编辑、代码补全、SQL→LINQ、Agent 工具调用、多模型提供商。

**参考实现（已确认）**

**提供商**（`AIKnownProvider`）：

| Provider | ID | 协议/端点 |
|---|---|---|
| Copilot | `Copilot` | `CommsProtocol.Copilot`，原生运行时 |
| Claude Code | `ClaudeCode` | `CommsProtocol.Anthropic`，走 CC CLI，无 HTTP 端点 |
| OpenRouter | `OpenRouter` | `https://openrouter.ai/api/v1/chat/completions` |
| OpenAI | `OpenAI` | `https://api.openai.com/v1/responses`（Responses API） |
| Azure OpenAI | `Azure.OpenAI` | `https://{resource}.openai.azure.com/openai/deployments/{deployment}/chat/completions` |
| 自定义 | `AddNewKnownProvider` | 继承 OpenRouter，用户填端点/Key |

- Claude Code 模型：`Fable / Opus / Sonnet / Haiku`，effort 级别 `low, medium, high, xhigh, max`。
- 模型列表可从 `https://www.linqpad.net/RichClient/PredefinedClaudeModels.9.1.txt` 更新（参考程序行为，复刻可改为本地配置）。

**GUI 结构（已确认）**

- `UI/AI`：聊天面板、模型选择（`ModelSelector`）、设置（`AISettings` / `AIOptions`）。
- `UI/AI/ClaudeCode`：Claude Code CLI 会话、MCP 集成、内联会话。
- `UI/AI/Copilot/LSP`：Copilot 补全（LSP 通道）。
- `AI/Tools`：Agent 工具集（详见下表）。
- `SqlToLinqAgent`：SQL→LINQ 专用 Agent。

**Agent 工具清单（已确认）**

| 工具名 | 作用 | 需审批 |
|---|---|---|
| `get_linqpad_help` | 取指定帮助主题（含示例与 API） | 否 |
| `get_datacontext_schema` | 取当前连接 Schema | 是 |
| `get_datacontext_table` | 取指定表列定义 | 是 |
| `get_current_script_errors` | 取编译错误 + 最近运行时错误 | 否 |
| `read_current_script` | 读当前脚本全文 | 否 |
| `write_current_script` | 全文替换当前脚本 | 否 |
| `patch_current_script` | 补丁式修改当前脚本 | 否 |
| `resolve_load_directives` | 解析 `#load` 绝对路径 | 否 |
| `run_current_script` | 运行当前脚本 | 是 |
| `get_current_results` | 取最近结果 | 否 |
| `new_script` | 新建脚本 | 否 |
| `annotate_editortext` | 给内联 diff 加说明 | 否 |
| `get_sql_to_convert` | 取待转换的 SQL 与偏好 | 否 |
| `get_referenced_assemblies` | 列当前引用程序集 | 否 |
| `get_assembly_types` | 列程序集类型 | 否 |
| `get_type_members` | 列类型成员 | 否 |
| `decompile_type` | 反编译类型 | 否 |
| `list_files` | 列目录 | 否（临时目录自动批） |
| `read_any_file` | 读文件 | 是 |
| `search_files` | 搜索文件内容 | 是 |
| `create_directory` | 建目录 | 是 |
| `write_file` | 写文件 | 是 |
| `patch_file` | 补丁式改文件 | 是 |
| `web_fetch_ex` | 真实浏览器抓网页（执行 JS） | 是 |
| `run_sidechannel_script_help` | 侧通道脚本用法说明 | 否 |
| `run_sidechannel_script` | 侧通道运行脚本（不干扰主查询） | 是 |
| `open_script` | 在 GUI 打开脚本 | 否 |

**关键设计（已确认）**

- 工具内容长度上限：Copilot 20,000；Claude 38,000；Claude C# 47,000。
- 工具都在 UI 线程执行（`StampDispatcherMarshaler`），避免跨线程访问编辑器。
- 写操作有 `ToolApprovalManager` 审批，`ToolCallLedger` 记录。
- 网页抓取有 SSRF 防护（`SsrfGuard`、`NavigationGuard`），阻止内网地址。
- 内联模式（`InlineModeState`）支持「选中代码 → AI 改写 → diff 展示 → 接受/拒绝」。

**功能清单**

| 功能 | 说明 | 优先级 |
|---|---|---|
| AI 聊天侧栏 | 多轮对话、上下文注入（当前脚本/Schema/结果） | P2 |
| 内联编辑 | 选中代码 → 指令 → diff → 接受 | P2 |
| 代码补全 | Copilot LSP 或自建补全 | P2 |
| 解释/修复/生成 | 预置提示词 | P2 |
| SQL→LINQ | 专用 Agent，带表结构 | P2 |
| 多提供商配置 | Key、端点、模型、effort | P1 |
| 模型选择器 | 手动/自动选择模型 | P2 |
| 工具审批 | 危险操作逐次确认，可记忆 | P2 |
| MCP 支持 | Claude Code 接 MCP 服务器 | P3 |
| 会话持久化 | 保存/恢复对话 | P3 |
| 令牌用量统计 | 按会话/按模型 | P3 |

**复刻要点**

- AI 不是核心护城河，但它把「工具调用」和「脚本执行」连起来，是体验差异点。
- v1 建议只做 **OpenAI 兼容端点 + 多轮聊天 + 三个安全工具**（读脚本、写脚本、取错误）。工具调用用各家的 function calling。
- 工具必须**默认最小权限**：读文件/写文件/执行脚本都要审批；`temp` 目录可自动批。
- 抓网页一定要做 SSRF 防护，否则 AI 可以读内网元数据服务。
- Claude Code / Copilot 属于外部 CLI/服务集成，涉及第三方授权，放 P3，且不作为默认路径。

---

### M16 NuGet 与引用

**职责**：解析 `#r "nuget:..."`，还原包，展开依赖，管理引用。

**参考实现（已确认）**

- `NuGetInterop/NuGetClient`：版本解析、依赖展开、缓存、漏洞检查、私有源凭据。
- `NuGetVersionRangeResolver`：版本范围解析（`*`、`8.*`、精确版本）。
- GUI `NuGetUI` + `NugetManager`。
- 脚本指令 `#r "nuget:Package, Version"` 与 `#:package Package@Version`（AI 生成用）。
- `Settings.RoslynNuGetVersionForQuoter = "4.14.0"`。

**功能清单**

| 功能 | 说明 |
|---|---|
| 添加包 | 搜索、选版本、添加 |
| 版本范围 | 精确/浮动/最新 |
| 依赖展开 | 传递依赖自动引入 |
| 缓存 | 全局包缓存 + 脚本级锁定 |
| 还原 | 执行前自动还原 |
| 私有源 | 源配置 + 凭据 |
| 漏洞检查 | 已知漏洞提示 |
| 移除包 | 清理引用 |
| 冲突解决 | 版本冲突提示 |
| 离线 | 缓存命中时离线可用 |

**复刻要点**

- 直接用 `NuGet.Protocol` / `NuGet.PackageManagement`，不要自研包解析。
- 包缓存路径遵循 NuGet 全局缓存，不要另起炉灶（用户已有缓存可复用）。
- 版本锁定写回 `.linq` 头，保证可重现。

---

### M17 帮助 / 示例 / 文档库

**职责**：内置帮助主题、API 说明、示例脚本、可搜索文档。

**参考实现（已确认/推断）**

- `LINQPadResearchTools` + `LINQPadLibrarian`：按主题返回帮助，含示例与 API 列表；AI 的 `get_linqpad_help` 直接用。
- `Samples` 目录 + `SampleQueries` 树 + `BrowsesSamplesWindow`。
- 示例包以 zip 分发，解压到 `%APPDATA%\LINQPad\Samples`。
- `SearchAllScriptsWindow`：全局搜索脚本。

**功能清单**

| 功能 | 说明 |
|---|---|
| 帮助主题 | 分类浏览 + 搜索 |
| API 参考 | `Dump`、`Util`、扩展方法清单 |
| 示例库 | 按语言/数据库分类 |
| 示例打开 | 双击打开为新脚本 |
| 全局搜索 | 跨所有脚本搜索内容 |
| 新手引导 | 首次启动引导 |

**复刻要点**

- 帮助内容需自行编写，不能复制参考程序文本。
- 建议帮助用 Markdown 存仓库，运行时渲染，AI 工具直接读同一份文件，避免两套内容。
- 示例脚本是最有效的功能验收用例，建议每个模块配 3–5 个示例。

---

### M18 设置系统

**职责**：用户偏好、窗口布局、连接安全、编辑器、执行、结果、AI 等配置的持久化与 UI。

**参考实现（已确认）**

- `Settings`（静态，路径/版本/常量）、`UserOptions`、`LocalUserOptions`、`WindowLayoutOptions`、`SerializableOptions`。
- 路径：`%APPDATA%\LINQPad`（用户数据）、`%LOCALAPPDATA%\LINQPad\9.12.4`（本机缓存）；环境变量 `LINQPAD_APPDATA` / `LINQPAD_LOCALAPPDATA` 可覆盖。
- 设置面板（已确认文件）：
  - `OptionsPanelGeneral`
  - `OptionsPanelEditorGeneral`
  - `OptionsPanelEditorAutoCompletion`
  - `OptionsPanelEditorCodeFormatting`
  - `OptionsPanelExecution`
  - `OptionsPanelResults`
  - `OptionsPanelQueries`
  - `OptionsPanelFolders`
  - `OptionsPanelKeyboard`
  - `OptionsPanelNuGet`
  - `OptionsPanelDebugger`
  - `OptionsPanelConnectionSecurity`
  - `OptionsPanelWebProxy`
  - `OptionsPanelVi`
  - `OptionsPanelDataFormatting`
  - `OptionsPanelFile`
- 容器：`OptionsWindow`、`OptionsPanel`、`OptionsHeader`、`SettingsElementDescription`。
- 控件：`TextBoxWithReset`、`Int32EditBoxWithReset`、`CheckBoxWithReset`、`ControlWithReset`（支持「恢复默认」）。

**功能清单**

| 分组 | 代表项 |
|---|---|
| General | 语言、主题、启动行为、更新通道、遥测 |
| Editor | 字体、Tab、换行、自动闭合、括号、缩放、Vi |
| Auto Completion | 触发方式、延迟、排序、片段 |
| Code Formatting | 格式化风格、保存时格式化 |
| Execution | 进程隔离、超时、缓存、并行度、运行时版本 |
| Results | 默认展开深度、最大行数、最大字符串长度、字体 |
| Queries | 默认语言/类型、保存位置、自动保存 |
| Folders | My Scripts 根目录、附加目录 |
| Keyboard | 快捷键映射、冲突检测 |
| NuGet | 源、缓存、离线、漏洞检查 |
| Debugger | 断点行为、异常设置、符号 |
| Connection Security | 密码策略、不安全连接、证书 |
| Web Proxy | 代理地址、认证、绕过列表 |
| Vi | Vi 键位映射 |
| Data Formatting | 日期/数字/JSON 格式 |

**复刻要点**

- 用一个 `AppOptions` 强类型对象 + `System.Text.Json` 持久化到 `%APPDATA%`，不要复刻多层 `SerializableOptions` 继承。
- 每个设置项要有：默认值、作用域（用户/机器）、是否需要重启、说明文本。用特性标注，设置面板自动生成，避免 15 个面板手写绑定。
- 「恢复默认」用控件级 reset，别做整页重置。

---

### M19 命令行 LPRun

**职责**：无 GUI 执行脚本，供 CI/管道/批处理使用。

**参考实现（已确认）**

`ArgParser` 字段与用法（`DisplayUsage` 原文）：

```
Usage: lprun9 [<options>] <scriptfile> [<script-args>]

options: (all case-insensitive)
 -format={text|html|htmlfrag|csv|csvi}   Output format. csvi=invariant CSV.
 -cxname=<connection-name>               Sets/overrides a script's connection.
 -lang=<language>                        Sets/overrides a script's language.
 -warn                                   Writes compiler warnings (to stderr).
 -optimize                               Enables compiler optimizations.
 -compileonly                            Just checks that query will compile.
 -recompile                              Ignores compiler cache, forces build.
 -nunuget                                Freshens NuGet references to latest.
 -noinfo                                 Do not write info messages to stderr.
 -fx=<major.minor>                       Run under specified .NET version.

scriptfile: Path to script. -lang & -cxname are optional for .linq files.
-lang is also inferred for .cs (file-based app), .csx, .fs, .fsx & .sql files.
Path can be relative to the current directory or the My Queries folder.

script-args: Args following <script-filepath> are passed to the script itself.
```

- 语言别名：`e` → Expression，`s` → Statements，`p` → Program。
- `-cxname` 找不到连接时给出明确提示（连接存于 `ConnectionsV2.xml`）。
- 宿主：`CmdLineAppHost`，`UseProcessIsolation = false`。

**功能清单**

| 功能 | 说明 |
|---|---|
| 执行脚本 | `.linq` / `.cs` / `.csx` / `.fs` / `.fsx` / `.sql` |
| 语言推断 | 按扩展名推断，可 `-lang` 覆盖 |
| 连接覆盖 | `-cxname` |
| 输出格式 | text / html / htmlfrag / csv / csvi |
| 仅编译 | `-compileonly` |
| 强制重编译 | `-recompile` |
| NuGet 更新 | `-nunuget` |
| 警告输出 | `-warn`（stderr） |
| 静默信息 | `-noinfo` |
| 运行时版本 | `-fx` |
| 参数透传 | 脚本后的参数进 `Args` |
| 管道友好 | stdout 只放结果，信息走 stderr |
| 退出码 | 0 成功 / 非 0 失败 |

**复刻要点**

- stdout 与 stderr 严格分离，否则管道用法会坏。
- `-format=csv` 要处理引号、换行、逗号转义；`csvi` 用不变文化（小数点固定 `.`）。
- 退出码要稳定：编译失败、运行时异常、参数错误用不同码，便于 CI 判定。
- 不需要复刻 `-fx` 的多运行时切换，v1 固定一个 TFM 即可。

---

### M20 扩展性与插件

**职责**：第三方扩展驱动、可视化器、自定义命令。

**参考实现（已确认/推断）**

- `Extensibility` 命名空间：`DataContextDriver`、`IConnectionInfo`、`ExplorerItem`、`GridOptions`、`ObjectGraphInfo`、`QueryExecutionManager`、`ResolvedReferences`、`CompilationInput/Output`、`ICustomTypeInfo`、`ParameterDescriptor`、`SaveChangesAdapter`、`RoslynHelper`、`JsonHelper`。
- 驱动加载：`DCDriverLoader`、`DriverProxy`、`DCDriverInfo`、`DriverDependencyInfo`。
- GUI：`DCDriverWindow`、`DCDriverListControl`、`OptionsExtensions`。

**功能清单**

| 功能 | 说明 |
|---|---|
| 驱动安装 | 选择 DLL/目录，校验依赖 |
| 驱动列表 | 启用/禁用/卸载/更新 |
| 驱动信息 | 名称、作者、版本、TFM |
| 隔离加载 | 独立 ALC |
| 依赖检查 | 缺依赖时明确报错 |
| 扩展 API | 公开 SDK 程序集 |

**复刻要点**

- 插件 SDK 单独出一个 NuGet 包（`Xxx.Extensibility`），与主程序解耦。
- 驱动加载失败不能拖垮 IDE：捕获 `ReflectionTypeLoadException`，展示缺哪个依赖。
- 卸载 ALC 前必须清空所有静态引用，否则内存泄漏（.NET 的经典坑）。

---

### M21 更新 / 授权 / 部署

**职责**：版本检查、增量更新、授权校验、便携部署。

**参考实现（已确认/推断）**

- `UpdatePatcher`（内嵌 `LINQPad.Patcher`）：增量更新。
- `CheckForUpdatesWindow`、`UpdatesAnnouncer`、`FrameworkUpdateAnnouncer`。
- `MainForm.Edition`、`ShowLicensee`、`RegisterWindow`、`OfflineActivationWindow`、`ProtectedAssemblyTripwire`。
- 部署说明：`!Info for xcopy deployments.txt`，x86/x64/arm64 启动器 + `LPRun9.exe`。
- 更新通道：`BetaUpdateStream` 文件存在即 Beta 通道。

**功能清单**

| 功能 | 说明 |
|---|---|
| 版本检查 | 启动时/手动 |
| 更新提示 | 顶部横幅 |
| 增量下载 | 补丁包 |
| 静默更新 | 退出时替换文件 |
| 授权 | 许可证/订阅校验 |
| 离线激活 | 无网环境 |
| 便携模式 | xcopy 部署，数据跟随程序目录 |

**复刻要点**

- 授权必须自研（例如签名许可证文件 + 公钥校验），**不沿用参考程序的校验逻辑，也不做绕过**。
- 更新器要能自替换：更新进程独立于主进程，等主进程退出后替换 DLL。
- 便携模式很实用：检测到程序目录下存在 `LINQPadData` 就把数据目录切过去（参考程序行为）。

---

### M22 诊断与日志

**职责**：错误日志、崩溃报告、进程监控、性能追踪。

**参考实现（已确认/推断）**

- `Log.TraceExecution(...)`：带源文件/行号的执行追踪。
- `ProcessMonitorWindow`：查看子进程。
- `BugReportWindow`：错误报告。
- `Diagnostics` 命名空间（Runtime）。
- `lpad-cn.log`：启动器日志（汉化版特有）。

**功能清单**

| 功能 | 说明 |
|---|---|
| 日志分级 | Trace/Debug/Info/Warn/Error |
| 滚动日志 | 按大小/日期切分 |
| 崩溃转储 | 未处理异常捕获 + dump |
| 进程监控 | 宿主进程列表、内存、CPU、强杀 |
| 性能追踪 | 编译/执行耗时 |
| 诊断模式 | `Settings.DiagnosticMode` |

**复刻要点**

- 用 `Microsoft.Extensions.Logging` + 简单文件 sink，别自研日志框架。
- 崩溃捕获：`AppDomain.UnhandledException` + `DispatcherUnhandledException` + `TaskScheduler.UnobservedTaskException` 三处都要挂。
- 日志里**不能写连接串/密码/API Key**，要脱敏。

---

### M23 辅助能力

**职责**：LINQPad 的差异化小工具。

| 能力 | 参考位置 | 说明 | 优先级 |
|---|---|---|---|
| 电子表格 | `Spreadsheet` | 类 Excel 的 `Util.ToSpreadsheet` / 读写 xlsx | P3 |
| 绘图 | `Drawing` | 简单图表/图形输出 | P3 |
| Uncapsulator | `Uncapsulator` | 反射访问私有成员（`Uncapsulate()`） | P3 |
| SumTypes | `SumTypes` | 判别联合辅助类型 | P3 |
| 控件库 | `Controls` | 日期选择、颜色选择、文件选择等 | P1 |
| 表达式树 | `Expressions` | 表达式树打印/分析 | P3 |
| 控制台模拟 | `IO` | `Util.ReadLine`、`Hyperlinq`、`Util.Cmd` | P2 |

> 这些能力对「复刻完整度」有影响，但对核心工作流不是必需。建议 P3 阶段按用户反馈补。

---

## 5. 关键流程时序

### 5.1 执行一个 CLR 查询

```
用户按 F5
  → CommandRegistry 派发 Run 命令
  → QueryControl.Run(compileOnly:false, step:false, ...)
  → RunnableQuery.Run()
  → QueryCompiler.Compile(query)
       ├─ 解析 .linq 头
       ├─ 解析 #r / #load / nuget
       ├─ AutoFixer 补引用（失败时）
       └─ 输出程序集 + PDB
  → QuerySession.Create(query)
       ├─ ShouldUseProcessIsolation ? ProcessQuerySession : LocalQuerySession
  → Client.StartAsync()
  → ProcessServer 确保宿主进程（预热池命中则复用）
  → FastChannel 发送 ExecuteClrQuery
  → 宿主 ClrQueryRunner
       ├─ 创建 DataContext（如有连接）
       ├─ 调用 Main / 求值表达式
       └─ Dump → ObjectNode → HHtmlFormatter → 结果块
  → IClient.OnResultsReceived（流式，多次）
  → GUI ResultsWebBrowser2 增量插入
  → 执行结束：IClient.OnQueryStatusChanged
  → 连接收尾：DataContextDriver.OnQueryFinishing
```

### 5.2 Dump 数据流

```
Dump(obj)
  → DumpCore
  → Server.ResultsWriter.WriteLineObject(obj)
  → ObjectGraphBuilder 构建 ObjectNode（深度/长度受限）
  → HHtmlFormatter.Format(node, inline)
  → 结果块（HTML + 元数据）
  → GUI 结果面板（WebView2）
  → 若为表格：GridServer 注册数据源，返回 gridId
  → GUI RemoteGrid 按需拉取行
```

### 5.3 驱动加载

```
启动 → DCDriverLoader 扫描驱动目录
  → 每个驱动建独立 ALC
  → 读 DCDriverInfo（名称/作者/TFM/入口类型）
  → 实例化 DataContextDriver
  → 连接时调用 GetConnectionDescription / TestConnection
  → 查询时 InitializeContext → ResolveReferences → 编译 → 执行
  → 收尾 OnQueryFinishing → TearDownContext
```

### 5.4 AI 请求

```
用户在 AI 面板输入
  → AISettings 选 Provider/Model
  → 组装消息（系统提示 + 脚本上下文 + Schema + 历史）
  → 工具定义注入（AITools.CreateFullToolsForChat）
  → HTTP/CLI 调用
  → 流式响应
  → 若触发 tool_call：
       → ToolApprovalManager 审批（如需）
       → 在 UI 线程执行工具
       → 结果回填对话
       → 继续下一轮
  → 完成：可选应用到编辑器（diff / 直接替换）
```

---

## 6. 数据与文件清单

| 路径 | 内容 | 说明 |
|---|---|---|
| `%APPDATA%\LINQPad\` | 用户数据根 | 可用 `LINQPAD_APPDATA` 覆盖 |
| `%APPDATA%\LINQPad\ConnectionsV2.xml` | 连接仓库 | 连接名 → 驱动 + 连接串 |
| `%APPDATA%\LINQPad\Samples\` | 示例脚本 | zip 解压 |
| `%APPDATA%\LINQPad\MyExtensions.linq` | 用户扩展方法 | 自动编译进查询 |
| `%LOCALAPPDATA%\LINQPad\9.12.4\` | 本机缓存 | 编译缓存、日志、临时 |
| `%TEMP%\LINQPad9\` | 临时目录 | 编译产物、IPC 目录 |
| `%TEMP%\LINQPad9\ipc\` | 进程间通信 | 管道/共享内存句柄 |
| 程序目录 `LINQPadData\` | 便携模式数据 | 存在则覆盖数据根 |
| `InstallationName.txt` | 安装名 | 最长 50 字符 |
| `BetaUpdateStream` | Beta 通道标记 | 文件存在即 Beta |
| `.linq` | 脚本文件 | XML 头 + 代码 |
| `*.langdef` | 语法定义（参考程序） | 复刻改用 `.xshd` |
| `dict.json` | 汉化字典（参考程序） | 复刻用 `.resx` |

---

## 7. 技术选型建议

| 领域 | 参考程序 | 建议选型 | 理由 |
|---|---|---|---|
| UI 框架 | WPF + WinForms 混排 | WPF（.NET 10） | 一致 |
| 编辑器 | Actipro SyntaxEditor（商业） | **AvalonEdit**（MIT） | 免授权、生态成熟 |
| 语法高亮 | `.langdef` | AvalonEdit `.xshd` | 自定义，不复制资源 |
| 语义服务 | Roslyn | `Microsoft.CodeAnalysis.CSharp.Workspaces` | 唯一选择 |
| 结果渲染 | WebView2 + 自研 HTML | WebView2 + 自研 HTML | 一致 |
| 数据网格 | Actipro DataGrid（商业） | WPF `DataGrid` + 虚拟化 | 免授权，够用 |
| IPC | FastChannel（自研） | `StreamJsonRpc` + NamedPipe | 成熟、双向、取消 |
| 序列化 | FastSerializer（自研） | `System.Text.Json` / MessagePack | 简单可靠 |
| 调试 | ClrDebug（自研封装） | `netcoredbg` + DAP | 不自研调试引擎 |
| NuGet | NuGet.Client | `NuGet.Protocol` | 官方库 |
| 日志 | 自研 `Log` | `Microsoft.Extensions.Logging` | 标准 |
| 配置 | 多层 Options | `System.Text.Json` + 单对象 | 简单 |
| 数据库 | LinqToSql / EF Core | EF Core + `Microsoft.Data.SqlClient` | 现代、跨库 |
| AI | 多 Provider 自研 | OpenAI 兼容 + Anthropic SDK | 少造轮子 |
| 测试 | 未见 | xUnit + 示例脚本回归 | 必备 |

---

## 8. 复刻路线图

> 顺序与《阶段功能与验收标准》第 19 节一致：M0–M8，按依赖排序，不是按功能重要性。
> **AI 整体后移到 M8**：先让本地全流程（M0–M7）跑通并通过回归，再接入 AI。
> 每个阶段都应可构建、可运行、可演示；不能演示的阶段不算完成。

### M0 基建（契约先行）

- `LinqCode.sln` + 22 个项目骨架、`Directory.Build.props`、`.editorconfig`。
- Core / Abstractions / Protocol / Diagnostics / Platform.Abstractions+Windows / Localization 骨架 / PluginHost 清单 / App 组合根。
- 3 个测试项目 + 3 条架构测试。
- **验收**：`dotnet build` 零警告；架构测试全绿。无 UI、无执行、无 AI。

### M1 查询模型与编译

- Core：QueryModel / Text / ObjectGraph / Limits。
- Runtime：Compilation + QueryFiles 解析。
- **验收**：`.linq` 往返保真；`1+1` 编译出 DLL+PDB；错误定位到行列。

### M2 执行隔离与结果（P0）

- 独立宿主进程 + IPC + 取消 + 崩溃重建。
- 结果管线：Dump 最小实现（字符串 + 列表表格）+ WebView2 结果面板。
- 设置系统 + 命令注册表 + 主窗口外壳。
- **验收**：新建 C# 脚本 → F5 → 看到 `2`；死循环可取消；宿主崩溃 GUI 不退出。

### M3 数据与 SQL（P1）

- 驱动 SDK + EF Core 静态驱动 + SQL Server/SQLite 连接。
- Schema 树 + 连接仓库 + 密码管理。
- SQL 脚本执行 + 多结果集；NuGet 引用；数据网格。
- **验收**：连库 → 浏览表 → 写 LINQ 查询 → 出网格。

### M4 生产力（P1/P2）

- 编辑器：AvalonEdit + Roslyn 补全/诊断/QuickInfo/Rename/格式化。
- 折叠、大纲、查找替换（Vi / 多光标放 P3）。
- CLI（LPRun 等价）；本地化全量。
- **验收**：`lprun` 可在 CI 里跑脚本；补全与诊断可用。

### M5 调试（P2）

- DAP + `netcoredbg`；断点 / 单步 / 调用栈 / 局部变量。
- **验收**：断点命中并看到变量。

### M6 插件（P2）

- 四类插件 + 独立 ALC + 权限确认 + 状态机 + 插件管理 UI。
- **验收**：示例插件加载 / 禁用 / 卸载无残留。

### M7 发布基线（本地全流程验收）

- 跨平台由 Avalonia 前端（`LinqCode.Arc`）承担：Linux（x64/arm64）与 macOS（x64/arm64）按其 RID 编译并出框架依赖包；平台能力由 `Arc.Services/Platform/ArcPlatformServices.cs` 提供（BCL 实现，无 `LinqCode.Platform.*` 依赖）。
- 单实例 / 更新 / 便携模式；调试适配器 `netcoredbg` 按目标 RID 随包（win-x64 / linux-x64 / linux-arm64 / osx-arm64），`osx-x64` 上游无构建、调试页如实提示不可用。
- 本地全流程回归：新建 → 编辑 → 运行 → 数据 → 调试 → 插件 → 导出；不含授权/订阅校验。
- **验收**：干净机器按文档跑通全流程；跨平台包只做静态门禁（体积/文件数/必需文件/清单），功能冒烟在 Windows 包上执行。

### M8 AI（最后接入）

- Provider + 聊天 + 上下文 + 工具 + 审批 + 内联 diff。
- 只消费 M2 执行、M3 Schema、M4 编辑器的既有能力。
- **验收**：让 AI 改当前脚本并接受 diff；工具调用全部走既有通道。

---

## 9. 风险与决策状态

| # | 问题 | 影响 | 状态/结论 |
|---|---|---|---|
| 1 | 编辑器控件选型：AvalonEdit vs Monaco vs 自研 | 体验/工作量差异巨大 | **已定**：AvalonEdit（ADR-0001） |
| 2 | 是否 100% 复刻 Actipro 的编辑体验（多光标、Vi、内联 diff） | P2/P3 范围 | **已定**：v1 不做 Vi/多光标，见阶段 1.4；内联 diff 仅在 M8 AI 实现 |
| 3 | 数据驱动范围 | 驱动 SDK 复杂度 | **已定**：v1 为 EF Core + SQL Server + SQLite；Oracle/MySQL/动态驱动走 v1.5 插件 |
| 4 | 是否复刻 AI 的全部外部集成（Claude Code CLI、Copilot LSP、MCP） | 依赖第三方授权/安装 | **已定**：v1 仅 OpenAI 兼容 Provider；外部集成列为非目标 |
| 5 | 调试器实现路径：ICorDebug 自研 vs DAP + netcoredbg | 工期/稳定性 | **已定**：DAP + `netcoredbg`（M5） |
| 6 | 是否需要跨平台（macOS/Linux） | 架构影响大 | **已定**：Windows 用 WPF + Arc 双前端，macOS/Linux 由 Arc 跨平台编译出包（ADR-0003） |
| 7 | 授权模式：免费 / 订阅 / 买断 | 产品决策 | **待产品确认**（ADR-0005）；v1 不含授权校验 |
| 8 | 是否兼容读取现有 `.linq` 文件（迁移场景） | 格式兼容成本 | **已定**：兼容，未知元素保留（ADR-0006 + 格式规范） |
| 9 | 帮助/示例文案来源 | 版权 | **已定**：全部自研，不复用参考文本（v1 帮助域为 Backlog） |
| 10 | 进程隔离默认值（GUI 开 / CLI 关）是否沿用 | 稳定性 vs 启动速度 | **已定**：沿用，键见格式规范 `execution.isolation` / `hostWarmCount` |

---

## 10. 附录：探测证据索引

| 主题 | 参考文件 |
|---|---|
| 启动入口 | `GUI_src/LINQPad/UI/UILoader.cs`、`UIProgram.cs` |
| 主窗体布局 | `GUI_src/LINQPad/UI/MainForm.cs`（1600–1760 行） |
| 查询执行入口 | `GUI_src/LINQPad/UI/QueryControl.cs` |
| 编辑器 | `GUI_src/LINQPad/UI/QueryEditor.cs` |
| 查询模型 | `RT_src/LINQPad/QueryCore.cs`、`RunnableQuery.cs` |
| 编译 | `RT_src/LINQPad/ExecutionModel/QueryCompiler.cs` |
| 会话 | `RT_src/LINQPad/ExecutionModel/QuerySession.cs` |
| 客户端/服务端 | `RT_src/LINQPad/ExecutionModel/Client.cs`、`Server.cs`、`IServer.cs`、`IClient.cs` |
| 进程与通道 | `RT_src/LINQPad/ExecutionModel/ProcessServer.cs`、`ProcessClient.cs`、`FastChannel.cs` |
| 宿主 | `RT_src/LINQPad/AppHost.cs`、`GuiAppHost.cs`、`CmdLineAppHost.cs`、`ChildAppHost.cs` |
| Dump | `RT_src/LINQPad/Extensions.cs`、`DumpContainer.cs` |
| 对象图 | `RT_src/LINQPad/ObjectGraph/**`、`Formatters/HHtmlFormatter.cs` |
| 网格 | `RT_src/LINQPad/RemoteGrid/GridServer.cs` |
| 驱动 SDK | `RT_src/LINQPad/Extensibility/DataContext/**` |
| 驱动加载 | `RT_src/LINQPad/Extensibility/DCDriverLoader.cs` |
| Schema 模型 | `RT_src/LINQPad/Extensibility/*.cs`（Database/Table/View/…） |
| 设置 | `RT_src/LINQPad/Settings.cs`、`GUI_src/LINQPad/UI/Dialogs/OptionsPanel*.cs` |
| CLI | `RT_src/LINQPad/Cmd/ArgParser.cs`（161 行 `DisplayUsage`） |
| AI Provider | `RT_src/LINQPad/AI/AIKnownProvider.cs` |
| AI 工具 | `GUI_src/LINQPad/UI/AI/Tools/*.cs` |
| 调试 UI | `GUI_src/LINQPad/UI/Debugger/*.cs` |
| 菜单/功能名 | `demo/LINQPad9-Beta/dict.json` |
| 语法定义样例 | `samples/LINQPad.Lexing.LanguageDefinitions.CSharp.langdef` |
| 示例脚本 | `samples/zip/**/*.linq` |
| 部署说明 | `demo/LINQPad9-Beta/!Info for xcopy deployments.txt` |

---

## 11. 下一步

1. 模块划分与优先级以第 3、8 节为准；v1 范围以[阶段文档 1.4](LINQCode-阶段功能与验收标准.md#14-v1-范围与功能归属)为唯一裁决口径。
2. 第 9 节决策项已收敛为 ADR：编辑器 AvalonEdit（ADR-0001）、IPC（ADR-0002）、跨平台由 Arc 承担（ADR-0003）、AI 后置 M8（ADR-0004）；仅 ADR-0005 授权模式待产品确认。
3. 下一步按 **M0** 搭建骨架（22 个项目、`Directory.Packages.props`、锁文件、架构测试），随后按 [阶段实施提示词](LINQCode-阶段实施提示词.md) 逐阶段推进 M1→M8。
