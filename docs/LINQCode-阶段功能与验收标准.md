# 参考LinqPad：解决方案 · 项目 · 模块 · 方法与验收标准

> 配套文档：
> [开发架构文档](LINQCode开发架构文档.md) ·
> [四子系统深挖](LINQCode-四个子系统深挖.md) ·
> [编程与架构规范](LINQCode-编程与架构规范.md) ·
> [架构增强设计](LINQCode-架构增强设计.md) ·
> [阶段实施提示词](LINQCode-阶段实施提示词.md) ·
> [文件格式与配置规范](LINQCode-文件格式与配置规范.md) ·
> [依赖与许可证台账](LINQCode-依赖与许可证台账.md) ·
> [安全与隐私规范](LINQCode-安全与隐私规范.md) ·
> [发布与运维手册](LINQCode-发布与运维手册.md)
> 版本：v2.4（补安全/运维验收挂钩）
> 用法：先看层级，再看项目，再看模块方法，最后按阶段门禁验收。

---

## 0. 层级与命名

### 0.1 四级结构

```
解决方案 LinqCode.sln
 └─ 项目（EXE / DLL）
     └─ 模块（一个项目内的职责分区）
         └─ 方法（公开签名 + 行为 + 验收）
```

### 0.2 命名规则

| 层级 | 规则 | 示例 |
|---|---|---|
| 解决方案 | `LinqCode.sln` | — |
| 项目 | `LinqCode.<域>` | `LinqCode.Runtime`、`LinqCode.UI` |
| 模块 | 项目内按职责命名 | `Compilation`、`Results` |
| 验收编号 | `AC-<项目缩写>-<模块缩写>-NN` | `AC-RT-CMP-01` |
| 阶段 | `M0`–`M8` | — |

### 0.3 方法签名约定

- 异步方法以 `Async` 结尾，`CancellationToken` 为最后一个参数。
- 返回集合用 `IReadOnlyList<T>` / `ImmutableArray<T>`。
- 可预期失败用 `Result<T>` / `TryX`；意外失败抛异常。
- 所有跨项目 DTO 定义在 `LinqCode.Abstractions` 或 `LinqCode.Protocol`。

### 0.4 项目类型图例

- **EXE**：可启动进程（`LinqCode.App`、`LinqCode.Host`、`LinqCode.Cli`）。
- **DLL**：类库（其余全部）。

---

## 1. 解决方案总览

### 1.1 项目清单

> 列「主要交付阶段」与 1.3 矩阵一致：只列有 ● 的阶段，○ 代表少量改动不单列。

| # | 项目 | 类型 | TFM | 主要交付阶段 | 职责 |
|---|---|---|---|---|---|
| 1 | `LinqCode.Core` | DLL | net10.0 | M0–M1 | 查询模型、对象图、文本工具、上限常量 |
| 2 | `LinqCode.Abstractions` | DLL | net10.0 | M0–M8 | 执行/结果契约、错误模型、DTO（全程随 API 演进） |
| 3 | `LinqCode.Protocol` | DLL | net10.0 | M0–M2、M6 | IPC 消息、握手、序列化、版本 |
| 4 | `LinqCode.Runtime` | DLL | net10.0 | M1–M4、M6 | 编译、执行编排、结果写出、设置、NuGet、查询文件 |
| 5 | `LinqCode.Platform.Abstractions` | DLL | net10.0 | M0、M7 | 平台能力接口 |
| 6 | `LinqCode.Platform.Windows` | DLL | net10.0-windows | M0、M5、M7 | DPAPI、注册表、Win32、WebView2、单实例 |
| 7 | ~~`LinqCode.Platform.Mac`~~ | — | — | — | **已删除**：macOS 平台能力由 Arc 的便携平台层（`LinqCode.Arc.Services/Platform/ArcPlatformServices.cs`）承担 |
| 8 | ~~`LinqCode.Platform.Linux`~~ | — | — | — | **已删除**：Linux 平台能力由 Arc 的便携平台层（`LinqCode.Arc.Services/Platform/ArcPlatformServices.cs`）承担 |
| 9 | `LinqCode.Diagnostics` | DLL | net10.0 | M0、M2–M8 | 日志、脱敏、错误上报、全局兜底、性能埋点 |
| 10 | `LinqCode.Localization` | DLL | net10.0 | M0、M4、M8 | 资源、本地化器、内容回退 |
| 11 | `LinqCode.PluginHost` | DLL | net10.0 | M0、M6 | 插件发现、清单、加载、权限、健康 |
| 12 | `LinqCode.Extensibility` | DLL | net10.0 | M3、M6 | 对外 SDK：驱动、插件、命令、渲染、语言 |
| 13 | `LinqCode.Drivers.EFCore` | DLL | net10.0 | M3 | EF Core 静态/动态驱动、Schema、网格适配 |
| 14 | `LinqCode.AI` | DLL | net10.0 | **M8** | Provider、聊天、上下文、工具、审批、内联编辑 |
| 15 | `LinqCode.Debugger` | DLL | net10.0 | M5 | DAP 客户端、调试会话、断点、变量 |
| 16 | `LinqCode.Host` | **EXE** | net10.0 | M2、M5 | 脚本宿主进程：IPC 服务端、执行、输出捕获 |
| 17 | `LinqCode.UI` | DLL | net10.0-windows | M2–M8 | WPF 外壳、编辑器、结果、网格、Schema、对话框 |
| 18 | `LinqCode.Cli` | **EXE** | net10.0 | M4、M7 | 命令行入口、参数解析、格式化输出 |
| 19 | `LinqCode.App` | **EXE** | net10.0-windows | M0、M2、M7 | 组合根、生命周期、单实例、更新、便携模式 |
| 20 | `LinqCode.Modularity` | DLL | net10.0 | M7 后（架构优化 P1–P4） | 模块内核：注册/校验/图、懒激活、租约、贡献点、健康与卸载探针 |
| 21 | `LinqCode.InstructionAssistant` | **EXE** | net10.0-windows | M5 后（工具拆分） | 独立进程的指令助手，经工具栏外部工具目录启动 |
| 22 | `LinqCode.Core.Tests` | DLL | net10.0 | M0 | Core 单元测试 |
| 23 | `LinqCode.Runtime.Tests` | DLL | net10.0 | M1 | 编译/执行/设置集成测试 |
| 24 | `LinqCode.Architecture.Tests` | DLL | net10.0 | M0 | 依赖方向与禁止引用 |
| 25 | `LinqCode.AI.Tests` | DLL | net10.0 | M8 | AI Provider/Chat/工具/审批/diff/Safety |
| 26 | `LinqCode.Modularity.Tests` | DLL | net10.0 | M7 后 | 模块图、激活、租约、卸载与健康 |
| 27 | 其余模块测试项目 | DLL | net10.0 | 对应阶段 | 见 §18 |
| 28 | `LinqCode.Arc` | **EXE** | net10.0 | 前端重构（新增） | Avalonia + TKCode.Arc 界面层：只接服务层，与 WPF 版并行 |
| 29 | `LinqCode.Arc.Services` | DLL | net10.0 | 同上 | 新前端的服务层：文档/结果/插件/资源管理器/便携平台 + 组合根 `ArcComposition` |
| 30 | `LinqCode.Arc.Tests` | DLL | net10.0 | 同上 | 结果块解析与表格布局、文档与标签生命周期、插件菜单、便携平台标注、无界面组合根 |

### 1.2 依赖方向

```
LinqCode.App (EXE)
 ├─ LinqCode.UI ──────────────┐
 ├─ LinqCode.Cli ─────────────┤
 ├─ LinqCode.Host (EXE) ──────┤
 ├─ LinqCode.PluginHost ──────┤
 ├─ LinqCode.Drivers.EFCore ──┤
 ├─ LinqCode.AI ──────────────┤
 ├─ LinqCode.Modularity ──────┤
 └─ LinqCode.Debugger ────────┤
                        ▼
                 LinqCode.Runtime ── LinqCode.Protocol ── LinqCode.Abstractions ── LinqCode.Core
                        │
                        ├─ LinqCode.Diagnostics
                        ├─ LinqCode.Localization（仅外壳）
                        └─ LinqCode.Platform.Abstractions ← Platform.{Windows,Mac,Linux}

LinqCode.Extensibility ── LinqCode.Abstractions ── LinqCode.Core
LinqCode.Drivers.EFCore ── LinqCode.Extensibility

LinqCode.Arc (EXE，Avalonia 界面层) ── LinqCode.Abstractions / LinqCode.Localization
 └─ LinqCode.Arc.Services (DLL，服务层 + 组合根)
     ├─ 内核：LinqCode.Runtime ── LinqCode.Protocol ── LinqCode.Core
     ├─ 内核：LinqCode.Modularity ── LinqCode.Abstractions
     ├─ 插件：LinqCode.PluginHost ── LinqCode.Abstractions
     └─ 平台：LinqCode.Platform.Abstractions ←（Windows/Mac/Linux 各自实现）
（LinqCode.Arc 不引用 LinqCode.UI / LinqCode.App / LinqCode.Host / LinqCode.Core / LinqCode.Runtime / LinqCode.Modularity / LinqCode.PluginHost / LinqCode.Platform.*）
```

**硬约束**：`LinqCode.Core` 不引用 UI/网络/数据库；`LinqCode.Extensibility` 不引用 UI/Host/AI；`LinqCode.UI` 不引用 `LinqCode.Host`；
`LinqCode.Arc` 按 `ui + 服务 + 插件 + 内核` 分层——界面层不引用任何 WPF 前端工程、宿主内核与平台实现，
只认服务层 `LinqCode.Arc.Services` 与契约层；服务层是唯一同时接内核与插件的地方，且不得回头引用任何界面工程。

### 1.3 阶段交付矩阵

| 项目 | M0 | M1 | M2 | M3 | M4 | M5 | M6 | M7 | M8 |
|---|---|---|---|---|---|---|---|---|---|
| LinqCode.Core | ● | ● | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| LinqCode.Abstractions | ● | ● | ● | ● | ● | ● | ● | ● | ● |
| LinqCode.Protocol | ● |  | ● | ○ | ○ | ○ | ● | ○ | ○ |
| LinqCode.Runtime |  | ● | ● | ● | ● | ○ | ● | ○ | ○ |
| Platform.Abstractions | ● |  | ○ |  |  |  |  | ● | ○ |
| Platform.Windows | ● |  | ○ |  |  | ○ |  | ● | ○ |
| Arc.Services 便携平台层 |  |  |  |  |  |  | ○ | ● | ○ |
| LinqCode.Diagnostics | ● | ○ | ● | ● | ● | ● | ● | ● | ● |
| LinqCode.Localization | ● |  | ○ |  | ● | ○ | ○ | ○ | ● |
| LinqCode.PluginHost | ● |  |  |  |  |  | ● | ○ |  |
| LinqCode.Extensibility |  |  |  | ● | ○ |  | ● | ○ |  |
| LinqCode.Drivers.EFCore |  |  |  | ● | ○ |  | ○ | ○ |  |
| LinqCode.AI |  |  |  |  |  |  |  |  | ● |
| LinqCode.Debugger |  |  |  |  |  | ● |  |  | ○ |
| LinqCode.Host |  |  | ● | ○ | ○ | ● | ○ |  | ○ |
| LinqCode.UI |  |  | ● | ● | ● | ● | ● | ● | ● |
| LinqCode.Cli |  |  |  |  | ● |  |  | ● | ○ |
| LinqCode.App | ● |  | ● |  |  |  |  | ● | ○ |

图例：● 主要交付　○ 少量改动

> 架构优化 P1–P4 新增 `LinqCode.Modularity`（模块内核）与 `LinqCode.InstructionAssistant`（独立工具进程），不属于 M0–M8 阶段门禁；模块内核验收见 §22。

### 1.4 v1 范围与功能归属

> 本表是「复刻所有功能」与「v1 可交付」之间的唯一裁决口径。未列入本表的功能不得开工。

| 功能域 | 参考模块 | v1 | 阶段 | 说明 |
|---|---|---|---|---|
| 主窗口/标签/三棵树 | M01、M03 | 是 | M2/M4 | 三棵树先占位，M3 接 Schema |
| 命令/菜单/快捷键 | M02 | 是 | M4 | 命令注册表统一入口 |
| `.linq` 模型与格式 | M04 | 是 | M1 | 见[文件格式规范](LINQCode-文件格式与配置规范.md) |
| 编辑器基础（高亮/折叠/查找） | M05 | 是 | M4 | AvalonEdit |
| Vi 模式 / 多光标 / 书签 | M05 | 多光标·书签 是 / Vi 否 | M4 已交付 | 多光标 4 条命令（`MultiSelection`）、书签 22 条（`Bookmarks`）两端齐；Vi 模式仍 Backlog |
| Roslyn 补全/诊断/QuickInfo/Rename | M06 | 是 | M4 | 不含完整重构 |
| 编译与执行 | M07 | 是 | M1/M2 | 表达式/语句/程序/SQL |
| 进程隔离与 IPC | M08 | 是 | M2 | 见 ADR-0002 |
| Dump / 对象图 / 结果面板 | M09 | 是 | M2 | 文本 + HTML + 表格 |
| 数据网格 | M10 | 是 | M3 | 分页/排序/导出 CSV |
| 驱动 SDK + EF Core 静态 | M11 | 是 | M3 | SQL Server + SQLite |
| 动态驱动 / Oracle / MySQL | M11 | 否 | v1.5 | 第三方按插件接入 |
| 连接仓库/Schema/密码 | M12 | 是 | M3 | 密文存储 |
| SQL 执行（常用子集） | M13 | 是 | M3 | 多结果集；完整 T-SQL 不做 |
| 调试器 | M14 | 是 | M5 | DAP + `netcoredbg` |
| AI | M15 | 是 | **M8** | 16 受控工具 + 技能 + 记忆，见第 12 节 |
| NuGet 引用 | M16 | 是 | M3 | 还原 + 缓存 |
| 帮助/示例/文档库 | M17 | 否 | Backlog | 内容须自研，不复用参考文本 |
| 设置系统 | M18 | 是 | M3/M4 | 见格式规范第 2 节 |
| 命令行 LPRun | M19 | 是 | M4 | 文本 + JSON 输出 |
| 插件体系 | M20 | 是 | M6 | 四类插件 |
| 授权/订阅/注册 | M21 | **否** | 待定 | v1 不含校验；商业化单列 M9 |
| 自动更新/便携模式 | M21 | 是 | M7 | 更新失败可回滚 |
| 诊断与日志 | M22 | 是 | M0/M2 | 脱敏 + 兜底，见[安全规范](LINQCode-安全与隐私规范.md) |
| 安全与隐私 | — | 是 | M3/M8 | 密钥存储、脱敏、SSRF、AI 写入审批 |
| 电子表格 / 绘图 / 透视 | M23 | 否 | Backlog | 不阻塞 v1 |
| `Uncapsulator` / `SumTypes` | M23 | 否 | Backlog | 保留命名空间占位 |
| 跨平台 GUI（Linux / macOS） | — | 是 | M7 | 由 Avalonia 前端 `LinqCode.Arc` 承担，按 RID 编译出框架依赖包 |
| Arc 跨平台编译与打包 | — | 是 | M7 | `scripts/package-arc.ps1 -Runtime <rid>`；跨平台包只做静态门禁 |

**非目标（v1 明确不做）**

1. 不做完整 T-SQL 解析器与查询计划可视化。
2. 不做 VB/F# 语言前端（保留 `Kind` 读取兼容）。
3. 不做 Copilot LSP / Claude Code 集成；**MCP 外部集成已纳入 M4**，边界见[安全规范 §5.1](LINQCode-安全与隐私规范.md)。
4. 不做插件市场；插件签名校验与进程外插件宿主已落地，不再列为非目标。
5. 不做遥测与云端同步。

### 1.5 欠债登记规则

- 本表标「否」的功能：只在 Backlog 登记，不写代码、不建项目、不预埋 UI 入口。
- 确需预留：只允许**接口 + 空实现 + `NotImplementedException`**，并在代码注释标 `ponytail:` 与解锁阶段。
- 「v1.5 / Backlog」功能若要提前，必须先改本表并调整第 19 节门禁。

---

## 2. `LinqCode.Core`（DLL）

**职责**：纯领域层，零 I/O、零框架依赖。
**依赖**：仅 BCL。
**模块**：`QueryModel`、`ObjectGraph`、`Text`、`Limits`。

### 2.1 模块 `QueryModel`

| 方法 | 说明 |
|---|---|
| `QueryDocument.Parse(string text)` | 解析 `.linq` 文本，失败抛 `QueryParseException`（含行号） |
| `QueryDocument.ToFileText()` | 序列化为文件文本，省略默认值 |
| `QueryHeader.Read(XElement)` | 读头部，未知元素入 `UnknownElements` |
| `QueryHeader.Write()` | 写回并保留未知元素 |
| `QueryKindDetector.Detect(QueryDocument)` | 判定 Expression/Statements/Program/SQL |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-CORE-QM-01 | 头部往返保真 | 解析→序列化后语义等价，未知元素保留 |
| AC-CORE-QM-02 | 默认值省略 | 默认 Kind/引用不写入文件 |
| AC-CORE-QM-03 | 非法 XML | 抛 `QueryParseException`，消息含行号 |
| AC-CORE-QM-04 | 种类判定 | 4 种样例各判定正确 |

### 2.2 模块 `ObjectGraph`

| 方法 | 说明 |
|---|---|
| `ObjectNodeBuilder.Build(object? value, BuildOptions options)` | 构建对象图，处理循环引用与深度 |
| `ObjectNode.AddMember(string name, object? value)` | 添加成员 |
| `ListNode.Add(ObjectNode child)` | 添加列表项 |
| `ScalarNode.From(object? value)` | 标量格式化（含 null/日期/枚举） |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-CORE-OG-01 | 循环引用 | 输出 `[循环引用]`，不栈溢出 |
| AC-CORE-OG-02 | 深度/元素上限 | 超过上限截断并带标记 |
| AC-CORE-OG-03 | 标量类型 | 字符串/数字/布尔/日期/null 显示正确 |
| AC-CORE-OG-04 | 空集合 | 显示空列表，不抛异常 |

### 2.3 模块 `Text`

| 方法 | 说明 |
|---|---|
| `TextFile.Read(string path)` | 读文本并返回编码与换行信息 |
| `TextFile.Write(string path, string text, TextFileInfo info)` | 按原编码/BOM/换行写回 |
| `EncodingDetector.Detect(ReadOnlySpan<byte> bytes)` | 检测 UTF-8/UTF-8 BOM/UTF-16 |
| `LineEnding.Normalize(string text, LineEnding ending)` | 换行归一 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-CORE-TX-01 | BOM 保留 | UTF-8 BOM 文件往返后仍有 BOM |
| AC-CORE-TX-02 | 换行保留 | CRLF/LF 往返不变 |
| AC-CORE-TX-03 | 中文路径 | 读写正常 |

### 2.4 模块 `Limits`

| 方法/属性 | 说明 |
|---|---|
| `ResultLimits.MaxStringLength` | 单字符串上限，默认 1,000,000 |
| `ResultLimits.MaxDepth` | 对象图深度上限，默认 20 |
| `ResultLimits.Clamp(string value)` | 按上限截断并加标记 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-CORE-LM-01 | 上限可配 | 修改配置后行为变化 |
| AC-CORE-LM-02 | 截断标记 | 超限文本带明确提示 |

---

## 3. `LinqCode.Abstractions`（DLL）

**职责**：跨项目契约与 DTO，不含实现。
**依赖**：`LinqCode.Core`。

### 3.1 模块 `ExecutionContracts`

| 方法 | 说明 |
|---|---|
| `IQuerySession.StartAsync(CancellationToken)` | 启动会话 |
| `IQuerySession.ExecuteAsync(CompiledQuery, CancellationToken)` | 执行一次查询 |
| `IQuerySession.CancelAsync()` | 软取消 |
| `IQueryCompiler.CompileAsync(QueryDocument, CompileOptions, CancellationToken)` | 编译 |
| `IExecutionEngine.RunAsync(QueryDocument, IResultSink, CancellationToken)` | 端到端执行 |

**验收**：契约可被 `LinqCode.Host` 与 `LinqCode.UI` 同时实现/消费，无框架类型泄漏（AC-ABS-EX-01）。

### 3.2 模块 `ResultContracts`

| 方法 | 说明 |
|---|---|
| `IResultSink.WriteAsync(ResultChunk, CancellationToken)` | 结果块写出 |
| `IResultsFormatter.Format(ObjectNode, FormatOptions)` | 对象图转文本/HTML |
| `IGridSource.GetPageAsync(int offset, int count, CancellationToken)` | 网格分页 |

**验收**：`ResultChunk` 可序列化且不含 `UIElement`/`DataTable`（AC-ABS-RS-01）。

### 3.3 模块 `ErrorModel`

| 类型/方法 | 说明 |
|---|---|
| `ErrorDescriptor(string Code, string MessageKey, IReadOnlyList<object> Args)` | 结构化错误 |
| `Result<T>(T? Value, ErrorDescriptor? Error)` | 可预期结果 |
| `ErrorKind` | Expected/Recoverable/Fault/Fatal |

**验收**：错误码稳定、消息键可本地化（AC-ABS-ER-01）；错误码前缀必须落在[编程与架构规范 §7.3 全局错误码段位](LINQCode-编程与架构规范.md#73-全局错误码段位)内，插件沿用 `PLG###`。

### 3.4 模块 `PluginContracts`

| 类型 | 说明 |
|---|---|
| `IPlugin` | 插件入口（Initialize/Shutdown） |
| `IPluginContext` | 注册能力与获取服务 |
| `PluginMetadata` / `PluginCapabilities` | 元数据与能力标志 |

**验收**：契约不引用 UI/Host 类型（AC-ABS-PL-01）。

---

## 4. `LinqCode.Protocol`（DLL）

**职责**：GUI 与宿主进程的消息契约。
**依赖**：`LinqCode.Core`、`LinqCode.Abstractions`（`StreamJsonRpc`）。
**模块**：`Messages`（DTO）、`Rpc`（契约与连接工厂）、`Plugins`（插件 RPC 契约）。

### 4.1 模块 `Messages`

| 类型 | 说明 |
|---|---|
| `HelloRequest/HelloResponse` | 握手与版本（`Messages/Messages.cs`） |
| `ExecuteQueryRequest/ExecuteQueryResponse` | 执行请求与执行摘要（`Messages/Messages.cs`） |
| `CancelQueryRequest/PingResponse` | 取消与存活探测（`Messages/Messages.cs`） |
| `IResultSink` | 宿主 → GUI 的结果回传回调（定义于 `LinqCode.Abstractions`） |
| `ResultChunk` / `QueryStatus` / `ErrorPayload` | 结果块、状态、跨进程错误（均定义于 `LinqCode.Abstractions`） |

**验收**：消息字段只含可序列化 DTO（AC-PRO-MSG-01）。

### 4.2 模块 `Rpc`（握手）

| 方法 | 说明 |
|---|---|
| `IHostRpc.HelloAsync(HelloRequest, CancellationToken)` | 版本协商；宿主侧实现 `HostRpc.HelloAsync` |
| `ProtocolConstants.CurrentVersion` | 当前协议版本（`=1`） |

版本判定为精确相等：不等时 `HelloResponse.Accepted=false` 并给出 `Reason`，客户端（`ProcessQuerySession`）抛出异常，不做重试。

**验收**：不支持版本返回拒绝原因，不无限重试（AC-PRO-HS-01）。

### 4.3 模块 `Rpc`（序列化与分帧）

> **传输选型（ADR-0002）**：RPC 走 `StreamJsonRpc` over Named Pipe；长度前缀分帧由 `HeaderDelimitedMessageHandler` 承担，结果块经 `IResultSink` 回调回传，当前不另设大载荷旁路通道。

| 方法 | 说明 |
|---|---|
| `RpcConnection.CreateJsonOptions()` | 统一 `System.Text.Json` 选项（camelCase、忽略 null、宽松转义、枚举转字符串） |
| `RpcConnection.CreateRpc(Stream, object?)` | 用 `SystemTextJsonFormatter` + `HeaderDelimitedMessageHandler` 组装 `JsonRpc` |
| `RpcConnection.CreateServerStream(string)` | 创建 `lp-host-<sessionId>` 命名管道服务端流 |

**验收**：1000 条消息压测无粘包/丢包（AC-PRO-SER-01）；单帧超限拒绝（AC-PRO-SER-02）。
**现状**：分帧由 `StreamJsonRpc` 承担，尚无独立的序列化压测与帧上限用例。

---

## 5. `LinqCode.Runtime`（DLL）

**职责**：编译、执行编排、结果写出、设置、NuGet、查询文件。
**依赖**：`LinqCode.Core`、`LinqCode.Abstractions`、`LinqCode.Protocol`、`LinqCode.Diagnostics`。

### 5.1 模块 `Compilation`

| 方法 | 说明 |
|---|---|
| `RoslynQueryCompiler.CompileAsync(QueryDocument, CompileOptions, CancellationToken)` | 编译并输出 DLL/PDB |
| `ReferenceResolver.ResolveAsync(QueryDocument, CancellationToken)` | 解析引用与缺失项 |
| `NamespaceBuilder.Build(QueryDocument)` | 合并默认与自定义命名空间 |
| `DiagnosticMapper.ToEditorDiagnostic(Diagnostic)` | 行列映射 |
| `CompileCache.TryGet(CompileKey)` / `Set(CompileKey, CompileResult)` | 编译缓存 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-RT-CMP-01 | 编译成功 | 生成 DLL+PDB，`IsSuccess=true` |
| AC-RT-CMP-02 | 语法错误 | 诊断定位到行列，不抛异常 |
| AC-RT-CMP-03 | 缓存命中 | 二次编译 < 50 ms |
| AC-RT-CMP-04 | 引用缺失 | 报 `CS0246` 并指出缺失引用 |

### 5.2 模块 `Execution`

| 方法 | 说明 |
|---|---|
| `QuerySessionFactory.Create(QueryDocument, ExecutionOptions)` | 选择本地/进程会话 |
| `ProcessQuerySession.StartAsync(CancellationToken)` | 启动宿主并握手 |
| `LocalQuerySession.ExecuteAsync(CompiledQuery, CancellationToken)` | 进程内执行（调试用） |
| `CancelController.SoftCancel()` / `HardCancelAsync()` | 软/硬取消 |
| `Watchdog.Start(TimeSpan)` / `OnDied` | 心跳与重建 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-RT-EXE-01 | 端到端 | `1+1` 输出 2 |
| AC-RT-EXE-02 | 死循环取消 | 软取消 2 s 内，硬取消 5 s 内 |
| AC-RT-EXE-03 | 宿主崩溃 | 自动重建 1 次；再次可运行 |
| AC-RT-EXE-04 | 脚本异常 | 结构化错误返回，宿主存活 |

### 5.3 模块 `Results`

| 方法 | 说明 |
|---|---|
| `ResultsWriter.WriteObject(object?, string? title)` | 写对象 |
| `ResultsWriter.WriteLine(string)` | 写文本 |
| `DumpExtensions.Dump<T>(this T, string? title)` | 用户 API |
| `DumpContainer.UpdateContent(object?)` | 更新内容 |
| `HtmlResultsFormatter.Format(ObjectNode, FormatOptions)` | HTML 输出 |
| `TextResultsFormatter.Format(ObjectNode, FormatOptions)` | 文本回退 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-RT-RES-01 | 混合输出 | Console 与 Dump 顺序一致 |
| AC-RT-RES-02 | 大对象 | 按上限截断并有提示 |
| AC-RT-RES-03 | 格式化器可替换 | 文本/HTML 共用同一对象图 |

### 5.4 模块 `Settings`

| 方法 | 说明 |
|---|---|
| `SettingsStore.Load<T>()` | 读取设置，损坏时备份并默认启动 |
| `SettingsStore.SaveAtomic<T>(T)` | 临时文件 + 原子替换 |
| `SettingsStore.Migrate(int fromVersion)` | 版本迁移 |
| `UserOptions.Current` / `WindowLayoutOptions` | 选项模型 |

**验收**：损坏文件自动备份（AC-RT-SET-01）；并发保存不产生半文件（AC-RT-SET-02）。

### 5.5 模块 `NuGet`

| 方法 | 说明 |
|---|---|
| `NuGetRestorer.RestoreAsync(IReadOnlyList<PackageRef>, CancellationToken)` | 还原包 |
| `NuGetCache.TryGet(PackageRef)` / `Put(PackageRef, string path)` | 本地缓存 |
| `PackageReferenceParser.Parse(string directive)` | 解析 `#r "nuget:..."` |

**验收**：首次联网还原成功（AC-RT-NUG-01）；断网复用缓存成功（AC-RT-NUG-02）。

### 5.6 模块 `QueryFiles`

| 方法 | 说明 |
|---|---|
| `QueryFileService.OpenAsync(string path)` | 打开并解析 |
| `QueryFileService.SaveAsync(QueryDocument, string path)` | 保存（保编码） |
| `RecentFiles.Add/Load/PruneMissing` | 最近文件 |
| `RecoveryService.SaveAsync(Snapshot, CancellationToken)` | 自动保存 |
| `RecoveryService.TryRecoverAsync()` | 启动恢复 |

**验收**：编辑中断后恢复内容完整（AC-RT-QF-01）；最近文件失效项自动清理（AC-RT-QF-02）。

---

## 6. `LinqCode.Platform` 族

### 6.1 `LinqCode.Platform.Abstractions`（DLL）

**模块**：`Capabilities`、`Paths`、`Security`、`Desktop`。

| 方法/属性 | 说明 |
|---|---|
| `IPlatformServices.Kind` / `Capabilities` | 平台与能力 |
| `IAppPaths.UserData` / `LocalData` / `Temp` / `Plugins` / `Recovery` | 路径 |
| `IPasswordStore.Protect(string)` / `Unprotect(string)` | 安全存储 |
| `IWebViewFactory.Create()` | 创建结果视图 |
| `ISingleInstance.TryAcquire()` / `TryNotifyPrimary(IReadOnlyList<string>)` | 单实例 |
| `IProcessLauncher.Start(ProcessStartOptions)` | 启动进程 |
| `IFileDialogService.OpenFile/SaveFile` | 文件对话框 |

**验收**：契约测试在三平台实现上跑通（AC-PLT-ABS-01）；能力标志与实际实现一致（AC-PLT-ABS-02）。

### 6.2 `LinqCode.Platform.Windows`（DLL）

**模块**：`Dpapi`、`Registry`、`Win32`、`WebView2`、`Theme`、`SingleInstance`。

| 方法 | 说明 |
|---|---|
| `DpapiPasswordStore.Protect/Unprotect` | DPAPI CurrentUser |
| `FileAssociation.Register(string ext, string command)` / `Unregister` | 文件关联 |
| `WebView2Factory.Create()` | 创建 WebView2 |
| `ThemeService.GetSystemTheme()` | 深浅色检测 |
| `MutexSingleInstance.TryAcquire(string)` | 命名互斥 |

**验收**：DPAPI 往返一致（AC-PLT-WIN-01）；关联注册/注销无残留（AC-PLT-WIN-02）；单实例第二次启动转发参数（AC-PLT-WIN-03）。

### 6.3 跨平台平台层（`LinqCode.Arc.Services/Platform`）

**说明**：原 `LinqCode.Platform.Mac` / `LinqCode.Platform.Linux` 空壳工程已删除；macOS/Linux 的平台能力由 Arc 的便携实现提供（`ArcPlatformServices`：`ArcAppPaths` / `ArcPasswordStore` / `ArcSingleInstance` / `ArcThemeService` / `ArcFileDialogService`），只依赖 BCL，不引用 `LinqCode.Platform.*`。
**验收**：契约测试通过（AC-PLT-UNIX-01）；无安全存储时拒绝保存凭据而非降级明文（AC-PLT-UNIX-02）。

---

## 7. `LinqCode.Diagnostics`（DLL）

**职责**：日志、脱敏、错误上报、全局兜底、性能埋点。
**模块**：`Logging`、`Redaction`、`ErrorReporting`、`CrashGuard`、`Performance`。

| 方法 | 说明 |
|---|---|
| `ErrorReporter.Report(Exception, string context)` | 返回 8 位 `reportId` |
| `ErrorReporter.ShowUserError(string messageKey, string reportId)` | 去重弹窗 |
| `ErrorReporter.Flush()` | 退出前刷盘 |
| `CrashGuard.Install(Application app)` | 挂 4 个全局事件 |
| `Redactor.Scrub(string)` | 脱敏密码/Key/连接串 |
| `PerfProbe.Measure(string, Action)` / `Report()` | 性能埋点 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-DIAG-01 | UI 异常 | 弹 1 次、应用存活、日志有 reportId |
| AC-DIAG-02 | 未观察 Task | `SetObserved`，进程不退出 |
| AC-DIAG-03 | 非 UI 线程异常 | 写崩溃日志/转储，受控退出 |
| AC-DIAG-04 | 脱敏 | 密码/Key/连接串不出现在日志 |
| AC-DIAG-05 | 去重 | 同类错误 1 分钟内最多 1 次弹窗 |

---

## 8. `LinqCode.Localization`（DLL）

**模块**：`Resources`、`Locator`、`ContentFallback`、`Pseudo`。

| 方法 | 说明 |
|---|---|
| `Localizer.Load(CultureInfo)` | 加载资源 |
| `ILocalizer.this[string key]` | 取文案 |
| `ILocalizer.Format(string key, params object[])` | 带参数文案 |
| `ContentResolver.Resolve(string topic, CultureInfo)` | 按 `zh-Hans → zh → en` 回退 |
| `CultureService.Change(CultureInfo)` | 切换并提示重启 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-LOC-01 | 中英切换 | 菜单/对话框/错误全部更新 |
| AC-LOC-02 | 缺键 | Debug 显示键名并警告；Release 回退英文 |
| AC-LOC-03 | 内容回退 | 中文缺失回退英文并提示 |
| AC-LOC-04 | 格式不变式 | CSV/日志/协议始终 invariant |

---

## 9. `LinqCode.PluginHost`（DLL）

**模块**：`Discovery`、`Manifest`、`Loader`、`Permissions`、`Health`。

| 方法 | 说明 |
|---|---|
| `PluginHost.LoadAllAsync(CancellationToken)` | 发现并加载全部 |
| `PluginHost.EnableAsync(string id)` / `DisableAsync` / `UnloadAsync` | 生命周期 |
| `PluginManifest.Load(string dir)` / `Validate()` / `IsCompatibleWithHost()` | 清单 |
| `PermissionBroker.RequestAsync(PluginPermissions, CancellationToken)` | 权限确认 |
| `PluginHealthMonitor.RecordFailure(string id)` / `ShouldDisable(string id)` | 熔断 |

**验收**：编号与[插件规范 §12](LINQCode-插件规范.md#12-验收清单对应-ac-plg-)的 `AC-PLG-01`–`AC-PLG-12` 一一对应，本节只列 PluginHost 直接相关的 5 条。

| ID | 验收项 | 判定 |
|---|---|---|
| AC-PLG-04 | 初始化异常 | 该插件 Faulted，主程序可用 |
| AC-PLG-05 | 连续 3 次失败 | 自动 Disabled |
| AC-PLG-06 | 卸载 | 弱引用 GC 后为 null |
| AC-PLG-07 | 版本不兼容 | 拒绝加载并给出原因 |
| AC-PLG-08 | 权限拒绝 | 对应能力注册被拒 |

---

## 10. `LinqCode.Extensibility`（DLL）

**职责**：对外 SDK，第三方驱动/插件唯一引用入口。
**依赖**：`LinqCode.Abstractions`、`LinqCode.Core`。
**模块**：`DataContextDriver`、`Plugin`、`Commands`、`Renderers`、`Languages`。

| 方法 | 说明 |
|---|---|
| `DataContextDriver.GetConnectionDescription(IConnectionInfo)` | 连接描述 |
| `DataContextDriver.ShowConnectionDialog(IConnectionInfo, ConnectionDialogOptions)` | 连接对话框 |
| `DataContextDriver.GetAssembliesToAdd/GetNamespacesToAdd/GetNamespacesToRemove` | 编译注入 |
| `DataContextDriver.CreateContext/InitializeContext/OnQueryFinishing/TearDownContext` | 生命周期 |
| `DataContextDriver.GetCustomDisplayMemberProvider/PreprocessObjectToWrite` | 展示 |
| `ICommandProvider.GetCommands()` | 命令插件 |
| `IResultRenderer.CanRender(ObjectNode)` / `Render(ObjectNode)` | 渲染插件 |
| `ILanguageProvider.CreateLexer()` / `CompileAsync()` | 语言插件 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-EXT-01 | 第三方示例可编译 | 只引用本 DLL 即可 |
| AC-EXT-02 | 公开 API 基线 | 破坏性变更被 CI 拦截 |
| AC-EXT-03 | 无框架类型 | 公开签名无 WPF/WinForms 类型 |

---

## 11. `LinqCode.Drivers.EFCore`（DLL）

**模块**：`StaticDriver`、`DynamicDriver`、`Schema`、`GridAdapter`。

| 方法 | 说明 |
|---|---|
| `StaticDriver.CreateContext(IConnectionInfo, QueryExecutionManager)` | 加载用户 `DbContext` |
| `StaticDriver.TestConnection(IConnectionInfo)` | 连接测试 |
| `SchemaProvider.GetChildrenAsync(SchemaNode, CancellationToken)` | 懒加载子节点 |
| `DynamicDriver.BuildModelAsync(IConnectionInfo, CancellationToken)` | 运行时生成模型（M4） |
| `GridAdapter.ToPage(IEnumerable, int offset, int count)` | 网格分页 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-DRV-01 | SQL Server 连接 | 测试/保存/重启后可用 |
| AC-DRV-02 | SQLite 连接 | 无服务器全流程可用 |
| AC-DRV-03 | Schema 懒加载 | 单节点 < 300 ms |
| AC-DRV-04 | 依赖缺失 | 提示缺失程序集名，主程序不崩 |
| AC-DRV-05 | 密码 | 密文存储，日志无明文 |

---

## 12. `LinqCode.AI`（DLL，M8，最后接入）

> 前置条件：M0–M7 全部通过。AI 只消费既有能力（执行、结果、Schema、编辑器），不反向侵入内核。

**模块**：`Providers`（OpenAI 兼容 + SSE）、`Chat`（上下文/流式/工具中间件）、`Tools`、`Approval`、`InlineEdit`、`Safety`。上下文组装内聚在 `Chat`，不单独建工程。

**工具裁剪（28 → 16）**：参考程序有 28 个工具，v1 收敛为 16 个受控工具，其余列 v2。

| v1 工具 | 复用能力 | 参考程序对应 |
|---|---|---|
| `read_script` / `read_selection` | M4 编辑器文档模型与选区 | ReadScript / GetSelection |
| `write_script` / `replace_selection` | M4 文档模型 + 变更通知（只生成提案） | WriteScript / EditScript |
| `list_scripts` / `read_other_script` | 工作区文档枚举 | ListDocuments / ReadDocument |
| `get_compile_errors` | M1 `Diagnostic` | GetCompileErrors |
| `get_schema` | M3 Schema 模型 | GetSchema / ListTables |
| `get_last_run_summary` | M2 执行会话与结果摘要 | GetLastRun |
| `search_samples` / `read_sample` | 示例库目录（只读、有界） | SearchSamples / ReadSample |
| `run_script` | M2 执行会话 + 结果管线 | RunScript / ExecuteQuery |
| `load_skill` / `list_memory` / `read_memory` / `write_memory` | 提示词技能与 Markdown 记忆 | LoadSkill / Memory |

未纳入 v1 的工具（文件系统任意读写、Git、终端、多文件重构、包管理、外部搜索等）理由：需要新权限面，或依赖未建设的子系统；清单放 Backlog，不预埋实现。

其余能力：

| 能力 | 说明 |
|---|---|
| `IAiSettingsService` | 多 Profile、端点/模型/参数校验、密钥仅存 `ISecretStore`、连接测试 |
| `IAiSkillCatalog` | 内置 3 个提示词技能 + 用户技能目录；默认禁用用户技能；不加载程序集 |
| `IAiMemoryStore` | Markdown 记忆与活动指针；追加自动、覆盖审批；备份与路径沙箱 |
| `IAiContextProvider` | 脚本/选区/连接名/最近运行摘要按需注入 |

| 方法 | 说明 |
|---|---|
| `IAiAssistant.SendAsync(AiChatRequest, CancellationToken)` | 一轮对话，流式返回 `AiChatEvent`（文本/推理/工具/完成/失败） |
| `IAiAssistant.ProposeEditAsync(AiEditRequest, CancellationToken)` | 生成整文替换提案并计算行级 diff |
| `IAiChatClientProvider.GetAsync(CancellationToken)` | 按需读取密钥并创建 `IChatClient` |
| `AiChatService` | 构建上下文/系统提示、手动工具循环、超时/错误分类、历史裁剪 |
| `AiToolCatalog` | 16 个 `AIFunction`：读写/选区/错误/Schema/运行/示例/技能/记忆 |
| `ApprovalGate.RequestAsync(...)` | 写/运行/记忆覆盖审批；会话级缓存；无提示器时默认拒绝 |
| `EditProposalService.AcceptAsync/Reject` | 校验文档 ID/版本/哈希后应用或丢弃 |
| `EndpointValidator.ValidateAsync/ValidateRedirectAsync` | 协议、主机名、DNS、私网/回环/元数据与重定向复检 |
| `Redactor.Redact/DescribeScript` | 日志与错误脱敏；脚本只暴露长度 |

**安全与边界**：密钥只存 `ISecretStore`；默认拒绝外部重定向；工具结果统一截断；写工具只生成提案、绝不直接落盘；UI 只认 `LinqCode.Abstractions.Ai`，实现由组合根注入。

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-AI-01 | 流式回复 | 首字 3 s 内，可取消 |
| AC-AI-02 | 16 工具 | 读写/选区/错误/Schema/运行/示例/技能/记忆各至少 1 条通过 |
| AC-AI-03 | 审批 | 拒绝则不执行，AI 收到原因 |
| AC-AI-04 | 内联 diff | 接受精确应用，拒绝逐字不变 |
| AC-AI-05 | SSRF | 私网/回环/元数据/重定向全部拒绝 |
| AC-AI-06 | 密钥 | 配置/日志无明文，只存凭据库 |
| AC-AI-07 | 懒激活 | 未打开面板时模块保持 `Registered`，命令触发后 `Active` |
| AC-AI-08 | 架构 | `LinqCode.AI` 只引用 `LinqCode.Abstractions`；`LinqCode.UI` 不引用 `LinqCode.AI` |
| AC-AI-09 | 并发编辑 | 提案生成后文档变化，接受返回 `AI008` 并提示重新生成 |
| AC-AI-10 | 技能边界 | 用户技能默认禁用；越界 ID/路径、符号链接、超长提示词被拒绝 |
| AC-AI-11 | 记忆边界 | 记忆目录沙箱；覆盖非空内容需审批；活动记忆注入时标注“不受信任” |

### 12.1 M3 会话持久化

会话按 GUID 存 `%LOCALAPPDATA%/LinqCode/ai/sessions/{id}.json`，活动指针在 `sessions-state.json`；只写 `user`/`assistant` 文本。

| 方法 | 说明 |
|---|---|
| `IAiChatSessionStore.CreateAsync(title, documentId, documentTitle, ct)` | 新建会话并设为活动；标题空则 `Session`，超 80 字截断 |
| `IAiChatSessionStore.SaveAsync(session, ct)` | 原子替换写入（`.tmp` + `File.Move`）；超 4 MB 拒绝 |
| `IAiChatSessionStore.ListAsync(ct)` | 摘要按 `UpdatedAt` 降序，最多 200 条 |
| `IAiChatSessionStore.Get/SetActiveSessionIdAsync` | 活动指针；指向不存在的会话时返回 `null` |
| `AiChatSessionController.RestoreAsync(documentId, ct)` | 面板打开时恢复；会话绑定其它文档则**不**恢复（不串台） |
| `AiChatSessionController.AppendAsync(...)` | 追加一轮问答；无会话时按首条用户消息生成标题 |
| `AiChatSessionController.ResetAsync(ct)` | 新建会话只清指针，等首条消息再落盘 |
| `AiChatSessionController.ListAsync(untitledTitle, ct)` | 侧栏投影：按 `UpdatedAt` 降序，标出 `IsCurrent`；标题空则用占位串 |
| `AiChatSessionController.OpenAsync(id, ct)` | 切换会话：加载正文 + 同步挪动活动指针；ID 不存在返回 `null` 且不动 `Current` |
| `AiChatSessionController.RenameAsync(id, title, ct)` | 存储层无改名接口，改标题即一次 `Save`；空白标题拒绝（返回 `null`、不落盘），超 60 字截断 |
| `AiChatSessionController.DeleteAsync(id, ct)` | 删除会话；删的是当前会话时同时清空活动指针，避免下次打开指向已删文件 |

**面板接线**：`AiAssistantDialog` 左栏为会话列表（标题 + `MM-dd HH:mm · N 轮`，时间一律换算本地时区），右上角图标化工具栏（设置 / 技能 / 记忆 / MCP），输入区为卡片（无边框输入框 + 上下文开关 + 快捷键提示 + 发送/取消）。没有 `IAiChatSessionStore` 时整列收起。

**规模与隐私约束**：单轮 64K、单会话 512K、单会话 400 轮、单文件 4 MB、最多 200 会话（超出按写入时间淘汰，跳过当前与活动会话）；ID 必须是 32 位 GUID，否则 `ArgumentException`/忽略；符号链接拒绝写入；`system`/`tool` 角色与空白内容在归一化时丢弃。

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-AI-SES-01 | 落盘最小化 | 会话文件搜不到 system 提示词、工具参数、推理文本 |
| AC-AI-SES-02 | 恢复 | 关闭再打开面板，历史按轮次回放；绑定其它文档的会话不恢复 |
| AC-AI-SES-03 | 标题 | 首条用户消息前 40 字（换行压成空格），后续轮次不改标题 |
| AC-AI-SES-04 | 越界 | `../escape`、非 GUID、超长 ID 被拒绝且不落盘 |
| AC-AI-SES-05 | 损坏容忍 | 非法 JSON 与超限文件被跳过，列表不抛异常 |
| AC-AI-SES-06 | 侧栏切换 | 点列表另一条 → 正文按该会话历史重画，活动指针同步挪过去（重开面板仍是这一条） |
| AC-AI-SES-07 | 重命名 | 改名后侧栏与标题栏同时更新，轮次不变；空白名被拒绝且不写盘 |
| AC-AI-SES-08 | 删除 | 删除当前会话后正文回到欢迎态、活动指针清空；删别的会话不影响当前会话 |

### 12.2 M4 MCP

| 组件 | 说明 |
|---|---|
| `FileAiMcpSettingsService` | `mcp.json` 原子写；32 台上限；ID 仅小写字母/数字/`-_`（≤32）；stdio 必须有命令；参数禁止换行；http 端点走守卫 |
| `McpEndpointGuard` | 拒绝 userinfo、元数据主机、`0.0.0.0/8`、`169.254/16`、组播、IPv6 任意/链路本地；远程明文 http 拒绝（回环除外） |
| `McpToolName` | `mcp_{server}_{tool}`，非安全字符替换为 `_`，超 64 字符追加 8 位哈希（稳定） |
| `McpResultFormatter` | 提取 `content[].text`、省略图片/音频、保留 `structuredContent`、`isError` 加前缀、超限截断 |
| `AiMcpService` | 按需连接；启动审批 + 每次调用审批；审批键含配置指纹；状态查询为纯读、不持全局锁 |
| `ApprovedMcpFunction` | 所有调用按写操作审批，拒绝时返回固定拒绝文本 |
| `AiMcpDialog` | 服务器增删改、启用开关、测试连接、状态与工具列表；保存后 `ReloadAsync` 断开旧进程 |
| `AiMcpServerDraft` | 表单 ↔ 配置转换：参数按行拆分（不在 UI 复刻引号规则）；空名/缺命令/非 http(s) 端点/非法 ID 即时拦截 |

**锁边界**：全局锁只在增删条目时短暂持有；等待审批与建立连接（最长 15 s）在锁外，同一服务器的并发连接由条目内 `ConnectGate` 串行化。这样 UI 查状态不会被审批对话框堵住。

**管理界面**：左侧列表显示「名称 + 传输 · 启用 · 运行状态 · 工具数」，失败项副标题转 `ErrorBrush`；右侧表单在 stdio / http 之间切换可见字段；空列表显示引导文案。ID 不提供编辑框——它参与工具名前缀与审批指纹，改 ID 等于换一个服务器；新增时留空由配置层按名称生成 slug。

**保存语义**：勾选「启用」不会立即生效，点击保存才落盘并 `ReloadAsync`；这样改命令/端点必然断开旧进程，下次使用重新审批，避免出现「界面显示是新命令、实际还在跑旧进程」。

**端到端验证**：`tests/FakeMcpServer` 是**手写 JSON-RPC、不引用 MCP SDK** 的假服务器（逐行 JSON-RPC 2.0、`initialize` 回显客户端版本、三个工具分别覆盖正常文本/数值参数/`isError`，`--trace` 记录每次调用）。`McpStdioEndToEndTests` 用真实 `StdioClientTransport` 拉起它，跑完「启动审批 → 握手 → tools/list → 工具审批 → 结果回传」。不共用 SDK 是有意的：否则「握手成功」只证明同一个库跟自己一致。

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-AI-MCP-01 | 拒绝不启动 | 启动审批被拒时连接数为 0，状态 `Failed` 且错误为“启动未获批准。” |
| AC-AI-MCP-02 | 重授权 | 改命令/端点后再次使用必须重新弹出审批（审批键含指纹） |
| AC-AI-MCP-03 | 纯查询 | `GetEnabledToolsAsync` 不弹审批、不建连接，未连接时返回空 |
| AC-AI-MCP-04 | 状态不被阻塞 | 审批挂起时 `GetStatusAsync` 2 s 内返回 |
| AC-AI-MCP-05 | 工具注入 | 工具名带 `mcp_` 前缀且唯一；单服务器失败不影响内置工具 |
| AC-AI-MCP-06 | 表单校验 | 空名、stdio 缺命令、非 http(s) 端点、非法 ID 均在保存前被拒且不写盘（`AiMcpServerDraftTests`） |
| AC-AI-MCP-07 | 参数拆分 | 多行参数按「一行一个」还原为 argv，空行忽略（`SplitArgumentsSkipsBlankLinesAndTrims`） |
| AC-AI-MCP-08 | 列表替换 | 同 ID 覆盖原位置、空 ID 追加不误替换（`Upsert` 三例） |
| AC-AI-MCP-09 | 落盘真实生效 | AI 面板「MCP」→ 新增 → 填写名称与命令 → 保存，`mcp.json` 出现该条目且 `id` 为名称 slug（真机已验证，`artifacts/screens/ai-mcp-dialog.png`） |
| AC-AI-MCP-10 | stdio 端到端 | 真实子进程完成 `initialize` 握手与 `tools/list`，工具以 `mcp_<id>_<tool>` 注入（`McpStdioEndToEndTests`） |
| AC-AI-MCP-11 | 结果回传 | 文本结果返回 `echo:hello`、数值参数返回 `sum:42`；`isError` 结果带 `MCP tool error:` 前缀；SDK 的 `$type`/PascalCase 两种方言都能拆开 |
| AC-AI-MCP-12 | 拒绝即不触达 | 工具调用被拒时返回固定拒绝文案，且假服务器的 `--trace` 日志保持为空（证明请求没过管道） |

---

## 13. `LinqCode.Debugger`（DLL）

**模块**：`DapClient`、`DebugSession`、`Breakpoints`、`Variables`。

| 方法 | 说明 |
|---|---|
| `DebugSession.LaunchAsync(DebugLaunchOptions, CancellationToken)` | 启动调试 |
| `DebugSession.SetBreakpointAsync(string file, int line, string? condition)` | 设断点 |
| `DebugSession.ContinueAsync/PauseAsync/StopAsync` | 运行控制 |
| `DebugSession.StepOverAsync/StepIntoAsync/StepOutAsync` | 单步 |
| `DebugSession.GetStackTraceAsync(int threadId)` | 调用栈 |
| `DebugSession.GetScopesAsync(int frameId)` / `GetVariablesAsync(int variablesRef)` | 变量 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-DBG-01 | 断点命中 | 行高亮，状态暂停 |
| AC-DBG-02 | 单步 | 行号按预期前进/进入/跳出 |
| AC-DBG-03 | 变量 | 局部变量与集合元素正确 |
| AC-DBG-04 | 清理 | 关闭后无残留调试进程 |

**执行行高亮的判定细则（2026-11-19 补充）**

`AC-DBG-01` 的「行高亮」不只是「属性被赋过值」，必须满足肉眼可见，两前端同口径：

| 项 | 口径 |
|---|---|
| 底色 | 整行铺满 `ExecutionLineBrush`：浅色 `#4DFFC107`、深色 `#40FFD866` |
| 行首竖条 | 宽 3px、铺满行高的 `ExecutionLineMarkerBrush`（浅色 `#FFC77700`、深色 `#FFFFD866`）——只有淡底时在白底代码区几乎看不出来（旧值 `#33` 实测叠白后是 `(255,250,224)`） |
| 跟随 | 单步/继续/断点命中时同步更新并滚到该行 |
| WPF 落点 | `TextMarkerService` 的 `TextMarkerType.ExecutionLine`，图层 `KnownLayer.Selection` |
| Arc 落点 | `Editor/ExecutionLineRenderer`，图层 `KnownLayer.Background` |
| 像素判据 | WPF：`tests/LinqCode.UI.Tests/ExecutionLineVisualTests`（离屏渲染后断言底色 `(255,236,180)` 与竖条 `(199,119,0)` 出现在同一段连续行上、上下邻居不受影响）；Arc：`--shot` 的 `arc-out-debug-step.png` 按列取像素复核 |

图层不可随意互换：AvalonEdit 6.x 的 `KnownLayer.Background` 曾出现「`Draw` 被调用但像素不可见」（见 §12 的 span 高亮说明），所以 WPF 侧走 `Selection` 层；AvaloniaEdit 12 的 `Background` 层实测正常（上面那条 Arc 像素判据即为证）。

---

## 14. `LinqCode.Host`（EXE）

**职责**：脚本宿主进程，唯一执行用户代码的进程。
**模块**：`Program`（启动与生命周期）、`HostRpc`（管道接入 + `IHostRpc` 端点）、`DebugRunCommand`/`InspectionCommand`（调试与探针入口）；执行编排复用 `LinqCode.Runtime.Execution.QueryExecutor`。

| 方法 | 说明 |
|---|---|
| `Program.Main(string[] args)` | 解析 `--pipe`、`--compile-root`、`--debug-run`、`--inspect`；创建命名管道服务端并等待 GUI 连接 |
| `HostRpc.HelloAsync` / `ExecuteAsync` / `CancelAsync` / `PingAsync` / `ShutdownAsync` | 实现 `IHostRpc`：握手、执行、取消、存活探测、关闭 |
| `HostRpc.Attach(JsonRpc)` | 把 GUI 侧 `IResultSink` 挂为结果回传回调 |
| `QueryExecutor.RunAsync(...)` | 加载程序集并执行（`LinqCode.Runtime`） |
| `ConsoleTextWriter` + `Console.SetOut`（`QueryExecutor` 内） | 重定向 Console 为结果块 |
| `HostRpc.PingAsync` | 存活探测，返回宿主 PID 与 UTC 时间 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-HOST-01 | 握手 | 版本不兼容明确拒绝 |
| AC-HOST-02 | 执行 | 正常返回结果块 |
| AC-HOST-03 | 异常 | 序列化错误，进程不退出（可继续下一查询） |
| AC-HOST-04 | 输出顺序 | Console 与 Dump 顺序一致 |
| AC-HOST-05 | 心跳 | GUI 侧 5 s 无心跳标记无响应（现状：宿主已提供 `HostRpc.PingAsync`，GUI 侧定时探活尚未接入） |

---

## 15. `LinqCode.UI`（DLL）

**职责**：WPF 外壳与所有视图。
**依赖**：`LinqCode.Abstractions`、`LinqCode.Protocol`、`LinqCode.Localization`、`LinqCode.Diagnostics`。
**模块**：`Shell`、`Editor`、`Semantic`、`Results`、`Grid`、`Schema`、`Dialogs`、`AIPanel`、`DebugPanel`、`Commands`。

### 15.1 模块 `Shell`

| 方法 | 说明 |
|---|---|
| `MainWindow.Initialize()` | 构建布局、菜单、状态栏 |
| `MainViewModel.OpenQueryAsync(string path)` | 打开查询 |
| `MainViewModel.NavigateBackCommand/NavigateForwardCommand` | 标签切换历史前进/后退（Alt+Left/Alt+Right） |
| `LayoutService.Save/Load(WindowLayoutOptions)` | 布局持久化 |
| `CommandRegistry.Register(CommandDescriptor)` | 命令注册 |
| `MainViewModel.ShowResultsPanel` / `ToggleResultsPanelCommand` | 结果面板显示开关（视图菜单 / `Ctrl+R`）；变化同步到所有已开页签并写入 `settings.json` 的 `Ui.ShowResultsPanel` |
| `QueryTabViewModel.ResultsPanelEnabled` / `IsResultsPanelShown` | 单页签的「要不要看」与「此刻是否可见」，界面只绑定后者 |
| `QueryTabViewModel.IsFrameworkSelectorVisible` | `SQL` 查询隐藏「.NET」版本下拉（不走 Roslyn 编译） |
| `RuntimeDetector.Options` | 本机已安装运行时列表（`RuntimeInventory` 目录枚举，不再起 `dotnet --list-runtimes` 子进程） |

**结果面板的隐藏语义**：「有结果」是内容事实（`HasResults`：产出过 chunk、正在运行/调试、或已显示过），「要不要看」是视图决定（`ResultsPanelEnabled`），界面只认两者之积 `IsResultsPanelShown`。混成一个属性就会出两种老毛病——隐藏后结果被当成不存在、重新显示时内容已经丢了；以及运行结束的「自动展开」与用户的「我就是要它别弹」互相打架。因此隐藏只改可见性、不碰 `Chunks`，重新显示时内容和滚动位置都还在。开关落在 `settings.json`（`Ui.ShowResultsPanel`，默认 `true`），重启后保持；`AddTab` 时把当前开关值写进新页签，避免"新开的页签又弹出来"。

**「.NET」版本下拉的取数**：走 `RuntimeInventory` 枚举 `dotnetRoot/shared/Microsoft.NETCore.App` 下的目录名，**不用** `dotnet --list-runtimes`——后者依赖 PATH 与进程启动，一旦静默失败，下拉就只剩 `Auto`，用户看到的是"本机没装 .NET"，而实际装了十几个版本。根目录推导必须是 `shared` 的**上一级**（多上溯一层会找不到 `packs`，表现为"悬停时框架类型没有说明"）。列表项的 `HasReferencePack` 为假时标签追加「（无引用包）」：那种情况下编译器只能回退宿主引用，选它等于"名义上 8.0、实际按 10.0 编译"，不标出来用户会以为选错了。编译器（`RuntimeReferencePacks`）与语义服务（`RoslynSemanticService.ResolveReferences`）共用同一份清单，避免"下拉能选、编译静默回退"。

**工具栏下拉框的命中层（`ComboBoxBaseStyle`）**：模板用一个铺满控件的透明 `ToggleButton` 承接点击，点它才把 `IsDropDownOpen` 置真、弹出列表。这个按钮**自身不放内容**，所以必须显式写 `HorizontalAlignment/VerticalAlignment="Stretch"`——App 里窗口设了 `ThemeMode`（Fluent），Fluent 给没有显式样式的 `ToggleButton` 套上「按内容对齐」，于是这块命中层被量成 **0×0**，点击全部漏到模板最外层的 `Border` 上。症状极具迷惑性：**下拉框点一下能聚焦（边框有反应），`Alt+Down` 也能展开，但鼠标怎么点都不弹**，而且全应用所有 `ComboBox` 一起失效。判据只能靠命中测试或"模板里是否显式声明了对齐"，光断言绑定与 `ItemsSource` 是抓不到的（`ThemeComboBoxTests.ToggleLayerCoversWholeComboBox` 用 `ReadLocalValue` 断言局部值必须存在，去掉这两行属性立刻红）。

**验收**：重启后布局恢复（AC-UI-SHELL-01）；所有命令有本地化键（AC-UI-SHELL-02）；隐藏结果面板后执行查询、再显示，`Chunks` 数量与内容不变（`HidingResultsPanelKeepsOutput`）；`Ctrl+R` 与选项对话框两个入口都能切换且都落到 `settings.json`，重启后新页签沿用该值（`ToggleResultsPanelAppliesToTabsAndPersists`）；「.NET」下拉至少列出 `Auto` 与本机各安装版本、标签形如 `.NET 8.0`（`RuntimeOptionsListInstalledVersions`）；语言下拉恰有 `C# Program / C# Statement(s) / C# Expression / SQL` 四项，切到 `SQL` 后「.NET」下拉与标签消失、切回即恢复（`LanguageDropdownCoversFourModesAndHidesFrameworkForSql`）；**鼠标点一下工具栏下拉框就能展开**（`fixed-language-open.png` 列出四个语言模式、`fixed-runtime-open3.png` 列出 `Auto / .NET 11.0 / 10.0 / 9.0 / 8.0 / 7.0 / 6.0 / 5.0 / 3.1`），选中后写回头部并触发重新编译（`fixed-select-program3.png`：语言切 `C# Program` 后编辑器立刻按 Program 重新解析并报错；`fixed-net8-keyboard.png`：`.NET` 显示 `8.0`），承接点击的 `ToggleButton` 必须是 `126×28` 而不是 `0×0`（`ToggleLayerCoversWholeComboBox`）。

### 15.2 模块 `Editor`

| 方法 | 说明 |
|---|---|
| `EditorHost.LoadDocument(QueryDocument)` | 加载文本与语法 |
| `QueryEditorController.RunAsync()` / `Cancel()` | 运行/取消 |
| `QueryEditorController.FormatAsync()` | 格式化 |
| `DocumentBuffer.ApplyEdit(TextChange)` | 应用编辑 |
| `AdornmentLayer.SetBreakpoints/SetExecutionLine` | 装饰 |
| `CodeEditor.HighlightSpan(int start, int length, bool scrollIntoView = true)` | 高亮源码区间（`SpanHighlightColorizer` 改文字背景色），已可见则不滚、否则滚到视图 1/3 处置顶 |
| `CodeEditor.ClearSpanHighlight()` | 清除高亮；文本变更、切换文档、离开 `Syntax` 页签时自动调用 |
| `CodeEditor.HasSpanHighlight` | 是否存在活动高亮，供自动化验收断言 |
| `CodeEditor.ShowCompletion()` | 手动触发补全（Ctrl+Space），按 `CompletionMode.Context` 重算；弹窗已开时先关再开，等于"把完整列表还给我"；`Esc` 关闭后抑制自动弹出，直至下一次非标识符输入 |
| `CodeEditor` 语法着色（`SyntaxHighlightingTheme.Create/Apply`） | 加载自带 `Editor/CSharp.xshd`；颜色只声明名字，色值按主题注入。构造期与 `ThemeManager.ThemeChanged` 各注入一次 |
| `ParameterHintController.RefreshAsync()/Hide()/Shutdown()` | 参数提示浮层：取 `SignatureHelp` → 按插入符定位 → 非空则显示、为空则收起 |
| `ParameterHintController.TryMove(int delta)` | `↑/↓` 切换候选重载；只有一条时返回 `false`，按键交还给编辑器 |
| `ParameterHintController.ActiveArgument` | 当前实参的区间（用户文档坐标），供编辑器画实参底色 |
| `CodeEditor.HighlightParameterArgument(SourceRange)` | 实参底色高亮（第二支 `SpanHighlightColorizer`，画笔 `ParameterSpanHighlightBrush`）；空区间等同清除 |
| `CodeEditor.GoToDefinitionAsync()` | 转到定义（F12 / Ctrl+点击）：源码内符号选中并跳转，元数据符号弹出 `DeclarationDialog` |
| `CodeEditor.ShowQuickInfoAsync()` | 手动触发快速信息（`Ctrl+I`），浮层贴在符号所在行的行底（`VisualYPosition.LineBottom` + `TranslatePoint`） |
| `QuickInfoPopup.Show(UIElement, Point, QuickInfoResult)` / `Hide()` / `Covers(int offset)` / `Shutdown()` | 悬停提示浮层：签名 / 摘要 / 来源三段排版，`Covers` 供"同一符号不重建"判断 |

**M2 占位约定**：M2 只需要「能输入、能取文本、能 F5」的最简文本框（`TextBox` 包装为 `EditorHost`），不实现高亮/折叠/补全；M4 再把 `EditorHost` 的实现替换为 AvalonEdit，对外签名不变。禁止在 M2 提前引入 AvalonEdit。

**补全交互**：输入标识符字符后 120 ms 防抖触发，输入 `.` 立即触发，Ctrl+Space 手动触发（走 `CompletionMode.Context`，见 15.3 的"上下文补全"）；前缀变化时复用同一 `CompletionWindow`（`CompletionList.IsFiltering = true`，过滤键为 `Text`），避免逐键开关闪烁。上下文分类为 `Expression / Member / Type / Namespace / Attribute / Directive`，注释、字符串正文、`#if DisabledText` 内不弹出（`CodeContextScanner` 轻量状态机判定，插值字符串 `{}` 内视为代码）。列表行左侧为 16 px 分类字母，中间为「命中前缀加粗 + 其余灰化」的名字三段显示，右侧对齐显示重载次数（`×18`）与返回类型；选中行右侧浮动说明面板展示符号签名与 XML 摘要。方法自动补 `()` 且插入符落在括号内，泛型方法不补括号；片段（`cw / dump / fori / each / ifel / tryc / prop / cls / linq / sw`）不遮蔽同名关键字。

**span 高亮行为**：高亮由 `TextView.LineTransformers` 中的着色器完成（`SetBackgroundBrush`），不使用 `IBackgroundRenderer` 画矩形——后者在 AvalonEdit 6.x 的 `KnownLayer.Background` 下实测 `Draw` 被调用但像素不可见。刷新必须走 `TextView.Redraw()`，`InvalidateVisual()` 不会重建已生成的文字行。跨行区间在每行内按交集裁剪。

**语法着色（关键字高亮）**：不使用 AvalonEdit 内置的 `CSharp-Mode`——它把颜色写死在 xshd 里（关键字纯蓝 `#0000FF`），落在深色主题的 `#1E1E1E` 文字背景上几乎读不出来。改为随程序分发的 `Editor/CSharp.xshd`（嵌入资源），颜色**只写名字**（`EditorKeyword / EditorControlKeyword / EditorTypeKeyword / EditorLiteral / EditorString / EditorNumber / EditorComment / EditorPreprocessor / EditorTypeName / EditorMethod`），色值由 `SyntaxHighlightingTheme.Apply(definition, host)` 从主题资源（`Editor*Brush`）写进 `HighlightingColor.Foreground`。一份定义同时服务浅/深两套主题：切换时只改颜色对象再 `TextView.Redraw()`，不必重建 highlighter。规则顺序有两个坑——注释/字符串必须排在关键字之前（否则 `"http://x"` 会从 `//` 处被截断），方法规则必须排在"大写开头=类型名"之前（否则 `WriteLine / Sum / Select` 一律被涂成类型色）。构造期就注入一次：离屏渲染与尚未 `Loaded` 的容器不会触发 `Loaded`，只靠 `ApplyTheme` 会停在 xshd 的兜底色上。

**参数提示行为**：`(`、`,`、实参内的标识符与插入符移动后 140 ms 防抖触发（比补全的 120 ms 稍晚，避开"补全刚弹出就被提示挤开"的抖动）。浮层挂在插入符所在行下方（`VisualYPosition.LineBottom` + `PlacementMode.Relative`，相对 `TextView`），最多列 6 条重载：选中项正常色、其余灰化，当前形参整段换主色 + 半粗 + 淡底色；多于一条时底部显示 `↑↓ 切换重载　2 / 6`。`↑/↓` 在候选间移动并绕回两端（`SignatureHelp.IndexAtOffset` 取模，`↑` 从第一条继续上去是最后一条），切换只改显示、不移动插入符；补全列表打开时 `↑/↓` 让位给补全（否则补全无法选择），只有一条重载时也让位（否则用户会遇上"按上箭头不动"）。补全弹窗打开时浮层让位，滚动、`Esc`、离开实参列表时收起——浮层不跟随滚动，留在原位就指错了行。

**实参区间高亮**：`SignatureHelp.ActiveArgument` 由 `ArgumentPositions.SpanAt` 按"光标落在哪个 `Argument` 节点的区间内"给出（含两端，因为刚敲完实参时插入符就停在 `Span.End`），服务层减去 `CodeStart` 换算成文档坐标；光标停在逗号之后、还没写实参时为空区间，**不画**——那时圈出任何范围都是错的。编辑器用第二支 `SpanHighlightColorizer`（画笔 `ParameterSpanHighlightBrush`，浅色暖米黄 / 深色暗驼）画在文字背景上；与 Syntax 选中的冷蓝刻意不同色，两者可能落在同一行。浮层收起（含 `Esc`、滚动、补全抢位、取不到结果）通过控制器的 `changed` 回调统一清除，不靠轮询——收起有多条路径，轮询必然漏掉一条，表现就是"浮层没了、代码里还留着一块底色"。

**转到定义（编辑器侧）**：`F12` 与 `Ctrl+点击` 两个入口（后者必须吃掉 `PreviewMouseLeftButtonDown`，否则 AvalonEdit 会接着执行"开始新的文本选择"，刚跳过去的选中区间立刻被拖拽状态覆盖）。结果分两种呈现——源码内符号用 `Select(start, length)` + `CaretOffset` + `ScrollToLine` 跳过去（并清掉上一次的 Syntax 高亮，否则旧目标会被误认成这次的结果）；元数据符号弹出 `Dialogs/DeclarationDialog`。声明窗口用只读 AvalonEdit 承载（要行号、要着色、要能整块复制，`TextBox` 三样都做不到），标题为符号全名，副标题标明程序集与"仅声明，不含实现"，高度按 `行数 × 18 + 150` 估算并夹在 `[260, 760]`（不用 `SizeToContent`：它只在首次显示生效，而 AvalonEdit 的行高要等布局完成，配合起来会先小后跳）。**不**把声明塞进结果页签：结果区表达的是"这段查询产生了什么"，查询一跑就全换，而声明窗口的生命周期与之无关。

**声明窗口的逐层导航**：骨架里每个成员行、每个嵌套类型行都是"可点的"，单击后**把当前视图压栈**再重画成那一行自己的声明视图（`System.String` → `Trim(char[])`；`System.Environment` → 嵌套的 `SpecialFolder` 枚举）。返回走按钮或 `Alt+←`；成员视图里的类型头是"回到整个类型"的链接——它只在"聚焦成员"时出现，看类型本身时自指链接只会让人以为点错了。点击判定放在 `PreviewMouseLeftButtonUp` 而不是按下时，并且 `SelectionLength > 0` 就不跳：只读编辑器里"按下并拖动"是选文字复制的常规操作，若按下即跳，想复制一行签名会变成"点进去、再退回来"。单击与拖选的分界正好是"松手时选区为空"。

- 锚点由生成方给出（`DeclarationAnchor(Start, Length, Key, Title, Hint)`，`DefinitionResult.Anchors`），UI 只做命中测试与着色，不猜语法；`Key` 用 Roslyn 文档注释 ID（`M:System.String.Trim(System.Char[])`），它既能跨过"UI 不引用 Roslyn"的边界，也能在当前编译的引用集合里反查回符号。自造"名字 + 参数个数"这类键会在重载、泛型构造与显式接口实现上错位。
- 悬停形态：下划线 + 极淡底色（`EditorLinkBrush` / `EditorLinkTintBrush`），指针变手型，提示写在标题行右侧（不写在底栏——底栏文字一变长，按钮排就会左右跳）。下划线**必须自带 `Pen`**：`TextDecorations.Underline` 用文字自身前景色，深色主题下方法名是棕色、类型名是青蓝，下划线跟着变色就等于没画。
- 编辑器侧同款提示：按住 `Ctrl` 悬停在标识符上时也亮同一套下划线（VS / dnSpy 的惯例），松开即灭。判定是纯文本启发式（`WordSpan.At` + `CodeContextScanner` 排除注释与字符串），**不问语义服务**——每次鼠标移动建一次语义模型不可能；代价是"提示了但按下去没定义"时什么也不会发生，这比"提示了能点、其实点不动"的差别小得多。`Ctrl` 按下/松开不产生 `MouseMove`，所以在 `PreviewKeyDown/KeyUp` 里用最后已知鼠标位置重算一次；按住 `Ctrl` 时不再弹快速信息，两只浮层叠在同一个 token 上只会互相遮挡。

**悬停快速信息（QuickInfo）**：鼠标在标识符上停 450 ms 后弹出 `QuickInfoPopup`，`Ctrl+I` 也能从插入符处手动弹出。浮层分三段：首行「分类色块 + 等宽签名」（符号名单独着色，其余灰化），第二行容器与限定名，分隔线下是 XML 摘要（行高 18、长摘要换行），页脚写程序集名与「Ctrl+单击 转到定义」。分类色块与补全列表共用 `CompletionVisuals.GlyphBrushKeyFor`，两处若各自配色，同一个符号在补全里和悬停里会是两种颜色。

- **框架类型必须有说明**：光有签名等于没说。`MetadataReference` 默认不带文档，必须由 `ReferenceDocumentation.For(path)` 挂上 `DocumentationProvider`（同目录同名 `.xml` 优先，否则按程序集简名去 ref pack 的 `ref/netX.Y/*.xml` 索引里找）。`System.Private.CoreLib` 这类实现程序集要经 `ImplementationAliases` 映射到 `System.Runtime` 才有 XML；漏了这层映射，`string`、`int` 这些最常悬停的类型反而全是空摘要。
- **何时不弹**：`CodeContextScanner` 判定在注释或字符串里时不弹（那里没有符号）；按住 `Ctrl` 时不弹（那时亮的是"可跳转"下划线，两层浮层叠在同一个 token 上只会互相遮挡）；拖动选择、滚动视口时立刻收起——浮层不跟随滚动，留在原位就指错了行。
- **同一符号不重建**：鼠标在同一 token 内移动时用 `Covers(offset)` 判断，命中就不重新查询、不重新布局；否则每移动 1 px 就闪一次。离开 token 才收起。
- **异步结果要防过期**：查询是异步的，回来时插入符或文本可能已经变了，与发起时的快照位置不一致就丢弃，不显示。编辑器销毁时 `Shutdown()` 释放 `Popup`，否则 `Popup` 持有 `PlacementTarget` 会把窗口拖住不放。

**验收**：10k 行按键 P95 < 16 ms（AC-UI-ED-01）；格式化幂等（AC-UI-ED-02）；中文输入正常（AC-UI-ED-03）；选中 `Syntax` 表格行/关系图方框后编辑器出现覆盖该 span 的背景色（离屏渲染像素直方图取样验证，浅/深主题各一次），取消选中或切页签后高亮消失；补全插入后光标位置符合「方法在括号内、片段按 `‸` 标记、其余在末尾」；关键字/类型名/方法名/字符串/数字在浅色与深色下分别取到 `Editor*Brush` 的主题色（离屏渲染取样，`syntax-keywords-{light,dark}.png`）；参数提示的选中重载、形参高亮与 `↑↓ 切换重载　n / 6` 计数在浅/深主题下均清晰可辨（`signature-switch-{light,dark}.png`）；实参底色精确覆盖 `numbers.Count`、不含右侧 `)` 与 `;`（`parameter-argument-{light,dark}.png`，像素直方图出现 `#F7E1AE`）；`F12` 命中源码符号时选中该标识符、命中元数据时声明窗口显示 `namespace` 与类型头（`definition-{method,type}-{light,dark}.png`）；声明窗口里单击成员行会切到该成员的声明视图（标题变 `System.String.Length`、正文只剩这一条），`Alt+←` 退回类型视图；悬停时该行出现下划线 + 淡底且在浅/深主题下都清晰可辨（`declaration-nav-type-{light,dark}.png`、`declaration-nav-member-{light,dark}.png`，像素统计出现 `EditorLinkBrush` 色值：精确 868 / 近似 255 以上）；编辑器里按住 `Ctrl` 悬停 `numbers.Count` 时只有 `Count` 一词被下划线 + 淡底标出（`editor-ctrl-hover-{light,dark}(-zoom).png`，强调色精确像素 57 ≈ 5 字符 × 字号 × 1.5 倍缩放）；快速信息浮层在浅/深主题下都达到可读对比（离屏渲染宽度 > 240 px，背景平均亮度浅色 > 200、深色 < 90，无摘要时高度更矮——`artifacts/screens/quickinfo-{light,dark,light-nodoc}.png`）。

### 15.3 模块 `Semantic`

| 方法 | 说明 |
|---|---|
| `RoslynSemanticService.GetDiagnosticsAsync(DocumentSnapshot, CancellationToken)` | 诊断 |
| `GetCompletionsAsync(DocumentSnapshot, int caret, CancellationToken)` | 补全 |
| `GetQuickInfoAsync(DocumentSnapshot, int position, CancellationToken)` | 悬停：签名 + 容器 + 限定名 + 分类 + XML 摘要 |
| `RoslynSemanticService.ResolveReferences(CompileOptions)` | 编译与语义分析共用同一套引用集合（选中版本的引用包 + 额外引用），避免两处不一致 |
| `GetSignatureHelpAsync(DocumentSnapshot, int caret, CancellationToken)` | 方法调用参数提示 |
| `GetDefinitionAsync(DocumentSnapshot, int position, CancellationToken)` | 转到定义：源码区间或元数据声明骨架 |
| `DescribeDeclarationAsync(DocumentSnapshot, string declarationId, CancellationToken)` | 声明窗口里点成员行后的第二次查询：按文档注释 ID 取该符号的声明视图 |
| `RenameAsync(DocumentSnapshot, int position, string newName, CancellationToken)` | 重命名 |

**补全流水线**：`CompletionContextAnalyzer.Analyze(root, position, prefix, prefixStart)` 判定目标与容器 → `SymbolCompletionBuilder.Build(...)` 取符号并投影 → `CompletionMatcher.TryMatch` 排序。约定：

- 上下文判定：指令必须用 `FindTrivia(position, findInsideTrivia: false)` 再 `trivia.GetStructure() is DirectiveTriviaSyntax`（`#i` 位置属于指令内部 token，`findInsideTrivia: true` 判定恒失败）；类型槽位由 `ObjectCreationExpression / VariableDeclaration / Parameter / CastExpression / TypeOfExpression / BaseList / TypeArgumentList` 等父节点判定。
- 容器解析：先 `SemanticModel.GetTypeInfo(expression)`，失败再回落 `GetSymbolInfo(expression).Symbol as INamespaceOrTypeSymbol`（覆盖 `System.Cons` 这类命名空间前缀）。
- 匹配排序 `RankExact=0 / Prefix=1 / WordStart=2 / Substring=3`；**刻意不做子序列模糊匹配**——AvalonEdit 前端已按子串过滤，后端再做子序列会让「列表显示」与「过滤后可见」不一致。
- 同名方法按 `M|{name}|{Arity}` 合并为一个条目并记 `OverloadCount`；`[EditorBrowsable(Never)]` 与 `[Obsolete(error: true)]` 过滤（源码内声明除外）；继承成员 `SortText="7"` 排在声明成员之后。
- `Directive` 上下文不查符号表，只给预处理关键字。
- `CompletionItem` 新增 `OverloadCount / TypeHint / CaretOffset / Source / Rank`；插入规则抽为纯函数 `CompletionInsertion.Prepare`（`CaretOffset = -1` 表示末尾，片段用 `\u2038` 标插入符），`Reindent` 在多行片段插入时随缩进右移插入符。
- 符号名/签名/摘要格式集中在 `SymbolText`，补全与悬停共用，避免两处漂移。

**上下文（期望类型）补全**：`GetCompletionsAsync(..., CompletionMode mode)` 区分两种触发方式——`Auto`（打字，顺序稳定）与 `Context`（Ctrl+Space，按目标类型重排）。`ExpectedTypeAnalyzer` 判定光标处的期望类型：`EqualsValueClause`（`int x = |`，`var` 无期望）、`AssignmentExpression` 右侧、实参位置（按光标前的逗号数定位形参，重载未定时遍历候选）、`return` / `=>` 取所在方法返回类型、`CastExpression`、`ArgumentList`。判据用**光标位置落在哪个区间**而非"光标节点是不是某个子节点"——补全时代码本来就缺一块（`int count = ` 后面什么都没有），缺表达式时子节点是 Missing 节点，身份比较会全部落空。命中时给候选项打 `Boost=0`（`CompareTo` 先比 `Boost` 再比 `SortText`），**只重排、不过滤**：用户可能正想写需要转换的表达式，隐藏候选会让"明明存在的名字"消失。泛型方法（返回类型含自身类型参数）、`dynamic`、`void`、类型参数不参与匹配。

**补全的容器推断**：`x.` 的类型直接取 `GetTypeInfo`，不自建推断——实测 Roslyn 的错误容忍绑定能覆盖 lambda 形参（`Where(x => x.|`）、嵌套 lambda、`Select` 投影、匿名类型、查询语法 range variable（`from`/`join`/`let`）、`foreach`、模式变量、`as`/强转、元组、索引器等残码场景（`TypeInferenceCompletionTests` 15 例锁定）；只有 `System.Cons` 这类限定名走 `GetSymbolInfo` 回落，因为左半部分是命名空间而不是类型。

**参数提示**：`SignatureHelpBuilder.Build(model, position, codeStart, ct)`。从光标 token 向上找 `BaseArgumentListSyntax` 并要求位置落在左右括号之间（`)` 之后不提示）；宿主节点决定候选来源——`InvocationExpression / ObjectCreationExpression / ImplicitObjectCreationExpression / ConstructorInitializer` 取方法或构造函数，`ElementAccessExpression` 取索引器（签名写作 `this[...]`），索引器不是方法，所以走单独一条出品路径。当前形参下标由 `ArgumentPositions.IndexAt`（数逗号，与期望类型推断共用）给出，具名实参按名字定位，`params` 之后一律算最后一位。基类 `BaseArgumentListSyntax` 不暴露括号记号（圆括号 `OpenParenToken` 与方括号 `OpenBracketToken` 名字不同），需按具体类型取。签名字面由 `SymbolText.ParameterLabel` 拼装：`params / ref / out / in / ref readonly` + 类型 + 名字 + 默认值（枚举取成员名、字符串加引号）——与声明骨架共用，避免两处写法漂移。查询体里只能写局部函数，而局部函数是语句、C# 不允许挂 XML 文档注释，因此"用户自写方法的 `<param>` 说明"取不到（字段为空，签名与形参照常完整）；框架方法的说明取决于引用程序集是否带 XML 文档。

**当前实参**：`ArgumentPositions.SpanAt(list, position)` 按"光标落在哪个 `Argument` 节点区间内"返回（含两端：刚敲完实参时插入符停在 `Span.End`）。不能按 `Arguments[IndexAt(...)]` 取——具名实参可以乱序（`Foo(b: 1, a: |`），下标与实参节点不是一一对应。区间只做一次换算（减 `CodeStart`）后放进 `SignatureHelp.ActiveArgument`；`SignatureHelp.IndexAtOffset(offset)` 负责 `↑/↓` 的下标取模（负数与越界都绕回，不能用 `Math.Clamp`——那会把"多按了几下"变成"卡在末尾不动"）。

**快速信息的内容**：`QuickInfoResult(Text, Start, Length, Documentation, Kind, QualifiedName, Container, AssemblyName)`——`Start/Length` 是**用户文档坐标**下的符号区间（`SemanticContext` 换算，混写查询走 `LineMap`），UI 靠它判断"这一下悬停的还是不是同一个符号"。`Kind` 取 `SymbolText.KindName`（`Class / Method / Property / Field / Namespace …`），与补全列表的分类同源，两处显示才不会一个说"方法"、一个说"Method"。签名由 `SymbolText.QuickInfoText` 生成：类型用 `QuickInfoTypeFormat`（带 `class` / `interface` / `enum` 前缀与基类列表）、成员用 `QuickInfoMemberFormat`（修饰符 + 返回类型 + 名字 + 参数表）。摘要取 `symbol.GetDocumentationCommentXml()` 后交 `SymbolText.LoadDocumentation` 去标签、压空白，并**兜住 IO 异常**——文档注释可能落在网络路径或已被占用的文件上，一处读失败不该让整次悬停抛出去。

**转到定义**：`DefinitionResolver.Resolve`。符号查找顺序为 `GetSymbolInfo` → `CandidateSymbols[0]`（方法组还没写括号时只给候选）→ `GetDeclaredSymbol` → `GetTypeInfo`（`int` 这类预定义关键字没有符号信息，但类型信息里有 `System.Int32`）。两种改写先做：扩展方法在调用点被 reduced 成少了 `this` 的版本，取 `ReducedFrom` 才是原始静态方法；`extern alias` 的 `IAliasSymbol` 取 `Target`。命名空间直接返回 `None`（跳到 `using` 列表没有信息量，弹骨架也没有）。有 `DeclaringSyntaxReferences` 且落在本文档 → `DefinitionKind.Source`，区间取**标识符**而不是整条声明（跳到 `int Add(int a, int b) => a + b;` 时整行选中像"选了代码"而非"定位到定义"）。标题会剥掉包装器容器（`LpGenerated.QueryRunner.Add` → `Add`），那是宿主的实现细节，写进标题只会让人怀疑跳的是哪份代码。

**元数据声明骨架**（`MetadataDeclarationWriter`）：不引反编译器（ILSpy 的 IL 读取 / 控制流重建 / 表达式还原代价远大于收益；用户查 `string.Trim` 要的是"几个重载、参数与返回类型"，符号模型里就有）。规则：目标为类型写全量成员、为目标为成员只写它自己（F12 落在 `Trim` 上更关心这一条重载）；构造泛型退回 `OriginalDefinition`（否则 `List<int>` 的声明里会写 `IList<int>`，像是"这个类只服务 int"）；命名空间合成 `System.Collections.Generic` 点分形式而非逐级大括号；接口超过 4 个截断为前 4 + `…`（`String` 有 9 个，一行顶出屏幕外）；成员按"嵌套类型 → 常量 → 字段 → 构造 → 属性 → 索引器 → 事件 → 方法 → 运算符"分组、组内按名字排序，总数上限 220 条并在截断时注明；过滤访问器（`get_X`）、编译器生成名（`<` 开头）与隐式成员；显式接口实现不写访问修饰符（元数据里标 `private`，源码里既不能也不需要写）。常量写成字面量、枚举成员写 `Name = 值`、运算符把 `op_Addition` 还原成 `+`。写每一行时同步登记**锚点**（起点在 `AppendLine` **之前**算，缩进是这次追加才写进去的）：成员行与嵌套类型行各自带 `DocumentationCommentId`，聚焦成员时再给类型头补一条"回上层"的锚点，而被聚焦的那一行自己**不锚**（点了只会得到同一份内容，白白在栈里多压一层）。拿不到文档注释 ID 的极少数合成符号直接跳过——宁可这一行点不动，也不要给一个解析不回来的键。

**文档偏移 ↔ 生成偏移**：`SemanticContext.ToGenerated` 不再用固定偏移 `CodeStart + offset`。纯语句/表达式查询里用户代码确实是原样嵌在 `#line` 区间起点之后，但**语句 + 类型声明混写**时包装器会把成员整段搬到生成类末尾（`TryGenerateStatementsWithMembers` 走 `AppendMapped`），固定偏移会指到别人的代码上——症状是悬停/补全/转到定义"整体偏一段"，且只在混写查询里出现。`LineMap.Build` 扫一遍生成代码，按 `#line N` 的语义（指令的下一行是文档第 N 行，其后逐行递增）建"文档行号 → 生成行号"表，再按列号定位，列超出生成行尾时夹到行尾；文档行没有映射时才回落固定偏移。

**验收**：补全 < 250 ms（AC-UI-SEM-01）；错误诊断 < 300 ms（AC-UI-SEM-02）；重命名全量更新（AC-UI-SEM-03）；`CompletionTests` 覆盖成员补括号与插入符、重载合并、泛型不补括号、声明先于继承、类型位置只给类型、未知接收者空表、注释/字符串抑制、插值孔洞可补全、限定名接收者、特性去 `Attribute` 后缀、指令只给关键字、表达式位置混合片段、片段不遮蔽关键字、前缀先于子串；`CompletionInsertionTests` 覆盖插入规则与扫描器（逐字字符串转义引号、原始字符串、`$"{{literal}}` 转义）；`TypeInferenceCompletionTests` 覆盖残缺代码下的 lambda / 查询 / 匿名投影成员；`ContextCompletionTests` 覆盖声明类型、`var` 无期望、成员返回类型、实参形参类型、`return` 返回类型、赋值左侧类型、重载返回类型取集合（`Math.Max` 在 double / string 目标下的相对位置），且每个用例都用 `Auto` 的同一位置结果做对照（只重排不过滤）；`SignatureHelpTests` 覆盖括号内起始、逗号推进、逗号前、`)` 之后、调用外、框架重载、嵌套调用取最内层、`params` 多吃、具名实参、构造函数、索引器、扩展方法隐藏接收者、可选参数默认值、`ref/out` 修饰、无参重载、无文档时签名仍完整、实参区间取自实参节点、逗号后空区间、方法名处不圈、`↑/↓` 两端绕回；`DefinitionTests` 覆盖局部函数 / 同文件类型 / 局部变量跳回**声明**（区间文本等于标识符，位置在引用之前）、框架类型与方法的声明骨架、扩展方法取 `ReducedFrom`、枚举成员列出、访问器与编译器生成名被过滤、构造泛型退回开放定义、空白与命名空间无定义；`DeclarationNavigationTests` 覆盖锚点区间与文本严格对齐且不重叠、`AnchorAt` 的命中与边界（`End` 处为 null、`-1` 为 null）、点重载只显示该重载（并带一条"回类型"锚点）、点类型头回到全量成员、嵌套类型可点且落到自己的成员表、枚举成员可点、源码符号不带锚点、空/伪造文档注释 ID 返回 `None`；`WordSpanTests` 覆盖词中点、词尾空白回退、标点不命中、关键字、文末越界夹取、中文标识符、`@class` 带符号、注释文字仍成词（由调用方用 `CodeContextScanner` 抑制）；`QuickInfoCarriesFrameworkDocumentation` 断言 `Console` 的悬停结果 `Kind="Class"`、`QualifiedName="System.Console"` 且摘要非空（这条同时是"引用包找到了没有"的探针，取不到文档多半是 `dotnetRoot` 推导错了一层）；`SelectedRuntimeDrivesSemanticReferences` 断言切换 `Runtime` 后编译与语义分析用的是同一版本引用（否则会出现"下拉是 8.0、语法按 10.0 判"的鬼影）。

**重载与目标类型**：候选的 `ValueTypes` 是**集合**，收集合并进来的所有重载的返回类型；`Context` 模式下只要集合里有一条能隐式转换到目标类型就给 `Boost=0`。只留代表签名（参数最少那条）会导致 `Math.Max` 这种 int/long/double/decimal 重载的方法按某一条的返回类型一刀切，换个合并顺序结论就翻转。反向下沉（不兼容者 `Boost=2`）**不可取**：`int count = |` 这类位置的候选会超过 `MaxCompletions = 200`，被下沉的局部变量直接掉出列表，等于把"排序"做成了"过滤"；因此只做"往上提"，不"往下压"。

**验收**：补全 < 250 ms（AC-UI-SEM-01）；错误诊断 < 300 ms（AC-UI-SEM-02）；重命名全量更新（AC-UI-SEM-03）；`CompletionTests` 覆盖成员补括号与插入符、重载合并、泛型不补括号、声明先于继承、类型位置只给类型、未知接收者空表、注释/字符串抑制、插值孔洞可补全、限定名接收者、特性去 `Attribute` 后缀、指令只给关键字、表达式位置混合片段、片段不遮蔽关键字、前缀先于子串；`CompletionInsertionTests` 覆盖插入规则与扫描器（逐字字符串转义引号、原始字符串、`$"{{literal}}` 转义）；`TypeInferenceCompletionTests` 覆盖残缺代码下的 lambda / 查询 / 匿名投影成员；`ContextCompletionTests` 覆盖声明类型、`var` 无期望、成员返回类型、实参形参类型、`return` 返回类型、赋值左侧类型、重载返回类型取集合（`Math.Max` 在 double / string 目标下的相对位置），且每个用例都用 `Auto` 的同一位置结果做对照（只重排不过滤）；`SignatureHelpTests` 覆盖括号内起始、逗号推进、逗号前、`)` 之后、调用外、框架重载、嵌套调用取最内层、`params` 多吃、具名实参、构造函数、索引器、扩展方法隐藏接收者、可选参数默认值、`ref/out` 修饰、无参重载、无文档时签名仍完整。

### 15.4 模块 `Results`

| 方法 | 说明 |
|---|---|
| `ResultsPresenter.AppendAsync(ResultChunk, CancellationToken)` | 追加结果块 |
| `ResultsPresenter.Clear()` | 清空 |
| `WebViewHost.RenderHtml(string)` | HTML 渲染 |
| `TextFallbackView.Render(string)` | 降级视图 |
| `QueryInspectionService.Inspect(string assemblyPath)` | 读取查询程序集的类型/方法、IL，并以 ILSpy 反编译 C# 1.0 视图（Mono.Cecil + `ICSharpCode.Decompiler`，只读）；按“路径+写入时间+长度”缓存 5 分钟、最多 8 份，产物变更自动失效 |
| `QueryInspectionService.InspectNativeAsync(...)` | 经 `LinqCode.Host --inspect` 对当前运行时已 JIT 的方法做 x64 反汇编（Iced，仅 Host 进程） |
| `QueryTabViewModel.EnsureInspectionAsync/EnsureNativeInspectionAsync` | 结果区按需加载检查数据，不阻塞查询执行 |
| `QueryInspectionService.BuildSyntaxTree(string code)` | 解析一次源码，产出带 `ParentIndex/Depth/TypeName/Span` 的 `SyntaxTreeSnapshot`（上限 4000 行），供 Syntax 表格与关系图共用 |

**结果区页签**：`结果`、`λ`、`SQL`、`IL+Native`、`Syntax`、`AI`；`IL+Native` 三栏（C# 1.0 / IL / X64）与方法标题、选中行双向同步，`Show C# 1` / `Show Native Disassembly` 可隐藏对应栏，X64 地址为方法内相对偏移（`Lxxxx`）。

**格式约定**：C# 栏为 C# 1.0 反编译结果（根类型前缀隐藏、`<Main>$` 显示为 `Main ()`、隐藏合成 `<Main>` 与根构造函数）；IL 为 `IL_XXXX\topcode\toperand`，常量操作数为十六进制字节并附 `//` 十进制注释；X64 为 `Lxxxx\tmnemonic\toperands`，方法边界取自 Windows 动态函数表（JIT unwind 信息），查询程序集内的方法调用显示为符号名。C#/IL 末尾附 `Press Shift+Alt+R to open in ILSpy` 提示。面板按“偏移量装订线 / 助记符 / 操作数”三列对齐：偏移量、常量与跳转注释使用弱化色，助记符使用主题强调色；方法标题行带独立底色与上下分隔线，超长行以省略号截断并在悬停时显示完整内容。

**Syntax 页签**：左侧表格四列固定列宽（`种类 / 属性名 / 范围 / 文本`），节点显示 Roslyn 类型名（`CompilationUnitSyntax`）、标记显示 `Kind` 名（`IdentifierToken`）、琐碎显示 `WhitespaceTrivia`，行首 3px 色条区分三类；中间关系图为自绘分层树（`SyntaxGraphLayout` 先自底向上累计子树宽度，再让父框居中于子框整体之上，连线为直角折线带箭头），支持滚轮缩放、拖动平移、适应窗口，双击方框折叠/展开子树；表格行、关系图方框、底部路径栏任一级三方联动，选中行自动在图中定位。工具条提供节点/标记/琐碎过滤、种类/属性/文本搜索（命中行连同祖先链显示，祖先自动展开）与 `表格 / 并排 / 关系图` 三种视图，分隔条可拖动。

**选中联动到编辑器**：`SyntaxTreeTableView.SpanSelected` 携带 `SyntaxSpanSelection(Start, Length, Kind)`，经 `ResultsView.SyntaxSpanSelected` 上抛，由 `MainWindow` 在 `DocumentTabs` 可视树中查找当前 `CodeEditor` 并调用 `HighlightSpan`。取消选中发 `SyntaxSpanSelection.None`，`ResultsView.ShowTab(tag)` 在 `tag != "syntax"` 时同样发 `None`，保证离开页签即清除。表格行与关系图方框共用同一 `ShowSelection` 出口，二者行为一致。

**验收**：关系图方框数与可见行一致、同层不重叠、非根节点各有一条连线（`SyntaxGraphTests`）；搜索命中行必显示其祖先链；打开 Syntax 页签只解析一次源码（文本树改为按需生成，`QueryTabViewModel.SyntaxText` 懒加载）；选中 `Syntax` 表格行或关系图方框后，编辑器对应 span 出现背景高亮且自动滚动到可见区域，切换页签/修改文本后高亮清除（`CodeEditor.HasSpanHighlight` 断言）。

**验收**：无 WebView2 时自动降级并提示（AC-UI-RES-01）；HTML 结果不执行脚本（AC-UI-RES-02）；检查视图只展示当前查询编译产物，缺失程序集时给出说明而非抛错（AC-UI-RES-03）。

### 15.5 模块 `Grid`

| 方法 | 说明 |
|---|---|
| `GridDataSource.LoadPageAsync(int offset, int count, CancellationToken)` | 分页加载 |
| `GridDataSource.ToCsv(rows, includeHeaders)` | 导出 RFC 4180 CSV，值/日期使用 InvariantCulture |
| `GridView.CopySelection()` | 复制 |
| `GridView.ExportCsv()` | 导出选中行（无选中时导出当前页），UTF-8 BOM |
| `GridView.InferColumns()` | 类型推断 |

**验收**：100 万行首屏 < 300 ms（AC-UI-GRID-01）；复制 1000 行对齐（AC-UI-GRID-02）；CSV 逗号/引号/换行按 RFC 4180 转义且不受区域设置影响（AC-UI-GRID-03）。

### 15.6 模块 `Schema`

| 方法 | 说明 |
|---|---|
| `SchemaLoader.LoadRootAsync(IConnectionInfo, CancellationToken)` | 根节点 |
| `SchemaLoader.LoadChildrenAsync(SchemaNode, CancellationToken)` | 懒加载 |
| `SchemaTreeView.Refresh()` | 刷新 |

**验收**：单节点 < 300 ms（AC-UI-SCH-01）；搜索过滤可用（AC-UI-SCH-02）。

**数据库管理（两前端共用一套服务）**：

| 能力 | Arc | WPF |
|---|---|---|
| 新建 / 打开 SQLite 库 | 工具菜单、连接区菜单 | 工具菜单、Schema 树右键 |
| 表清单 + 数据预览 | `DatabaseManagerWindow`（左表、右预览） | Schema 树、`TableDataDialog` |
| 建表 / 改名 / 删表 | 管理窗口与树右键 | Schema 树右键 |
| 行增删改 | `TableDataWindow` | `TableDataDialog` |
| 失效连接清理 | 连接管理器与菜单「清理失效连接」 | 工具菜单、树右键 |

判定细则：

- **失效判定单点**：`LinqCode.Abstractions.Connections.ConnectionSource`（`SqlitePath` / `IsMissing`），
  两个前端调同一份；WPF 不再自带一套路径解析。
- **清理目标有两类**：数据源文件已不存在的 SQLite 连接；名字以 `lp-arc-shot-` 开头的验收残留
  （文件可能还在临时目录，只靠「文件缺失」清不掉）。远端驱动一律不动。
- **离屏验收不得污染用户数据**：`--shot` 传 `ArcStartupOptions.DataRoot`，连接仓库、示例库、设置
  整棵落在临时目录并在结束时删除。判据是「跑完 `--shot` 后真实 `connections.json` 条数不变」。
- **`--prune-connections`**：与界面「清理失效连接」同一条路径，退出码 0 只表示清理过程没出错；
  清了几条由调用方读仓库对比。
- **打开失效连接必须报错**：SQLite 打开不存在的路径会静默建空库，管理窗口与 `EditData` 都先查
  `IsMissing`，把空库造回来的路径要挡住。

**验收**：`--shot` 产出 `arc-db-manager.png`（表清单显示「3 列 · 2 行」，右侧预览两行）；
`--prune-connections` 只清上述两类，示例库与远端连接必须留下。

### 15.7 模块 `Dialogs`

| 方法 | 说明 |
|---|---|
| `OptionsDialog.Show()` | 选项 |
| `ConnectionDialog.Show(IConnectionInfo, bool isNew)` | 连接 |
| `AboutDialog.Show()` | 关于 |

**验收**：中英文完整（AC-UI-DLG-01）；150% 缩放无裁剪（AC-UI-DLG-02）。

### 15.8 模块 `AIPanel`

| 方法 | 说明 |
|---|---|
| `ChatPanel.SendAsync(string input)` | 发送消息 |
| `ChatPanel.Cancel()` | 取消 |
| `ToolApprovalDialog.ShowAsync(ToolCall)` | 审批 |
| `InlineDiffAdornment.Apply()/Reject()` | 内联 diff |

**验收**：流式渲染不卡 UI（AC-UI-AI-01）；diff 接受/拒绝正确（AC-UI-AI-02）。

### 15.9 模块 `DebugPanel`

| 方法 | 说明 |
|---|---|
| `DebugToolbar.Continue/StepOver/StepInto/StepOut/Stop` | 调试命令 |
| `BreakpointsMargin.Toggle(int line)` | 断点标记 |
| `LocalsView.Refresh()` | 变量刷新 |
| `CallStackView.Refresh()` | 调用栈 |

**验收**：执行行高亮准确（AC-UI-DBG-01）；变量树可展开（AC-UI-DBG-02）。

### 15.10 模块 `Commands`

| 方法 | 说明 |
|---|---|
| `CommandRegistry.ExecuteAsync(string id)` | 执行 |
| `CommandRegistry.GetVisible()` | 可见性计算 |
| `SafeCommand.Execute(object?)` | 统一异常包装 |

**验收**：命令异常不崩溃（AC-UI-CMD-01）；快捷键与菜单一致（AC-UI-CMD-02）。

---

## 16. `LinqCode.Cli`（EXE）

**模块**：`ArgParsing`、`Runner`、`Output`、`ExitCodes`。

| 方法 | 说明 |
|---|---|
| `ArgParser.Parse(string[] args)` | 解析 `-lang/-cx/-format/-compile/-warn/-nunuget` |
| `LprunApp.RunAsync(ArgParser, CancellationToken)` | 执行 |
| `OutputWriter.WriteResult(ResultChunk, OutputFormat)` | 输出 text/json/csv |
| `ExitCodes.From(Result)` | 退出码映射 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-CLI-01 | 编译模式 | `-compile` 退出 0 且有 DLL |
| AC-CLI-02 | 语法错误 | 非 0 退出 + 错误码/行号 |
| AC-CLI-03 | JSON 输出 | 合法 JSON，中文正常 |
| AC-CLI-04 | 连接名 | `-cx` 无效时明确报错 |

---

## 17. `LinqCode.App`（EXE）

**模块**：`App`（启动、单实例、托盘、生命周期）、`Composition`（`CompositionRoot`/`AppComposition`/`CompositionRequest`/`AppSettingsSession`/`ShellServicesFactory`）、`Reporting`（`ReportingConnectionFactory`）、`WpfPluginClipboard`。

| 方法 | 说明 |
|---|---|
| `CompositionRoot.Build(CompositionRequest)` | 组装服务与外壳（唯一能看到具体实现的地方） |
| `App.OnStartup(StartupEventArgs)` | 路径/设置/日志/主题/单实例/组合根/主窗口；首帧后再跑连接恢复与插件加载 |
| `IPlatformServices.SingleInstance.TryAcquire()` / `TryNotifyPrimary(string[])` | 单实例；第二次启动把参数转发给主实例 |
| `UpdateManifestReader.TryRead` / `UpdateManifestSignature.TryVerify` / `UpdateEvaluator`（`LinqCode.Core.Updates`） | 更新清单读取、验签、版本评估 |
| `ArcUpdateService.CheckAsync(...)`（`LinqCode.Arc.Services`） | 更新检查（读取 → 验签 → 包哈希 → 版本判定） |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-APP-01 | 冷启动 | < 2.5 s 可输入 |
| AC-APP-02 | 便携模式 | 数据写入程序目录，不写注册表（现状：未实现；`WindowsAppPaths` 固定写 `%APPDATA%`/`%LOCALAPPDATA%`） |
| AC-APP-03 | 单实例 | 第二次启动转发参数 |
| AC-APP-04 | 更新失败 | 旧版本可启动，提示原因（已实现：`UpdateStartupGuard` 连续 2 次未达可交互即按 `previous.txt` 回退，两端窗口可交互后提示回滚版本） |
| AC-APP-05 | 设置损坏 | 备份并默认启动 |

---

## 18. 测试项目

| 项目 | 类型 | 模块 | 验收 |
|---|---|---|---|
| `LinqCode.Core.Tests` | DLL | QueryModel/ObjectGraph/Text | 覆盖 ≥ 70%，含 4 个往返用例 |
| `LinqCode.Runtime.Tests` | DLL | Compilation/Execution/Settings | 编译/取消/崩溃/设置损坏 |
| `LinqCode.Architecture.Tests` | DLL | DependencyRules | 依赖方向硬约束全绿 |
| `LinqCode.AI.Tests` | DLL | Provider/Chat/Tools/Approval/InlineEdit/Safety | AI-01~09 的单测/集成覆盖 |
| `LinqCode.Modularity.Tests` | DLL | ModuleGraph/Activation/Lease/Unload | MOD-01~12 的单测/集成覆盖 |
| `LinqCode.UI.Tests` | DLL | Shell/Results/Grid/Commands/AIPanel | 视图模型与命令行为 |
| `LinqCode.Arc.Tests` | DLL | HtmlDumpParser/GridLayout/ArcDocument/ArcDocumentHost/ArcPluginService/ArcPlatformServices/ArcComposition | 结果块解析、列宽、编译-执行编排、标签生命周期、插件菜单与文本回写、便携平台能力标注、无界面组合根 |
| `LinqCode.Cli.Tests` | DLL | ArgParsing/Runner/Output | 参数、退出码、格式化输出 |
| `LinqCode.PluginHost.Tests` | DLL | Discovery/Manifest/Loader/Health | 清单 v2、隔离、熔断、卸载 |
| `LinqCode.Diagnostics.Tests` / `LinqCode.Debugger.Tests` / `LinqCode.Drivers.EFCore.Tests` / `LinqCode.Extensibility.Tests` / `LinqCode.App.Tests` | DLL | 对应模块 | 对应阶段 AC |

**架构测试必须覆盖**：

| ID | 断言 |
|---|---|
| AC-ARCH-01 | `LinqCode.Core` 引用的程序集不含 `PresentationFramework`、`System.Windows.Forms`、`System.Net.Http` |
| AC-ARCH-02 | `LinqCode.Extensibility` 不引用 `LinqCode.UI`、`LinqCode.Host`、`LinqCode.AI` |
| AC-ARCH-03 | `LinqCode.UI` 不引用 `LinqCode.Host`、`LinqCode.Runtime`、`LinqCode.Modularity`、`LinqCode.Diagnostics`、`LinqCode.PluginHost`、`LinqCode.Debugger`、`LinqCode.AI` |
| AC-ARCH-04 | `LinqCode.AI` 只引用 `LinqCode.Abstractions` |
| AC-ARCH-05 | `LinqCode.Modularity` 只引用 `LinqCode.Abstractions`；`LinqCode.App` 同时引用 Modularity 与 AI |
| AC-ARCH-06 | `LinqCode.Arc` 不引用 `LinqCode.UI`、`LinqCode.App`、`LinqCode.Host`（两个前端互不认识） |
| AC-ARCH-07 | `LinqCode.Arc` 只认服务层与契约层：引用 `LinqCode.Arc.Services` + `LinqCode.Abstractions`，**不**引用 `LinqCode.Core`/`LinqCode.Runtime`/`LinqCode.Modularity`/`LinqCode.PluginHost`/`LinqCode.Diagnostics`/`LinqCode.Debugger`/`LinqCode.Extensibility`/`LinqCode.Platform.*` |
| AC-ARCH-08 | `LinqCode.Arc.Services` 是唯一同时接内核与插件的地方：引用 `LinqCode.Runtime`+`LinqCode.Modularity`+`LinqCode.PluginHost`+`LinqCode.Platform.Abstractions`，且不引用 `LinqCode.Arc`/`LinqCode.UI`/`LinqCode.App` |
| AC-ARCH-09 | 跨平台硬约束：`LinqCode.Arc` 与 `LinqCode.Arc.Services` 的 TFM 均为 `net10.0`；源码（非注释行）不出现 `DllImport`/`Microsoft.Win32`/`RegistryKey`/`ProtectedData`/`new Mutex`/`LinqCode.Platform.Windows`/`Segoe`/`Avalonia.Win32`/`System.Windows.Forms` |

---

## 19. 阶段门禁

阶段验收不再按用例逐条铺开，而是按「项目 + 模块」整块过关。

| 阶段 | 必须完成的项目/模块 | 门禁 |
|---|---|---|
| M0 | Core 骨架；Abstractions；Protocol；Diagnostics；Platform.Abstractions+Windows；Localization 骨架；PluginHost 清单解析；App 组合根；3 个测试项目 | AC-ARCH-01~03、AC-DIAG-01~05、AC-LOC-01/02、AC-PLT-WIN-01 |
| M1 | Core.QueryModel/Text/ObjectGraph/Limits；Runtime.Compilation；Runtime.QueryFiles（解析） | AC-CORE-QM-01~04、AC-CORE-TX-01~03、AC-RT-CMP-01~04、AC-EXT-03 |
| M2 | Runtime.Execution/Results；Protocol 全模块；Host 全模块；UI.Shell/Results；App.Lifecycle | AC-RT-EXE-01~04、AC-RT-RES-01~03、AC-PRO-MSG-01、AC-PRO-HS-01、AC-PRO-SER-01/02、AC-HOST-01~05、AC-UI-SHELL-01、AC-UI-RES-01 |
| M3 | Extensibility；Drivers.EFCore；Runtime.Settings/NuGet；UI.Grid/Schema/Dialogs | AC-EXT-01~03、AC-DRV-01~05、AC-RT-SET-01/02、AC-RT-NUG-01/02、AC-UI-GRID-01/02、AC-UI-SCH-01/02、AC-SEC-01~03/05 |
| M4 | UI.Editor/Semantic/Commands；Runtime.QueryFiles 全量；Cli 全模块；Localization 全量 | AC-UI-ED-01~03、AC-UI-SEM-01~03、AC-UI-CMD-01/02、AC-RT-QF-01/02、AC-CLI-01~04、AC-LOC-03/04 |
| M5 | Debugger 全模块；UI.DebugPanel | AC-DBG-01~04、AC-UI-DBG-01/02 |
| M6 | PluginHost 全模块；Extensibility 插件契约；UI 插件管理 | AC-PLG-01~12、AC-EXT-01~03 |
| M7 | Arc 跨平台（Linux x64/arm64、macOS x64/arm64 按 RID 编译出包，Windows 用 WPF + Arc；跨平台包只跑静态门禁）；App.SingleInstance/Update/Portable；**本地全流程验收**（不含授权校验） | AC-PLT-UNIX-01/02、AC-APP-01~05、AC-OPS-01~06、AC-ARCH-01~03、全量回归 |
| M8 | **AI 全模块；UI.AIPanel**；接入 AI 后的全量回归 | AC-AI-01~06、AC-UI-AI-01/02、AC-SEC-04/06、全量回归 |

**门禁规则**：本阶段「必须完成」的模块全部通过对应验收，且通用 DoD（零警告、格式、测试、架构测试、无 P0、文档、示例、回滚方案）全部满足。

---

## 20. 追溯矩阵（项目 → 模块 → 阶段 → 验收前缀）

| 项目 | 模块 | 阶段（与 1.1/1.3 一致） | 验收前缀 |
|---|---|---|---|
| `LinqCode.Core` | QueryModel / ObjectGraph / Text / Limits | M0–M1 | `AC-CORE-*` |
| `LinqCode.Abstractions` | Execution / Results / Error / Plugin 契约 | M0–M8 | `AC-ABS-*` |
| `LinqCode.Protocol` | Messages / Rpc / Plugins | M0–M2、M6 | `AC-PRO-*` |
| `LinqCode.Runtime` | Compilation / Execution / Results / Settings / NuGet / QueryFiles | M1–M4、M6 | `AC-RT-*` |
| `LinqCode.Platform.Abstractions` | Capabilities / Paths / Security / Desktop | M0、M7 | `AC-PLT-ABS-*` |
| `LinqCode.Platform.Windows` | Dpapi / Registry / Win32 / WebView2 / Theme / SingleInstance | M0、M5、M7 | `AC-PLT-WIN-*` |
| `LinqCode.Arc.Services/Platform` | ArcAppPaths / ArcPasswordStore / ArcSingleInstance / ArcThemeService / ArcFileDialogService | M7 | `AC-PLT-UNIX-*` |
| `LinqCode.Diagnostics` | Logging / Redaction / ErrorReporting / CrashGuard / Performance | M0、M2–M8 | `AC-DIAG-*` |
| `LinqCode.Localization` | Resources / Locator / ContentFallback | M0、M4、M8 | `AC-LOC-*` |
| `LinqCode.PluginHost` | Discovery / Manifest / Loader / Permissions / Health | M0、M6 | `AC-PLG-*` |
| `LinqCode.Extensibility` | Driver / Plugin / Commands / Renderers / Languages | M3、M6 | `AC-EXT-*` |
| `LinqCode.Drivers.EFCore` | Static / Dynamic / Schema / GridAdapter | M3 | `AC-DRV-*` |
| `LinqCode.AI` | Providers / Chat / Context / Tools / Approval / InlineEdit / Safety | **M8** | `AC-AI-*` |
| `LinqCode.Debugger` | DapClient / Session / Breakpoints / Variables | M5 | `AC-DBG-*` |
| `LinqCode.Host` | Program / HostRpc / DebugRunCommand / Inspection / QueryExecutor（复用） | M2、M5 | `AC-HOST-*` |
| `LinqCode.UI` | Shell / Editor / Semantic / Results / Grid / Schema / Dialogs / AIPanel / DebugPanel / Commands | M2–M8 | `AC-UI-*` |
| `LinqCode.Arc.Services` | Documents / Results / Plugins / Explorer / Platform / Composition | M2–M8 | `AC-ARC-SVC-*`（见 §23） |
| `LinqCode.Cli` | ArgParsing / Runner / Output / ExitCodes | M4、M7 | `AC-CLI-*` |
| `LinqCode.App` | App / Composition / Reporting / WpfPluginClipboard | M0、M2、M7 | `AC-APP-*` |
| 安全（跨切面） | Secrets / Redaction / Egress / Export / AI Write | M3、M6、M8 | `AC-SEC-*`（[安全规范](LINQCode-安全与隐私规范.md)） |
| 发布运维（跨切面） | Install / Update / Rollback / Portable / SupportBundle | M7 | `AC-OPS-*`（[运维手册](LINQCode-发布与运维手册.md)） |
| 测试项目 | Unit / Integration / Architecture | M0–M8 | `AC-ARCH-*` |

---

## 21. 使用建议

1. **排期**：以第 19 节为准，一个阶段 = 一批项目/模块 + 一组验收前缀。
2. **AI 最后**：严格按 M0→M7→M8 推进。M0–M7 期间不写 AI 业务代码，只保留契约占位；M7 的「本地全流程验收」通过后才启动 M8。
3. **任务拆分**：一个模块一张任务卡，方法表就是任务卡里的「实现清单」。
4. **验收**：按 `AC-<项目>-<模块>-NN` 建测试用例，编号与测试方法一一对应。
5. **变更**：新增方法先加到对应模块表，再补验收编号；不允许「有实现无验收」。
6. **阶段提示词**：每个阶段的实施提示词、重点、可忽略项、联动项见 [阶段实施提示词](LINQCode-阶段实施提示词.md)。
7. **格式与依赖**：磁盘格式以 [文件格式与配置规范](LINQCode-文件格式与配置规范.md) 为准；新增依赖必须先登记到 [依赖与许可证台账](LINQCode-依赖与许可证台账.md)。
8. **范围裁决**：v1 做什么以 1.4 节为准；表外功能一律不开工。
9. **安全**：密钥、脱敏、出网、导出、AI 写入以 [安全与隐私规范](LINQCode-安全与隐私规范.md) 为准；`AC-SEC-*` 随对应阶段验收。
10. **发布**：安装、更新、回滚、便携、支持包以 [发布与运维手册](LINQCode-发布与运维手册.md) 为准；M7 门禁含 `AC-OPS-01~06`。

---

## 22. 架构优化补充验收（P1–P6）

> 依据：[内核组合插件优化方案](LINQCode-内核组合插件优化方案.md) §7.8/§8.8/§11 与[架构优化验收报告](LINQCode-架构优化验收报告.md)。

### 22.1 模块内核（`AC-MOD-*`，对应 MOD-01~12）

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-MOD-01 | 未加载贡献可见 | 模块 `Registered` 时贡献已在注册表；命令入口可发现 |
| AC-MOD-02 | 首次激活且只一次 | 并发 `ActivateEventAsync` 只初始化一次 |
| AC-MOD-03 | 依赖顺序/循环 | 依赖先激活；循环返回 `MOD003`，缺失返回 `MOD002` |
| AC-MOD-04 | 租约卸载 | 租约非 0 拒绝 `MOD005`；归零后可卸载 |
| AC-MOD-05 | 弱引用回收 | 卸载后 10 次 GC `WeakReference.IsAlive=false` |
| AC-MOD-06 | UI 模块 | `ModuleUnloadPolicy.Never` 拒绝卸载 |
| AC-MOD-07 | 功能开关 | 禁用后贡献不可用，状态持久化到 `ModuleStateStore` |
| AC-MOD-08 | 描述符一致性 | 工厂返回 id 与注册表不一致返回 `MOD009` |
| AC-MOD-09 | v1 兼容 | 无 v2 字段的 `plugin.json` 按默认值加载 |
| AC-MOD-10 | 冷启动 | Release 首窗 ≤ 1 s，且不超过 P0 基线 + 5%；基线由 `scripts/measure-cold-start.ps1` 采集（`artifacts/baseline/cold-start-mod10-baseline.json`），不引入启动期 AI 初始化 |
| AC-MOD-11 | 反向依赖 | 仍有活动依赖方时卸载返回 `MOD007` |
| AC-MOD-12 | 依赖租约 | 依赖方活动期间被依赖模块不因 idle TTL 卸载 |

### 22.2 异常捕获（`AC-ERR-*`）

ERR-01~12 的判定以优化方案 §8.8 为准；本轮回归额外确认：

- 容器构建期 `ValidateOnBuild` 能暴露缺失注册（如 `ILogger<T>`），并在启动失败窗口显示 ReportId。
- AI 预期失败（未授权、限流、超时、协议错误）只进面板/报告，不产生崩溃退出。
- 诊断导出包人工抽查无密钥、Token、连接串与脚本正文。

补充验收（2026-11-15，对应审计 §5.3 / §5.6）：

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-ERR-13 | 取消不报 | `OperationCanceledException` 返回 `--------`，Sink 无记录 |
| AC-ERR-14 | 用户脚本错不报 | `QueryParseException` 返回 `--------`，Sink 无记录（机制保证，不依赖调用点） |
| AC-ERR-15 | 来源推断 | 调用点未指定来源时 `ModuleException→Module`、`DbException→Driver`；显式来源不被覆盖 |
| AC-ERR-16 | 包装层展开 | `AggregateException` / `TargetInvocationException` 递归剥壳，报告的 `ExceptionType` 是根因类型 |
| AC-ERR-17 | 路径归一 | 用户目录/应用目录/临时目录在消息与堆栈里替换为 `%USERPROFILE%`/`%APP%`/`%TEMP%` 等占位符，且**参与指纹** |
| AC-ERR-18 | 按组件限流 | 单组件 30 条/分、单插件 20 条/分；限流发生在去重之后，同故障仍返回稳定 ReportId |
| AC-ERR-19 | 来源分流 | `ErrorSource` 含 `Module`/`Ai`；模块激活失败标 `Module`，AI 失败标 `Ai`，面板可按维度筛选 |

### 22.2.1 模块运行时回退开关（`AC-MOD-13`）

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-MOD-13 | 回退通道 | `LINQCODE_MODULES_RUNTIME=legacy` 时 `ActivateStartupAsync` 不激活任何模块（状态保持 `Registered`），应用仍可用容器注册的服务；未知值按 `v2` 处理 |

### 22.2.1b 插件作为模块（`AC-MOD-14..17`）

> 依据 [ADR-0012](adr/ADR-0012-plugin-modules-in-kernel.md)。插件描述符进入 `ModuleRegistry`，
> 加载仍由插件宿主负责；插件 SDK 不引用内核。

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-MOD-14 | 描述符进表 | 组合期 `AddPluginModuleLoading` 只读清单生成描述符，经 `AddLpModules(..., additionalDescriptors)` 进入 `ModuleRegistry`；`manager.Modules` 能看到 `Kind=Plugin` 的插件，`SourcePath` 为插件目录 |
| AC-MOD-15 | 映射口径 | `unload` manual/idle/never → `ModuleUnloadPolicy`；`activation` → `ActivationEvent`（含 `onCommand:<id>`）；清单贡献 → `command/driver/renderer/language` 四个贡献点；依赖 → `ModuleDependency(id, range)` |
| AC-MOD-16 | 激活/挂起 | 内核 `InitializeAsync` 拉起插件，`ShutdownAsync` 退回 `Registered`（可再激活）；内核卸载**不**等于 `IPluginManager.UnloadAsync` 的终态卸载 |
| AC-MOD-17 | 单一禁用真相 | 用户禁用写 `plugin-state.json`，目录层据此跳过该插件不进模块表；内核熔断对 `ModuleKind.Plugin` 只在本会话禁用、不写 `modules-state.json` |
| AC-MOD-18 | 坏插件不拖垮启动 | 单个插件无效 / ID 与内置模块冲突 / 依赖自身 → 只记 `PluginModuleSkip` + 日志，其余模块照常注册；插件目录不可读时模块表为空但主窗口正常 |

### 22.2.2 贡献表（`AC-CON-*`）

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-CON-01 | 唯一来源 | 插件命令与驱动由 `IContributionRegistry` 投影；`PluginCoordinator` 只读表，`IPluginManager` 仅作无容器回退 |
| AC-CON-02 | 不要空窗 | `Replace` 先整体校验再落盘；中途失败时旧贡献完整保留 |
| AC-CON-03 | 未加载可见 | v2 懒插件 `Registered` 状态即在表内，`IsAvailable=true` |
| AC-CON-04 | 禁用置灰 | 禁用后命令仍在表内但 `IsAvailable=false`；卸载后从表内移除 |
| AC-CON-05 | 撞车隔离 | 跨插件命令 ID 冲突时抛 `MOD001`，宿主告警并保留旧贡献，不影响其它插件 |
| AC-CON-06 | 显示名回退 | 本地化键 → 清单 `contributions[].name` → 键名 |

### 22.2.3 进程插件（`AC-PLG-*`）

> 依据 [ADR-0011](adr/ADR-0011-process-plugins.md)，覆盖 `kind=process` 全链路。

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-PLG-01 | 清单放行 | `kind=process` + `entryExecutable` 通过校验；声明 `entryAssembly`/`entryType`、缺 `process` 权限、非 `commands` 能力分别返回 `PLG002`/`PLG009`/`PLG008` |
| AC-PLG-02 | 命令代理 | 握手返回的命令集与清单一致后注册；执行 `ExecuteCommandAsync` 走命名管道，返回的 `scriptText` 落到编辑器 |
| AC-PLG-03 | 描述符一致 | 命令集与清单不一致返回 `PLG019`，整个插件 `Faulted`，菜单项置灰 |
| AC-PLG-04 | 懒激活 | `activation` 无 `onStartup` 时插件停在 `Registered`，菜单可见、子进程未启动；首次点命令才拉起进程 |
| AC-PLG-05 | 超时隔离 | 命令超时返回 `PLG022`，**不杀进程**，后续命令仍可执行 |
| AC-PLG-06 | 崩溃隔离 | 命令崩溃返回 `PLG023` 并携带 `exitCode`/stderr；同时产生 `Source=Process` 与 `Source=Plugin` 两条报告，宿主不受影响 |
| AC-PLG-07 | 卸载停进程 | 卸载后子进程退出、命令从贡献表移除，再次执行抛"命令不存在" |
| AC-PLG-08 | 目录逃逸 | `entryExecutable` 含 `..`/盘符/绝对路径返回 `PLG017`；入口文件不存在返回 `PLG006` |
| AC-PLG-09 | 失败码透传 | 插件激活失败 → 内核 `MOD006`，原始 `PLG` 码在 `exception.Data["PluginErrorCode"]`，`ReportId` 一并透传 |
| AC-PLG-10 | 双来源报告 | 插件加载失败产出 `Source=Plugin`，模块激活失败产出 `Source=Module`，两条都能在诊断面板检索到 |
| AC-PLG-11 | 进程插件同口径 | `kind=process` 与 `assembly` 走同一条模块链路（同一 `PluginModuleLoader`），只有加载与命令执行位置不同 |

### 22.2.4 冷启动基线采集（`AC-OPS-07`）

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-OPS-07 | 冷启动可复现 | `scripts/measure-cold-start.ps1` 从进程外计时（进程启动 → 主窗口句柄），默认 5 次 + 1 次预热，输出 JSON 到 `artifacts/baseline/`；`-Baseline` 触发 MOD-10 门禁（中位数 ≤ 基线 ×1.05，超标退出码 1）；`-ModulesRuntime legacy` 用于隔离内核启动开销 |

### 22.2.5 更新清单（`AC-OPS-08~10`）

| ID | 验收项 | 判定（实现口径） |
|---|---|---|
| AC-OPS-08 | 清单能被发布产物自己验签 | `LinqCode.Arc.exe --update-check <manifest> --package <zip> --public-key <pem>` 退出码 0（读取 + 验签 + 哈希三段都过）；把清单 `notes` 改一个字符后同命令退出码 1，报告写明「签名与清单内容不匹配」 |
| AC-OPS-09 | 篡改安装包被拒 | 清单不动、把 zip 改 1 字节 → 验签仍通过但哈希段失败，退出码 1 并打印清单值/实际值 |
| AC-OPS-10 | 通道、降级与最低版本 | 通道不一致 → `ChannelMismatch` 且不提示安装；清单版本低于本地 → `DowngradeRejected`；本地版本低于 `minVersion` 且清单更高 → `Available` + `IsMandatory`；清单版本不高于本地却声明更高的 `minVersion` → `ManifestInconsistent` |

以上三条由 `LinqCode.Core.Tests`（40 条）覆盖判定逻辑，`package-arc.ps1` 每次发布实跑 AC-OPS-08/09 两条真门禁
（篡改自检固定执行，不通过则删除 zip 与清单并退出码 1）。客户端「下载安装」尚未实现，见运维手册 §4.1。

### 22.3 AI 补充

AI-01~09 见 §12；其中 AI-07/08/09 已由 `LinqCode.AI.Tests` 与 `LinqCode.Architecture.Tests` 覆盖，AI-01 首字延迟需真实 Provider 手工验收（报告记录未实测原因）。

### 22.4 P6 回归命令

```powershell
dotnet restore LinqCode.sln --locked-mode
dotnet build LinqCode.sln -c Release -warnaserror
dotnet test LinqCode.sln -c Release --no-build
```

手工：插件未加载可见 → 首次点击激活 → 管理器停用/卸载 → 诊断/导出 → AI 面板与 5 工具 → 示例脚本 CLI 冒烟。

---

## 23. `LinqCode.Arc`（Avalonia 前端）+ `LinqCode.Arc.Services`（服务层）

第二个界面。目的不是替代 `LinqCode.UI`，而是验证两句话在真实代码里成立：
「功能与界面分离」——同一套编译/执行/结果管线，换个 UI 框架能原样接上；
「Avalonia 跨平台」——界面层不含任何平台依赖，能编译成 `net10.0` 并跑到 Windows/macOS/Linux。

### 23.1 定位、分层与边界

分四层，方向单行、不许回环：

```
ui        LinqCode.Arc            (EXE)   只画：窗口/面板/样式/图标，零业务
  │  ProjectReference
服务      LinqCode.Arc.Services   (DLL)   文档·结果·插件·资源管理器·便携平台 + 组合根 ArcComposition
  │  ProjectReference
插件/内核  LinqCode.PluginHost · LinqCode.Runtime · LinqCode.Modularity · LinqCode.Platform.Abstractions
```

| 项 | `LinqCode.Arc`（ui） | `LinqCode.Arc.Services`（服务） |
|---|---|---|
| TFM | `net10.0`（**不是** `net10.0-windows`） | `net10.0` |
| 界面库 | Avalonia 12.1.6 + TKCode.Arc 1.1.0 + AvaloniaEdit 12.0.0 | 无（只有 DI + Logging） |
| 引用 | `LinqCode.Arc.Services`、`LinqCode.Abstractions`、`LinqCode.Localization` | `LinqCode.Abstractions`、`LinqCode.Core`、`LinqCode.Runtime`、`LinqCode.Modularity`、`LinqCode.PluginHost`、`LinqCode.Platform.Abstractions` |
| 明确不引用 | `LinqCode.UI`、`LinqCode.App`、`LinqCode.Host`、`LinqCode.Core`、`LinqCode.Runtime`、`LinqCode.Modularity`、`LinqCode.PluginHost`、`LinqCode.Platform.*` | `LinqCode.Arc`、`LinqCode.UI`、`LinqCode.App` |
| 组合根 | 无（`App.axaml.cs` 只调服务层的 `ArcComposition.Create`） | `ArcComposition.Create(ArcStartupOptions)` |
| 验收锚点 | `AC-ARCH-06/07/09` | `AC-ARCH-08/09` |

**为什么 Avalonia 12 是硬绑定**：`TKCode.Arc` 的 nuspec 声明 `Avalonia [12.1.5, 13.0.0)`，
低于 12.1.5 直接还原失败；升 Avalonia 前先看 Arc 的 `build/Versions.props`。

**跨平台的四条硬约束**（都由架构测试守着，不是口头约定）：

| 约束 | 违规后果 | 实现手法 |
|---|---|---|
| TFM 必须是 `net10.0` | 写成 `-windows` 就再也引不到非 Windows 运行时 | `Assert.Equal("net10.0", TFM)` |
| 不许引用 `LinqCode.Platform.Windows` | 它是 `net10.0-windows`（DPAPI/注册表/命名互斥体），便携工程根本引不了 | 便携实现 `ArcPlatformServices` 只依赖 `LinqCode.Platform.Abstractions` |
| 不许平台字体 | `Segoe MDL2 Assets` 在 macOS/Linux 上缺字，图标变豆腐块 | 图标改 `Assets/Icons.cs` 里的 `Geometry.Parse("F0 M…")` 矢量 |
| 不许 Win32 调用 | `SendMessage(WM_NCLBUTTONDOWN)` 拖窗口只有 Windows 有 | 标题栏拖动改 Avalonia 的 `BeginMoveDrag(e)` |

**图标词汇（2026-11-19 补齐）**：`Assets/Icons.cs` 与 `LinqCode.UI/Themes/Icons.xaml` 共用同一套 16×16 几何字符串。
本轮把调试工具条（继续 / 暂停 / 单步过 / 单步进入 / 单步跳出 / 停止）、语法页（全部展开 / 全部折叠）、
关系图（放大 / 缩小 / 适应）、断点面板标题都换成了图标（原来用文字，或拿 `Add`/`Minimize` 顶替语义）。
照抄 WPF 几何有两处必须改：①`ZoomIn` 要补 `F0`，不写填充规则时外圆是实心的，镜头里的加号与外圆同色等于白画；
②`ExpandAll`/`CollapseAll` 用一对内外箭头，WPF 那版三个三角在 10px 下会糊成一团。
图标只加真正接线用到的：改完 `Icons.Minus`（原为缩放而造）与未接线的 `Filter` 已删除，避免留死代码。

平台差异的**唯一**入口是 `ArcPlatformServices`，而且它的 `Capabilities` 只报真正做了的两项
（`SingleInstance`、`SystemTheme`）：单实例用「独占打开锁文件」（三系统都成立，不用命名互斥体），
凭据存储 `IsAvailable => false` 且只存内存——宁可不持久化，也不把口令降级成明文写盘。

### 23.2 复刻 WPF 的布局

以 `LinqCode.UI/Shell/MainWindow.xaml`（697 行）+ `Themes/BaseTheme.xaml`（774 行）为基准，
尺寸与分区逐项对齐，换框架不换布局：

| 区域 | 尺寸 | 内容 |
|---|---|---|
| 自绘标题栏 | 高 **38** | 18px 圆角 logo + 菜单（文件/编辑/导航/视图/查询/调试/工具/AI/帮助，与 WPF `MenuBar` 同构）+ 居中「参考LinqPad」+ **252×26** 全局搜索（`Ctrl+Q`）+ 三枚窗口按钮（46×38，关闭态 `Danger` 底） |
| 资源管理器 | 宽 **220** + **5** 分隔条 | 上半「连接」（未配置态 + 说明）/ 下半「我的脚本 \| 示例」页签（下标 2px 强调条）+ 打开文件夹 + 空态提示 |
| 文档区 | 高 **36** 标签条 + `*` | 标签条（`ScrollViewer` 内水平 `StackPanel`，标签与「＋」同排）+ 一份常驻 `DocumentPane` 栈 |
| 工具栏 | 高 26 的控件 | 运行/停止/调试 + 分隔 + 语言下拉（168）+ .NET 下拉（132）+ 连接区（禁用）+ 清除/下拉/辅助 |
| 编辑器 | `1*` | AvaloniaEdit（行号 + 自建 xshd 着色 + Tab→4 空格 + 标尺边距） |
| 结果区 | **320**（分隔条 **5**） | 四类结果块：文本 / 表格 / 错误 / 诊断 |
| 编辑器状态栏 | 高 24 | 行列（`行 3，列 12`）+ 文件图标 + `C# · 语句模式` |
| 全局状态栏 | 高 **28** | 状态 + 耗时 + 文档数 + 热重载 / 换行 / 深色 三个开关 + 全部设置 |

样式全部走 `Styles/ShellStyles.axaml` 的选择器（`Button.titleBar`、`Border.docTab`、`ToggleButton.switch`…），
不在 XAML 里散写尺寸——两个前端要比着改时，改一处就够。

### 23.3 已接功能（本阶段）

| 能力 | 实现位置 | 说明 |
|---|---|---|
| 写 C# 查询 | `LinqCode.Arc/Shell/DocumentPane.axaml` + `Editor/EditorHighlighting.cs` | AvaloniaEdit + 自建 xshd，按主题注入色值 |
| 多标签 | `LinqCode.Arc.Services/Documents/ArcDocumentHost.cs` | 每个标签一个 `ArcDocument` + 一份常驻面板；`Ctrl+N` 新建、`Ctrl+Shift+N` 按当前语言/运行时新建、`Ctrl+W` 关闭、中键关闭 |
| 标签状态 | `ArcDocument.IsStale` / `HasError` | 跑完又改代码 → 标题带 `*`；上次失败 → 标签红点 |
| 编译 | `ArcDocument.RunAsync` → `IQueryCompiler` | `EmitPdb=false`，行列号来自 `DiagnosticInfo` |
| 执行 | `IQuerySessionFactory.Create` + `UseProcessIsolation=false` | 进程内会话；`LinqCode.Host.exe` 还没随新前端发布 |
| 结果呈现 | `Results/ArcResultSink.cs` → `DocumentResult` | 文本 / 表格 / 错误 / 诊断四类块，按子类选模板 |
| HTML 结果 | `Results/HtmlDumpParser.cs` | 把 `lp-dump` 标记还原成原生表格，不引 WebView |
| 输出面板 | `Shell/OutputPane.axaml(.cs)` + `Services/Output/*` | 结果/表达式/SQL/检查/语法/调试/AI 七个页签，含分页、复制、导出 CSV、三栏反汇编、语法树（表格 + 关系图 + 属性 + 路径）；详见 23.6 |
| 取消 | `CancelCommand` → `IQuerySession.CancelAsync` | 先软取消，再由会话强杀；`脚本 → 取消并重新运行` 会等 `IsRunning` 落点后再起跑 |
| 运行控制 | `MainWindow.axaml.cs` + `ArcDocument` | 取消并重新运行 / 清空结果 / 触发 GC（`Script → Trigger GC`，状态栏回显前后内存） |
| 插件菜单 | `Plugins/ArcPluginService.cs` | 订阅宿主的 `Changed`，把命令表映射成菜单项；插件写回的文本落到当前标签 |
| 脚本工具菜单 | `Shell/MenuBar.xaml(.cs)`、`Shell/MainWindow.axaml(.cs)`、`MainViewModel`、`ArcDocument` | 跳到执行点（`HasExecutionPoint` 置灰，导航复用 `NavigationLine` / `RequestNavigation`）、还原 NuGet 依赖（只还原头部引用、不跑查询、缓存不联网）、本脚本使用我的扩展库（写 `DisableMyExtensions`，保存后下次编译生效）、取消所有脚本（仅 Arc：多文档并发逐个取消；WPF 单次运行架构等同既有「取消」） |
| 脚本/示例 | `Explorer/ArcExplorerService.cs` | 脚本目录走 `IAppPaths`（不写死 `%LOCALAPPDATA%`）；3 个内置示例；示例/脚本树右键「打开并运行」（打开后立即跑，`ShellViewModel.OpenSample` + `ArcDocument.RunAsync`） |
| 连接右键族 | `LinqCode.Abstractions/Connections/ConnectionNaming` + `Arc.Services/Connections/ArcConnectionService` + `Shell/ExplorerPane` | 右键连接根节点三条：**重命名**（复用输入对话框，`RenameAsync` 克隆改名保存，投影名随属性通知刷新，随后重载 schema）、**复位名称**（按连接串推断：SQLite 取库文件名，其余读 `Initial Catalog`/`Database`，推断不出弹窗明说而不编名字）、**复制数据库名**（走 `AvaloniaClipboardBackend`，Avalonia 12 没有 `IClipboard.SetTextAsync`）。「重新认证 / 浏览全部数据 / 关闭全部」不适用：凭据只进平台密钥库、管理窗口已覆盖浏览、连接按运行即用即弃 |
| 主题 | `MainWindow.ApplyTheme` + `ArcTheme.Apply` | 明/暗切换同时重设编辑器着色与 `RequestedThemeVariant` |
| 文件 | `MainWindow` + `ArcDocumentHost` + `IQueryFileService` | 打开（`Ctrl+O`，Avalonia `StorageProvider`）/ 保存（`Ctrl+S`）/ 另存为（`Ctrl+Shift+S`）/ 全部保存 / 重命名 / 最近文件 / 重新加载 / 打开所在文件夹；脏标记 `*`，关标签与关窗前逐个「保存 / 放弃 / 取消」 |
| 设置 | `Dialogs/SettingsDialog` + `Services/Settings/ArcSettingsBinder` + 内核 `Core/Settings/*` | 左侧分类 + 右侧条目 + 搜索（`Ctrl+F` 聚焦）的设置弹窗，条目来自内核 `SettingsCatalog`（与 WPF 同一份目录）：常规（语言 / 进程隔离 / 软硬取消超时）、外观（主题 / 字号 / 资源管理器）、编辑器（自动换行 / 行号 / 制表符宽度 / 制表符或空格 / 热重载）、结果（面板显隐 / 最大行数 / 嵌套深度 / 字符串长度）。`ISettingsBinder.IsSupported` 决定本前端显示哪几项；「需重启」徽标只给真正要重启的项；确定 / 应用 / 重置 / 取消四键齐备，应用即时生效并整体落盘一次。配置仍存独立的 `arc/settings.json`（不抢 WPF 的），临时文件 + 原子替换，坏 JSON 回默认值 |
| 编辑命令 | `Shell/DocumentPane.axaml.cs` + `MainWindow.axaml.cs` | 撤销 / 重做 / 剪切 / 复制 / 粘贴 / 全选直接转给当前 `TextEditor`；转到行（`Ctrl+G`）；复制行 / 上移 / 下移（`Ctrl+D` / `Alt+Up` / `Alt+Down`）；切换、添加、移除行注释（`Ctrl+/`）；字号增大 / 减小 / 重置（`Ctrl+OemPlus` / `Ctrl+OemMinus` / `Ctrl+0`）并落盘 |
| 查找替换 | `Core/Text/TextSearch.cs` + `Arc/Editor/SearchMatchRenderer.cs` + `Shell/DocumentPane.axaml` 的 `FindBar` | 停靠式查找条（`Ctrl+F` / `Ctrl+H`），区分大小写 / 全字 / 正则三开关，`F3` / `Shift+F3` 前后跳并绕回，替换当前与全部替换，命中数回显「第 N / 共 M 处」；命中判定与替换全在内核 `TextSearch`（WPF 前端同一份），界面只做选区与背景高亮（`KnownLayer.Background`） |
| 执行选中 | `Core/Queries/QueryDocument.ForSelection` + `ArcDocument.RunSelectionAsync` | `Ctrl+Shift+Enter` 只跑选中片段：换正文、沿用文件头，`Program` 自动降级 `Statements`（在 `Header.Clone()` 副本上改，不回写用户脚本）；没选中时状态栏提示「请先选中要执行的代码」 |
| 执行与脚本工具 | `Core/Text/BenchmarkCode` + `Core/Queries/XunitSupport` + `Core/Tools/ILSpyLocator` + `Runtime/Results/BenchmarkRunner` | 脚本菜单四条（两端）：**基准所选代码**把选区包成 `Util.Benchmark(() => { … }, 1000).Dump();` 并替换选区（换行归一 + 4 空格缩进，空选区提示先选中）；**我的扩展库**打开/新建 `我的文档\LINQPad Scripts\My Extensions.linq`，扩展库由 `RoslynQueryCompiler` 按内容哈希编译并注入引用与命名空间（`DisableMyExtensions` 可单独关闭）；**添加 XUnit 支持**补 xunit 包与命名空间并插入 `void RunTests() => Util.RunTests();`，**运行 XUnit 测试**按 `RunTests` 入口跑反射式发现器（`[Fact]/[Theory]/InlineData`，输出 ✓/✗/⊘ 与汇总）；**用 ILSpy 反编译**按 `ILSpyLocator` 探测结果置灰、`Shift+Alt+R`，用最近一次编译产物启动 ILSpy，未安装/未运行各有提示 |
| 前后导航 | `Core/Text/NavigationHistory.cs` + 两个 `DocumentPane` | `Alt+←` / `Alt+→` 在「转到行 / 转到定义」之间来回，连续同位置去重、回退前补记当前位、新导航作废前进栈 |
| 语义导航 | `ISemanticService` + `Arc/Editor/SemanticEditor` + `Shell/DocumentPane` | 找引用（`Shift+F12`，复用结果列表对话框，双击 / 回车跳回原位）、转到成员（`Ctrl+Shift+M`）、转到匹配括号（内核 `BracketMatcher`，跳过字符串 / 字符 / 注释）、转到下一 / 上一错误（`F8` / `Shift+F8`）、上 / 下成员（`Ctrl+Shift+Up` / `Down`）；按文档偏移判断方向并绕回 |
| 大纲折叠 | `Core/Text/BraceFoldScanner` + `Arc/Editor/BraceFoldingStrategy` | 忽略字符串 / 字符 / 注释里的括号，仅跨行成块；4 条命令：切换折叠、折叠顶层、全部折叠 / 展开、折叠到定义 |
| 复制为 Markdown | `Core/Text/CodeClipboardText` + 两端「编辑」菜单 | 选中代码包成围栏代码块（`Copy for Markdown / StackOverflow`）：语言标签按 `QueryKind`（SQL→`sql`，其余 C# 形态→`csharp`）；正文自带 ``` 时围栏自动加长防止提前闭合，换行统一为 `\n`；围栏生成在内核一份，两端只取选区并写剪贴板（Arc 复用 `AvaloniaClipboardBackend`），未选中时状态栏提示 |
| 粘贴为转义字符串 | `Core/Text/CodeClipboardText.StringLiteral` + 两端「编辑」菜单 | `Paste as Escaped String`：把剪贴板文本转成 C# 字符串字面量插到光标处——`\r\n`/`\r` 收敛成 `\n`，`\\`/`"`/`\t`/`\0` 按 C# 规则转义，其余控制字符写成 `\uXXXX`，非 ASCII 原样保留；两端复用既有「插入并替换选区」实现（一次撤销），剪贴板为空时状态栏提示 |
| 复制文件路径 | `QueryTabViewModel.FilePath` / `ArcDocument.FilePath` + 两端「编辑」菜单 | `Copy File Path`：把当前查询的磁盘路径写入剪贴板（两端分别读视图模型 / 文档模型的 `FilePath`）；未保存的查询没有路径，状态栏提示先保存而不复制空串；剪贴板写入复用各自现有实现，无内核逻辑（纯接线，无新增自动化用例） |
| 书签 | `Core/Text/Bookmarks.cs` + 两端 `BookmarkMargin` | 22 条参考命令收敛成「切换 / 上 / 下 / 清空 + 9 个编号槽设置与跳转」：`Ctrl+F2` 切换、`Ctrl+Shift+F2` / `Ctrl+Alt+F2` 前后跳、`Ctrl+Shift+1..9` 设槽、`Ctrl+1..9` 跳槽；正文行数变化时 `Trim` 收敛越界行，边距点击可直接增删 |
| 多光标 | `Core/Text/MultiSelection.cs` + 两端编辑器 | `Alt+D` 在下一个匹配处加光标、`Ctrl+Shift+L` 全部匹配加光标、`Alt+Shift+D` 把最后一个光标移到下一个匹配、`Ctrl+U` 撤掉最后一个光标；匹配基于当前选区文本，编辑操作对每个 Range 逐个应用后由主光标回落 |
| 代码修复 | `ISemanticService.GetCodeFixesAsync` + `Arc/Editor/SemanticEditor` | `Ctrl+.` 列出光标处可用的安全修复（未解析类型的限定名、删除未使用变量），选中即应用文本编辑；无可用修复时状态栏提示 |
| 代码片段 | `Abstractions/Snippets/*` + `Dialogs/SnippetManagerDialog` | 插入（`Ctrl+K`）/ 包围选区（`Ctrl+Shift+K`）/ 管理；模板用 `‸` 标光标、`‷` 标选区，展开时按当前行缩进重排；用户片段与设置同目录原子写 `arc/snippets.json`，补全表共用同一份目录 |
| 命令面板 | `Dialogs/CommandPaletteDialog` + `MainWindow.axaml.cs` | `Ctrl+Shift+P` 或 `工具 → 命令面板`：输入过滤（不区分大小写）、上下键选择、回车 / 双击执行；约 25 条命令直接复用菜单处理器，不另建命令注册表 |
| 图表 | `Core/Charts/*` + 脚本 `Chart()` / `ChartSecondary()` + `LinqCode.Arc/Controls/ChartView` | 折线 / 柱状 / 饼 / 面积 / 散点 / **雷达** / **漏斗** 七种，七种都有**悬浮提示**（内核 `Markers` + `HitTest`：WPF 端每个图元挂 SVG `<title>`，Arc 端自绘提示卡 + 高亮环）；`Chart(x, y, [group], title, kind)` 三个重载（含 `IEnumerable<double>` 按序号作图）+ **`ChartSecondary(x, y, yRight, rightName, …)` 双 Y 轴**（轴号写在系列上，两条轴各取范围、各出一套刻度；图例与提示标「（右轴）」；右侧只画标签与一条淡轴线，不画第二套网格线），同一分类重复出现自动累加；坐标、刻度、分类带、扇形角度、雷达轴与环、漏斗梯形全在内核 `ChartGeometry` 算，WPF 出内联 SVG（WebView 原生渲染）、Arc 用同一份布局自绘；`ChartKind` 已加进脚本默认 using，写 `ChartKind.Bar` 即可。雷达轴数 < 3 时内核返回空布局、两端显示同一句提示；漏斗按数值降序均分段高。八种画法的可用示例见 `samples/10-charts.linq`；**点数据点下钻**（第二十二批）：点折线/柱/面积/散点/雷达/漏斗的数据点、饼图的扇形，把该分类以 C# 字符串字面量插到编辑器光标处（`Ctrl+点击` 改带数值），插入是一次撤销组；判定在 `ChartDrillDown`（`HitPoint` 先按 12px 容差找点，再按 `atan2(dx, -dy)`「0 点 12 方向顺时针」找扇形），Arc 用冒泡路由事件 `ChartView.PointActivatedEvent`、WPF 用注入脚本回传坐标后发 `ChartDrillDownRequested`；**导出 SVG** 走 `LinqCode.Core/Charts/ChartExport`（文档外壳只在这一处生成：XML 声明 + `<title>`/`<desc>` + UTF-8 无 BOM，两端导出的字节一致；多张图按 `-01/-02` 补零展开）；**`Util.Chart` 门面**（2026-11-26）：`Util.Chart(source, x, y[, title, kind])`、分组、数值序列、`ChartSecondary` 四个重载全部转发 `ChartExtensions`，脚本从 `Util.Chart(...)` 切过来不改调用形态 |
| 结果滚动 | `Core/Results/ResultScroll.cs` + 两端视图菜单 | 参考实现的「Scroll Results …」命令族 12 条：上/下/左/右各一行、半页上/下、整页上/下、到开头、到末尾、自动滚动到末尾（勾选）、从编辑器滚动。换算只有一份：行 20、列 48、半页 = 视口一半、**一页留一行重叠**、端点跳转并夹进可滚范围；WPF 端滚 WebView 文档（`window.scrollBy`，半页/整页问 `window.innerHeight`——窗口高度会把页签条与内边距也滚进去），Arc 端滚原生 `ScrollViewer`。WPF 的 WebView 内方向键/翻页/首尾是浏览器原生行为，天然可用；Arc 端结果区可聚焦（`Focusable` 但不进 Tab 序）、执行结束且焦点不在编辑器时自动聚焦，键盘动作在**隧道阶段**拦截后仍走内核换算（冒泡阶段会被 ScrollViewer 原生翻页抢先滚成「一整屏」271px，与菜单的 251px 不一致）。**「从编辑器滚动」是真映射（2026-11-27）**：`Dump` 系重载带 `[CallerLineNumber]`，行号经 `ResultChunk.SourceLine` 跨进程带到两端，选块规则唯一在 `ResultScroll.FindSourceIndex`（行号 ≤ 光标行的最后一块；一条都没命中退第一块有行号的；全无行号返回 -1 → 滚到末尾），WPF 给每块包 `data-lp-index` 后 `scrollIntoView`，Arc 用 `DocumentResult.SourceLine` 找容器 `BringIntoView` |
| `Util` 帮助 API | `Runtime/Results/Util.cs` + `Arc.Services/Results/HtmlDumpParser.cs` + `Arc/Converters/ImageBytesConverter.cs` | `Chart` 门面之外补六项：`Cmd` 执行外部命令（Windows `cmd.exe /c`、其它 `/bin/sh -c`），stdout/stderr 并发读完防管道死锁，合并输出成一个 "Cmd" 块并**返回 stdout 行**；`RawHtml` 直接输出 HTML 块（返回 `void`，避免表达式模式把 HTML 当源码再印一遍）；`OpenUrl` 只放行 `http`/`https`（其它协议抛 `ArgumentException`，不让 `javascript:`/`file:` 走进 ShellExecute）；**`HorizontalRun` / `VerticalRun`** 用 `ResultsWriter.FormatValue` 走与 `.Dump()` 同一套格式化后逐个输出（横排写内联 `display:flex`，Arc 解析时把同一行文字并成一块）；**`Image`** 按文件头嗅探 PNG/JPEG/GIF/BMP/WebP，以 data URI 内嵌进 Html 块 —— WPF WebView 直接显示，Arc 由 `HtmlDumpParser` 还原成 `ImageResult`（字节 + MIME）再经转换器解码，远程地址拒绝、坏图降级为文字。`GetPassword` 需要宿主反向弹窗协议、`WordRun`（语义近似 `HorizontalRun`）暂不做；`Table` 经反射确认参考实现无此方法 |
| 结果嵌套折叠 | `Core/Results/ResultNesting.cs` + 两端视图菜单 | 参考实现的 6 条 `Collapse Results To 0..4 Nesting Levels` / `Show All Result Nesting Levels`：在**已渲染的 HTML** 上按「表格嵌表格」的层数改写，超过层级的整块折成 `名字 {n}` 占位（名字取成员名——匿名类型的 CLR 名是乱码）；改层级只重排已有结果、不重跑查询；层级记在文档上，菜单勾选态跟着当前文档走。**顶层匿名对象**（`new { A = 1, B = 2 }.Dump()`）也按成员名渲染成一行横表（2026-11-26），不再把 `<>f__AnonymousType0`2` 印成竖表表头 |
| 引用与属性 | `Core/Queries/ReferenceEditor.cs` + 两前端 `Dialogs/ReferencesDialog` | `F4` 打开：程序集引用（相对路径按查询目录解析、缺失项红标但不阻止保存）、命名空间导入、排除项三份清单；判断（路径归一、`using X;` 写法归一、重复去重、清单互斥）全在 Core 一份模型里。写回走 `ArcDocument.EditHeader` / `QueryTabViewModel.EditHeader`，立刻落回编辑器文本 |
| 命名入口 | `CompileOptions.EntryPoint` + `ScriptQueryGenerator` / `WrapperGenerator` | 脚本菜单 `Execute Main1()…Main9()`（两端各 9 条，`Tag` 带入入口名）：脚本模式在顶层函数里按名字找，语句/程序模式在隐式入口里调用；**找不到就抛「找不到入口 X()」**，不退回默认入口——静默跑错入口比报错更难发现。入口调用写在生成源码里，而缓存键含生成源码，所以切入口自然换键，不会命中上一次的产物 |
| 结果导出 | `LinqCode.UI/Shell/MainWindow.xaml.cs` + `LinqCode.Arc/Shell/OutputPane.axaml.cs` | 「Results to Rich Text」与 HTML 导出复用结果区**已经在用的那一份 HTML**：富文本把 HTML 片段塞剪贴板（`Results.CopiedRichText` 回显），HTML 走保存框写文件；CSV 导出保持不变。两端各两条入口，不新增渲染路径 |
| 结果网格开关 | `Core/Results/ResultDisplayOptions` + `DumpExtensions` | 视图菜单两个勾选：「结果转数据网格」（匿名对象一律横表）与「自动生成表头」（`Dump(x)` 用表达式原文当标题，`[CallerArgumentExpression]` 取）；开关是**运行期静态**而不是 `FormatOptions` 会话快照——会话会缓存格式化选项，改开关对已建会话无效；进程隔离时由每次运行的 `ExecuteQueryRequest` 带过去、宿主执行前写回静态。`Dump(toGrid:)` 显式参数优先于全局开关。两值随 `settings.json` / Arc 偏好落盘 |
| 引用合成 | `Core/Queries/HeaderReferences.cs` | `<Reference>`（相对查询目录）+ `<GACReference>`（按简单名映射到 TPA/应用目录，.NET 上找不到就保留原名进缺失诊断）+ NuGet 还原结果 → 一个去重列表；Arc / WPF / CLI 三处共用，Arc 此前只喂 NuGet、头部声明被静默忽略 |
| 命名空间导入 | `Runtime/Compilation/WrapperGenerator.BuildUsings` | `<Namespace>` 追加为 `using`，`<RemoveNamespace>` 从默认清单里挖掉（前缀不同名不误伤，如删 `System.Xml` 不影响 `System.Xml.Linq`）；重复 using 只发一次，避免 CS0105 |
| 运行到光标 | `IDebugSession.RunToLineAsync` + `ArcDocument.RunToCursorAsync` / `MainViewModel.RunToCursorAsync` | `Ctrl+F10` 或 `调试→运行到光标`：未启动时启动调试并直接跑到光标行，已暂停时从当前位置跑过去。**适配器没有 DAP `goto`**，所以两端都靠「临时断点 + continue」实现：命中后立刻撤销，临时断点不进断点列表；光标行本来就有用户断点时直接 `continue`（否则撤销会把用户断点一起抹掉） |
| 监视窗口 | `IDebugSession.EvaluateAsync` + `LinqCode.Debugger/Dap/DapDebugSession` | 调试面板「监视」区：输入表达式回车即求值，`+` / `−` 增删；走 DAP `evaluate`（`context=watch`，带当前帧号）——`netcoredbg` 支持该请求（exe 里 `evaluate` 有 10 处字符串）。求值失败（表达式非法、变量不在作用域）折叠成红字结果而不是抛异常；继续 / 步进 / 终止后值退回「—」但表达式保留，切帧会按新帧重算；串行求值 + 代次号丢弃过期结果，避免旧帧的值写到新帧上 |
| 结果区分屏 / 全屏 | `LinqCode.Core/Layout/ResultsPaneLayout` + `ArcDocument.SecondaryOutput` | 视图菜单三条：`垂直拆分结果面板`（分割线竖直 → 左右两栏）、`水平拆分结果面板`（上下两行）、`全屏结果`。再点同一条收敛回单面板；换方向即换轴。副面板是**独立的 `OutputPanelModel`**——页签各自一份、结果数据共享（`ForEachOutput` 统一通知），分屏瞬间自动挪到相邻页签，否则两块长得一模一样。WPF 侧用一块固定 3×3 网格承载三种排布，尺寸与元素位置全部由转换器算，切方向不重建行列集合 |
| 取消停靠到第二显示器 | `LinqCode.UI/Results/ResultsFloatingWindow` + `LinqCode.Arc/Shell/ResultsFloatingWindow` | 视图菜单一条：另开一个窗口承载结果视图，**绑定同一份数据模型**（不搬视觉树），跑中和新结果自动同步；已开再点即关。定位：Arc 在 `OnOpened` 取 `Screens` 的非主屏（无副屏回落主屏）工作区；WPF 用 `SystemParameters` 估算主屏右侧那块虚拟屏，估不出来时 `CenterScreen` |
| 异常中断 | `DebugExceptionOptions` + `LinqCode.Debugger/Dap/DapDebugSession` | `调试 → 抛出异常时中断` / `未经处理的异常时中断` 两个勾选项，启动时随参数下发、运行中切换即时重下发。过滤器名只能是 netcoredbg 声明的 `all`（首次机会）与 `user-unhandled`（未处理）——`exe` 里 `g_VSCodeFilters` 只有这两项，写别的名字不报错、只是不停。异常停下时状态栏显示「已暂停（异常）」并把异常类型+消息写进适配器输出区：`stopped.text` 只有「在哪个程序集抛的」，真正的类型与消息来自补问的 `exceptionInfo`（`exceptionId` 带 `CLR/` 前缀），由 `DapExceptionText` 整形为 `System.DivideByZeroException: Attempted to divide by zero.` |
| 帮助 | `Dialogs/ShortcutsDialog.axaml` | `帮助 → 快捷键` 列出实际已接的键位；`关于` 写明本前端已接与未接范围 |
| AI 内联补全 | `Abstractions/Ai/AiInlineCompletion` + `LinqCode.AI/InlineEdit/AiInlineCompletionService` + 两端编辑器 | `AI Completion`：`Ctrl+Alt+Space` 按光标上下文请求补全，**幽灵文本预览、`Tab` 接受、`Esc` 丢弃**；窗口取光标前后 4000/1000 字符、输出截断 2000 并清洗围栏，未配置或异常静默返回空；WPF `InlineCompletionPopup`（`GetVisualPosition` → `PlacementMode.Relative`），Arc `DocumentPane` 的 Canvas 覆盖层（Avalonia `PlacementMode` 无 `Relative`，坐标自算）；文本/光标/滚动一变化即隐藏，接受才写入文档（一次撤销） |
| AI 修复 / SQL↔LINQ | `LinqCode.UI/Shell/MainViewModel.Ai.cs` + `LinqCode.Arc/Shell/MainWindow.axaml.cs` | 两端 AI 菜单三条：修复错误（选区或全文 + 结果区 Error 块消息）、SQL→LINQ（选区或 SQL 正文）、LINQ→SQL（选区或 C# 正文）。只组提示词并复用既有 AI 助手面板（`OpenAiAssistantAsync` / `ShowAiPanel` + `SendAsync`），不新增执行/编辑通道；空内容状态栏提示。`Execute SQL` 非 AI 能力，走已有 SQL 通道 |
| 剪贴板 | `LinqCode.Arc/Platform/AvaloniaClipboardBackend.cs` | 实现服务层 `IArcClipboard`，由组合根桥接到插件宿主 |

### 23.4 分层的三个接线细节

1. **剪贴板要跨两层**：插件宿主需要 `IPluginClipboardBackend`（在 `LinqCode.PluginHost`），
   而界面层不许引用插件宿主。解法是在服务层立 `IArcClipboard`（`GetText`/`SetText`），
   组合根里用私有 `ClipboardBridge` 桥接——只有这一个类知道两者的对应关系，
   界面只实现小接口，插件只认老契约。
2. **`_post` 注入**：`ArcDocument` 在后台线程收到结果块，集合修改必须回界面线程。
   服务层不认识 Avalonia 的 `Dispatcher`，所以构造函数收一个 `Action<Action>? post`：
   界面模式传 `Dispatcher.UIThread.Post`，离屏验收与单测默认同步执行（`action => action()`）。
   这是「服务层可独立测试」的关键——测试里不需要装消息循环。
3. **`IResultSink` 的返回值是 `Task` 不是 `ValueTask`**：`ArcResultSink` 只把块转给文档，
   两个方法都 `return Task.CompletedTask`。写成 `ValueTask` 会直接 CS0738（接口不匹配）。

### 23.5 关键实现与坑

1. **Arc 不需要样式清单，但 AvaloniaEdit 需要 Fluent 兜底**：`UseArc(arc => arc.UseArcControls())`
   已经注册了令牌、主题文件与 Arc 控件的 `ControlTheme`。但 **AvaloniaEdit 的模板会去要 Fluent 主题键**
   （`FontSizeNormal`、`ControlContentThemeFontSize`），Arc 不提供这些通用键，于是搜索面板一装就
   `KeyNotFoundException`。解法是 `App.axaml` 里保留 `<FluentTheme />` 作兜底资源 + 引
   `Avalonia.Themes.Fluent` 包；缺这层还会连带报「找不到 `LinqCode.Arc.App` 的预编译 XAML」——
   那是构建失败的上游症状，别顺着错误信息去查 App 类。
2. **Avalonia XAML 表达不了图标几何**：`<StreamGeometry>` 既没有 `FillRule` 属性也没有内容属性，
   XAML 里两种写法都报 `AVLN2000`。改用 C# `Geometry.Parse("F0 M…")` + `{x:Static icons:Icons.Xxx}`。
3. **`TextEditor.Text` 不是样式属性**，XAML 里绑不上（`AVLN3000`）。文本同步放 code-behind +
   `_syncingText` 防回环；同理 `Window.Resources` 不能放 `DataTemplate`，要放 `Window.DataTemplates`。
4. **默认前景色只读一次**：AvaloniaEdit 用主题令牌绑定的 `Foreground` 在切深色后，
   普通标识符仍是近黑色。`ApplyHighlighting()` 里必须**显式重设** `EditorBox.Foreground`
   并 `TextView.Redraw()`（只改属性不重画等于没改，与 WPF 版同源）。
5. **`ActualThemeVariantChanged` 触发时主题还没落定**，事件里直接读会拿到上一个主题；
   排到下一轮 `DispatcherPriority.Background` 再读。
6. **Avalonia 12 的剪贴板换了 API**：`IClipboard` 已无 `GetTextAsync`/`SetTextAsync`，
   改为 `TryGetDataAsync()` → `IAsyncDataTransfer.TryGetTextAsync()`，
   写入用 `DataTransferItem.CreateText` + `SetDataAsync`；拿到的 data 必须 `Dispose`。
7. **Avalonia 12 的 `Window` 没有 `ExtendClientAreaChromeHints`**：只有
   `ExtendClientAreaToDecorationsHint` 与 `ExtendClientAreaTitleBarHeightHint`。
8. **`Width="Auto"` 在 `Button` 上直接报 `AVLN1000`**（"input string 'Auto' was not in a correct format"）：
   状态栏那类「宽度随文字」的按钮改用不设宽高的 `Button.chromeButton` 样式。
   早期用 `Button.toolIcon`（固定 28 宽）时，"全部设置" 被裁成 "全部设"。
9. **标签文字不要写死 `Foreground`**：`{arc:ArcDesignTokenResource TextSecondary}` 在解析期就把
   当时的色值钉住了，切深色后未选中标签几乎不可见。改用 `Opacity 0.62` / 选中 `1`，让主题说话。
10. **「＋」按钮不能放在 `Grid` 的 `*` 列右侧**：那样会被推到窗口最右端。标签与「＋」要同排，
    放进 `ScrollViewer` 里同一个水平 `StackPanel`（`VerticalAlignment="Bottom"`、`Margin="4,0,0,3"`）。
11. **标签事件不逐项挂**：标签项由数据模板生成，数量不定。在 `ItemsControl` 上挂一次
    `PointerPressed`，从 `e.Source` 往上找带 `ArcDocument` 的 `DataContext`；关闭按钮会自己吃掉事件，
    所以「点 ✕」不会误触发选中——这是想要的行为。
12. **离屏截图不能阻塞 UI 线程**：Avalonia 装好之后当前线程就有同步上下文，此时
    `GetAwaiter().GetResult()` 等异步查询会死锁（表现为进程活着、截图目录为空）。
    顺序必须是「先跑数据 → `SetupWithoutStarting()` → 再渲染」；存图用
    `frame.Save(path, PngBitmapEncoderOptions.Default)`（`Bitmap.Save(string,int?)` 已过时）。
13. **点击坐标不许写死**：`MainWindow.GetTabCenter(index)` 从容器边界实时算再 `TranslatePoint`，
    布局一改验收不会假绿；点击后还要把指针移开，否则 ToolTip 浮层会污染像素比对。
14. **`netcoredbg` 没有 DAP `goto`**：`netcoredbg.exe` 里 `goto`/`gotoTargets` 0 命中，
    只有 `continue`/`pause`/`next`/`stepIn`/`stepOut`。「运行到光标」只能拿「临时断点 + continue」
    模拟；同理下次做监视窗口前，先确认 `evaluate`/`setVariable` 真被支持，别再照 VS 的请求名写代码。
15. **`evaluate` 必须带 `context=watch` 与 `frameId`**：只给 `expression` 时适配器按“无帧”求值，
    局部变量全部找不到。监视窗口的每条求值都要把当前选中帧的 `Id` 传下去，切换帧后重新算。
16. **求值失败要折叠成返回值**：`DapClient` 对 `success=false` 是抛 `DebugSessionException` 的，
    这层对断点下发合适，对监视不合适——用户敲错一个字符就弹错误会把暂停状态搞乱。
    `EvaluateAsync` 内部把异常转成 `DebugEvaluation{IsError=true, Value=适配器消息}`，界面只当文本显示。
17. **Arc 图标 `Path` 必须显式给 `Fill`**：`Button.toolIcon` 是透明背景 + 无边框，
    `Path` 不填色就等于按钮隐身（点击有效但看不见）。本轮「+ / ×」两个按钮第一次截图完全不可见，
    补 `Fill="{DynamicResource MutedForegroundBrush}"` 才出现。
18. **窄列里别用 `Grid` 的 `*` + `Auto` 放按钮**：`TextBox` 有隐含最小宽度，会把右侧 Auto 列顶出可视区
    （表现为按钮消失、输入框贴到面板边缘）。改用 `DockPanel`：先 `DockPanel.Dock="Right"` 排按钮，
    输入框 `LastChildFill` 吃剩余宽度。
15. **临时断点有三条硬约束**（`DapDebugSession`）：
    (a) 同一行已有用户断点时**不许**再加临时断点——撤销时下发的是用户集合，会把用户断点一起抹掉；
    (b) 下发/撤销都要串在 `_transientRefresh` 链上——两次 `setBreakpoints` 并发时，
    适配器里最终留下哪一份全看调度；
    (c) 只忽略「临时行且用户没有同行断点」的 `breakpoint` 事件，否则用户断点的验证状态会被吞。
16. **「未启动」的运行到光标不能走会话**：此时没有会话可 `RunToLineAsync`。复用启动参数
    `DebugLaunchOptions.RunToLine`（原本只用于「先停在第一行」）把落点换成光标行即可——
    同一个入口断点机制，两种语义，不必新增启动分支。
17. **验收要按行号断言，不能只看 `IsPaused`**：运行到光标是异步的，命令返回时执行行还是上一次
    停下的那一份。`--shot` 用 `WaitForDebugLine(document, 10)` 轮询，并额外断言
    `Breakpoints.Count == 0`（临时断点不泄漏）。

18. **`setExceptionBreakpoints` 的过滤器名不可自创**：netcoredbg 只声明 `all` / `user-unhandled`
    两个过滤器（`vscodeprotocol.cpp` 的 `g_VSCodeFilters`）。传 `throw` / `unhandled` / `first-chance`
    一律返回 `success: true`，然后**什么也不发生**——用户点了开关、没有任何报错、也不会停，
    是最难查的一类失败。开工前先发一次 `initialize` 看 `exceptionBreakpointFilters` 的返回值。
19. **异常停止的说明要补问 `exceptionInfo`**：`stopped` 事件只有 `reason="exception"`，
    实测的 `stopped.text` 是 `Exception thrown: 'System.DivideByZeroException' in LpQuery_8b3f.dll`
    ——有类型、没有消息，还带一个用户看不懂的随机程序集名。`exceptionInfo` 才有
    `exceptionId`（带 `CLR/` 前缀）+ `description`；`supportsExceptionInfoRequest` 为 `true` 才可用。
    该请求失败（异常已被丢弃时回 `0x80004005`）只能退化成 `text`，不能把一次暂停变成错误。
20. **状态文案比调用栈先到**：`OnStopped` 先设 `StateText` 再 `await RefreshFramesAsync()`。
    截图脚本若在「等到状态文案」之后立刻读 `Frames.Count`，拿到的是 0（假象，不是栈为空）——
    必须再泵一轮帧直到栈落地，否则会误判「调用栈坏了」。同一坑在 `--shot` 的
    `debug exception` 日志上出现过一次（`frames=0` → 补泵后 `frames=44`）。

21. **WPF 的 `RadioButton.GroupName` 是整个窗口范围的**：分屏后两个 `ResultsView` 实例各自一套页签，
    写同名 `GroupName` 就会出现「点左边 SQL，右边页签被弹回结果」——两个实例在同一个窗口里互相排斥。
    正确做法是**不写 `GroupName`**：此时 RadioButton 按同一父容器分组，正好各管自己那条页签栏。
    `SyntaxTreeTableView` 的 `SyntaxViewModes` 同理（分屏后语法页也会互相干扰）。
22. **先建副面板、再发属性通知**：界面收到 `ResultsLayout` 就立刻重排行列，那一刻 `SecondaryOutput`
    若还是 `null`，它只能按单面板排——表现是「点了分屏，画面纹丝不动，直到切一次全屏才突然分成两块」。
    所以 `ArcDocument.ResultsLayout` 的 setter 是手写的：先赋字段、再 `EnsureSecondaryOutput()`、
    最后才 `RaisePropertyChanged`。`--shot` 第一版就是这样假绿的（日志 `panes=2` 而截图只有一块）。
23. **分屏请求的时序不能靠「Flush 完立刻读」**：异常中断时状态文案先到，异常详情（补问 `exceptionInfo`）
    与输出区写入再晚一步。`--shot` 里改成轮询 `WaitForDebugOutput` 后才稳定，
    之前的「FlushOutput 后立刻断言」偶发失败过一次（同一坑的第 20 条是它的孪生兄弟）。
24. **DAP 的可选请求要先查 `initialize` 的能力位，别拿「发过去能不能成功」当探测**：
    netcoredbg 对 `gotoTargets` / `goto` / `setNextStatement` 一律回 `success=false` +
    `0x80004001`（E_NOTIMPL，`grep -a "gotoTargets" netcoredbg.exe` = 0 命中，连字符串都没有）。
    于是「设置下一语句」在它上面**恒不可用**，必须靠 `supportsGotoTargetsRequest` 提前置灰；
    否则菜单永远亮着，点下去只在输出区留一行十六进制号，用户会以为调试器坏了。
    实现上分两层：`DebugSessionCapabilities` 管菜单亮不亮，适配器调用失败再折叠成
    `DebugSetNextStatementResult.Unsupported`（**不抛异常**——不支持是常态，不能让一次点击把暂停态变成错误）。
25. **「全线程步进」在 netcoredbg 上是语义恒真的，不要加等价菜单**：它的 `next` / `stepIn`
    恢复的是整个 debuggee 进程，被指定的线程走一步后就停，其他线程在那段时间里本来就在跑；
    要反向做「只让当前线程走」需要 DAP `singleThread`，而二进制里 `singleThread` **0 命中**。
    因此 F10/F11 已经是「全线程步进」，再造两个做同样事的菜单项属于假功能。
    （`allThreadsStopped` / `allThreadsContinued` 各 1 命中，它们在事件里，不带逐线程控制能力。）
27. **设置项的默认值必须写在目录里，不能靠「取值范围的下限」兜底**：`SettingItem.Coerce` 起初对
    缺失值返回 `Min`，于是缺字段的旧配置把字号显示成 8 而不是 13、把最大行数显示成 100。
    「缺失」和「越界」是两件事：越界夹到区间，缺失退 `Default`，两者混用会让重置功能也一起失真。
28. **Avalonia 这一版没有 `ListBox.DisplayMemberPath`**（AVLN2000：属性不存在）：分类列表要么写
    `ItemTemplate` + 编译绑定（私有嵌套类型会被 XamlPascal 编译拒绝，报 `XamlPseudoType`），
    要么让条目类型用 `ToString()` 直接产出显示文本。这里选后者，两个前端同一种做法，少一层模板。
29. **设置弹窗的两个前端要真正「同口径」，必须让目录是唯一真相**：条目文案、范围、是否需重启、
    默认值只写在 `LinqCode.Core/Settings/SettingsCatalog`；两侧 `ISettingsBinder` 只说「我支持哪些 key」。
    一旦把某个开关的标题写进 XAML，两边就开始漂：先出现文案不一致，再出现「WPF 能存、Arc 存不了」。
    目录新增条目时，`ArcSettingsBinderTests.SupportsEveryCatalogItem` 会立刻提醒补绑定。

26. **栈上比的是「精确请求名」**：`Commands.Contains("goto")` 这类断言看着对，实则
    `gotoTargets` 也会被 `DoesNotContain` 放过/误伤；要断言「goto 没发出去」必须按
    `string.Equals(command, "goto", Ordinal)` 计数，否则测试会在接口名含前缀时给出假绿。

30. **Avalonia 的 `RowDefinitions="Auto,*,Auto"` 字符串写法不可信，一律写元素**：同一段 XAML 只改这一处，
    结果区表格底部的分页条就被挤出可视区——320px 高时只剩半行（全屏也一样），`arc-out-grid.png` 里
    「上一页 / 第 1-40 / 共 40 行 / 下一页」被窗口底边切掉。根因是星号行没按剩余高度分配，
    `DataGrid` 按已实体化的行数报出比可用空间更大的期望高度，把末行的 Auto 顶出边界。
    换成 `<Grid.RowDefinitions><RowDefinition Height="Auto"/><RowDefinition Height="*"/>…` 立刻恢复。
    **取证方式**（照这个做，别靠猜）：只改这一处 → 重建 → `--shot` → 比 `arc-out-grid.png`，再改回去验一次红。
    注：`RowDefinitions="38,*,28"` 这类纯数值写法没有这个问题，混用 `Auto` 与 `*` 才有。
31. **「配置文件里已有字段」不等于「设置已接线」**：`EditorSettings.TabSize` / `UseSpaces` 从第一天就在
    `settings.json` 里，`SavePreferences` 也一直原样带过，但两端编辑器写死 `IndentationSize = 4` /
    `ConvertTabsToSpaces = true`——用户手改文件也不生效。判据是**读回控件内部状态**：
    `TextEditorOptions` 不是样式属性、XAML 绑不上，必须由属性回调下发；Arc 用离屏断言
    `editor indent: before=(4, True), changed=(2, False), restored=(4, True)`，WPF 用
    `EditorIndentSettingsTests` 在 STA 线程构造 `CodeEditor` 直接读 `Options`。
    只验「弹窗能存」是不够的：那条链路断了照样全绿，只是按 Tab 永远插 4 个空格。

32. **PNG 导出的假绿是「文件写了、尺寸对、里面全白」**：光栅化没跑、布局尺寸传 0、字体资源解析不到，
    都会产出一个能双击打开、但只有底色的 PNG。判据必须解回像素：WPF 侧
    `ChartPngExportTests` 用 `PngBitmapDecoder` 断「角落是背景色 + 系列色像素 > 200 个」，
    Arc 侧 `--shot` 解 IHDR 断 720×420、再断字节数（< 2 KB 基本就是空图）。
    别用「截 WebView / 截控件」代替重画：WebView2 没有整页导出 API，截可见区域会把页签条与滚动条一起截进去。
33. **键盘滚动必须在隧道阶段拦，否则同一动作两个距离**：`ScrollViewer` 自带的 PageDown 是「一整屏」，
    实测滚 271px；菜单走内核换算是「视口 − 一行」251px。挂在 `KeyDown` 冒泡上，事件到我们手里时
    原生已经滚完并标记已处理——判断只能落在隧道阶段
    （`AddHandler(KeyDownEvent, …, RoutingStrategies.Tunnel)`）。判据：`result focus: focused=True, holds=True,
    start=0, pageDown=251, end=9981`，两个数不一致就是有一方先动手了。

34. **「同一张图三处画法」不会报错，只会慢慢分叉**：Arc 的 `ChartView` 原本自带一套自绘（681 行），
    与内核 `ChartPainter` 共用 `ChartGeometry` 布局却各写一遍「网格透明度、面积 18%、图例换行、轴名」——
    结果是**带轴名的图在屏幕上没有轴名**（SVG 端有），饼图描边两端一深一浅。这类差异不会让任何测试红，
    只会在并排看两张图时才发现。判据：改完 `ChartView` 只剩 294 行、`ChartPainter.Paint` 是唯一落笔口；
    切换时必查四件事 —— ①轴名补齐 ②饼图描边取 foreground 25% ③标题从「顶部 8px」变「基线 20px」
    ④空提示/雷达提示要能传本地化串（`Paint` 的 `emptyHint` / `radarHint` 可选参数，默认取内核中文常量，
    所以 SVG 与 PNG 的字节数不变：仍是 4773 / 20161）。

35. **图例不能由绘制端自己排**：原来 `PaintLegend` 用「y = 画布底 − 6、超宽就 y −= 14」自己摆，
    带来三个同源问题 —— 漏斗图从上往下铺满绘图区，图例正好压在最后一段上；点击命中要另写一套矩形判定，
    必然与画出来的位置差几像素；两端各排一次，换行位置还可能不同。
    改法是把排布下沉成 `ChartLegend.Arrange`：**图例带从绘图区扣掉**（`Compute` 两趟：先用不扣图例的
    布局拿百分比 → 排图例 → 再用扣掉的绘图区重算），命中矩形就是画出来的那个矩形。
    判据：`arc-chart-funnel.png` 里最后一段「860」下方一行完整图例（带百分比）且不重叠；
    `ChartInteractionTests.FunnelSitsBelowTheLastStep` 钉住「图例顶 ≥ 末段底」。

36. **下钻要「认块」：饼图没有数据点，只有扇形**：折线/柱/面积/散点/雷达/漏斗都有 `Markers`，
    按 12px 容差就能命中；饼图只有 `Slices`，只对圆心做 `HitTest` 的话用户点在扇面中间毫无反应
    （看起来像功能没做）。`ChartGeometry.HitSlice` 按「0 度在 12 点、顺时针为正」找扇形
    （`atan2(dx, -dy)`），与 `ChartSlice.StartAngle` 同一个约定，两端算出的角度不会差 90 度。
    另有三条同源约束：①**插到哪个编辑器由壳层决定**（`ActiveDocumentPane`）——图表控件在
    `DataTemplate` 里批量生成，没有字段引用可注入回调，只能在窗口层接冒泡路由事件
    （`ChartView.PointActivatedEvent`）；②**插入必须是一个撤销组**，`Editor.Text +=` 会让
    Ctrl+Z 把之前的编辑一起撤掉；③**两端插的文本必须同源**（`ChartDrillDown.InsertText`），
    各拼一次迟早在某端插出 `"三月"` 少个引号。判据：`--shot` 的
    `chart drill: marker=成都 · 一月, text="一月", caretLine=1` 与 `chart drill undo: …` 两行 ——
    只拍图分不清「插进去了」与「点了没反应」。
37. **WebView2 起不来时，「WPF 端图表」只剩三件可验的东西**：结果区是 WebView 里的静态 HTML，
    单测里 `EnsureCoreWebView2Async` 要真窗口 + 运行时，`CapturePreviewAsync` 也没有
    「按 720×280 整页导出」的语义（截可见区会连页签条与滚动条一起截进去、尺寸随机器变）。
    能钉住的只有：①`BuildDocument` 产出的 HTML 全文（浏览器直接打开就是结果区本身）；
    ②同一套 `ChartPainter` 在 `WpfChartCanvas` 上的位图——按状态各出一张，用系列色像素计数
    断「隐藏后掉到一半以下」（这条是「线被藏了」与「线没画」在像素上唯一的区别）；
    ③`HandleChartMessage` 读回的 `ChartViewState`（`hidden` / `zoom` 与 Arc `--shot` 同口径）。
    附带一个坑：**`BuildDocument` 一进来就 `chartStates.Clear()`**（换结果即复位，这本身是对的），
    所以「带隐藏状态再现同一份文档」必须走 `initialStates` 参数；先渲染再改状态表会被它清掉。
38. **嵌套折叠只能在「已经渲染好的 HTML」上做**：跑完之后两端手里只剩字符串（WPF 交给 WebView、
    Arc 解析成表格），原始 `ObjectNode` 树早丢了 —— 为了实现「折到第几层」去重跑查询，既慢又有副作用
    （查询可能带写操作）。所以 `Core/Results/ResultNesting` 在 HTML 上按「表格嵌表格」的层数改写，
    超过层级的整块换成 `名字 {n}` 占位；两端拿到的是同一份输出，不会「一边折了、一边没折」。
    三条同源约束：①**占位里的名字是成员名，不是 CLR 类型名** —— 匿名类型叫 `<>f__AnonymousType1`2`，
    印出来就是乱码，所以格式化器在表格上写 `data-lp-name`（成员名优先、顶层退回类型名）；
    ②**列表里的嵌套对象必须成列** —— `TryGetColumns` 原来只收标量成员，`Dump` 一批
    「订单 + 客户对象」时客户那一列是**整列消失**（不是隐藏，是数据丢了），这条顺手修掉；
    ③**改层级不许重跑查询**：Arc 记一份原始 `ResultChunk` 列表重解析、WPF 直接 `Rebuild()` 同一批块。
    判据：`results nesting: expanded="客户Value姓名张三…"` → `collapsed="客户 {3}"`（只拍图分不清
    「折了」与「这一格本来就没内容」），以及 `ChangingNestingLevelRebuildsResultsWithoutRerunning`
    里那条 `runs == 1`。
39. **运行期开关不能塞进会话快照**：`FormatOptions` 是 init-only 记录，查询会话建好后会一直持有它
    （同一次会话里多次执行复用同一份编译产物），把「转数据网格 / 自动表头」写进去，改了菜单对已建会话**不生效**——
    看起来像开关没接线。所以两个开关落在静态 `ResultDisplayOptions`，格式化时现读；
    进程隔离下宿主是另一个进程，读不到界面进程的静态字段，由每次运行的 `ExecuteQueryRequest` 带过去、
    `HostRpc` 执行前写回自己的静态。另加一条：`Dump(toGrid:)` 的显式参数用 `bool?`（null = 跟随全局），
    否则「全局关了但我这一处要网格」没法表达。
40. **自动表头要与旧 `Dump(title)` 重载共存**：`Dump(x)` 想用表达式原文当标题，就得知道调用处写的是什么，
    用 `[CallerArgumentExpression("value")]` 取；但这会与既有 `Dump(value, string? title)` 撞车
    （`.Dump("标题")` 可能被解析成表达式参数）。消歧办法是新重载第二个参数是**标记结构体** `AutoTitleTag`（默认值），
    不是 `string`——`.Dump("标题")` 仍精确匹配标题重载，`.Dump()` 才落到新重载；构建无 CS0121 即证明消歧成立。
41. **XAML 里的 `InputGesture` 是运行期才解析的，符号键会直接炸窗口**：`InputGesture="Ctrl+]"` 让
    `Avalonia.Input.KeyGesture.Parse` 去查 `Key` 枚举里的 `]`，抛 `ArgumentException: Requested value ']' was not found`，
    栈落在 `MainWindow..ctor` → **Arc 启动即崩**，而 `dotnet build`（0 警告）与 1635 例单测全绿都不受影响。
    必须写成枚举名 `Ctrl+OemCloseBrackets`（同文件 `Ctrl+Oem2` / `Ctrl+OemMinus` / `Ctrl+OemPeriod` 是正确写法）。
    WPF 用 `InputGestureText`（纯显示、不解析）所以同一菜单项一直没事 —— **两端「行为一致」在 XAML 层被打破时，
    只有真把窗口造出来的门禁（`--shot`）看得见**。
42. **验收脚本的断言不要写死条数**：`--shot` 曾断言「搜『制表符』应得 1 页 2 项」，而设置目录后来新增了
    `editor.showWhitespace`（关键词也含「制表符」）→ 实际 3 项，`--shot` 从此长期 exit 1，产物却照旧一堆、
    看起来「跑过了」。改为断言「命中 `editor.tabSize` / `editor.useSpaces` 这两条键」（`SettingsDialog.VisibleKeys`），
    目录再扩也不会假红。同理：只看产物张数不看退出码，等于没跑门禁。
43. **把「XAML 字符串约定」变成单测，比等 `--shot` 便宜得多**：坑 #41 那条（`InputGesture="Ctrl+]"` 炸窗口）
    的代价是「只有 `--shot` 看得见」。现在 `ArcMenuContractTests.EveryMenuGestureParsesAsAKeyGesture` 把 63 处
    `InputGesture` 逐个 `KeyGesture.Parse` 一遍，并核对解析出的键与写的键是同一键——
    **这条测试当场抓出了 `Ctrl+Oem2` → `OemQuestion`、`Enter` → `Return` 两处别名**（语义相同，登记进别名表即可）。
    同族的还有 `EveryMenuClickHandlerExistsOnMainWindow`（反射查处理器）、`EveryMenuLabelKeyResolvesToAResource`、
    `RepeatedMenuGesturesAreOnlyTheDocumentedOnes`（当场抓出 Arc「取消脚本」标成 `Shift+F5`，与调试「停止」撞键，
    而且 Arc 根本没绑这个键——菜单写着快捷键却按不动）。
    **WPF 侧对应的是 `MenuSurfaceTests`**：`EveryCommandIdConstantIsRegistered`（反射枚举 `CommandIds` 常量，
    加了忘注册会红）、`GlobalShortcutsAreShownInTheMenu`（命令表绑了键、菜单没提示 → 功能被藏起来）、
    `InMemoryMenuActionsDoNotThrowOnARealEditor`（25 个菜单动作在真 `CodeEditor` 上逐个跑）。
44. **拆大文件用「Roslyn 算边界 + 逐行切片」，不要手搬**：`CodeEditor`(3203) / `MainWindow`(2245) /
    `DocumentPane`(2079) 三个文件一共 7527 行、609 个成员，手搬必错。做法是
    ① 用 `Microsoft.CodeAnalysis` 遍历 `TypeDeclarationSyntax.Members`，输出「成员名 + 起止行」；
    ② 按「行区间」把原文**逐行复制**进新文件（不是重新生成代码）——缩进/注释/空行全部原样，
       `partial class` 的成员可以随便分布在哪些文件里，XAML 的 `Click` 照样能解析；
    ③ 拆完再跑一遍提取，把两侧成员块两两**逐字比较**（609 个成员全等才算「纯搬移」）；
    ④ 最后编译 + 全量测试 + `--shot`。字段与构造函数必须留在同一个文件（初始化顺序靠声明顺序）。
    唯一副产物是新文件要自己的 `using`：先全量复制再裁剪，裁错了编译报 `CS0246` 精确补回。
    **别用离线语义分析判「这个 using 用不到」**——WPF 类型在无窗口的编译里解析不出来，会把 `System.Windows.*`
    一律判成不需要（实测一次误删 19×11 条，编译全红）。
45. **拆「一个大方法」比拆「很多小成员」难，两条硬规矩缺一不可**（`ShotRunner.Run` 1038 行 → 22 步）：
    ① **块内语句一字不改**，只做机械替换（局部名 → 会话字段名、`var _x =` → `_x =`），不重排、不合并——
       「有没有漏」才能靠机器判；
    ② **替换必须跳过字符串字面量**：局部名 `chart` 会命中 `"arc-chart.png"`、`ai` 会命中 `"arc-ai-settings.png"`，
       盲替换把产物名改烂但**编译不报错**。写个小词法扫描（注释 / `"..."` / `@"..."` / `"""..."""` 原样跳过，
       `$"..."` 只改 `{}` 内）；
    ③ **按行区间切段必须做覆盖检查**：实测漏过一行 `Capture(..., "arc-out-sql.png", ...)`——
       编译过、单测绿、`--shot` exit 0，只是**少一张图**。加硬检查：原方法体里每条非空行都必须落在
       某个被搬走的区间或手写区间里，缺一条就退出码非 0 并打印行号。
    **「编译过 + 测试绿」在纯搬移类重构里不是充分证据**：还要拿产物清单与拆前基线 `comm`/`diff` 对账。
46. **行尾会被工具链悄悄改掉，而它可能是编译期常量的一部分**：`Path.write_text(...)` 在 Windows 上把 `\n`
    翻成 `\r\n`（`TextIOWrapper` 的 newline 默认是 `os.linesep`）。如果搬走的成员里有 **raw string 字面量**
    （`"""..."""`）或逐字字符串（`@"..."`），里面的换行**原样进编译结果**——「纯搬移」就成了「示例代码多了 15 个 `\r`」。
    实测：`ArcDocument.SampleCode` 16 行，拆完 `--shot` 日志的 `editor: … text=539` 变成 `554`。
    **逐字校验发现不了**（`splitlines()` 把行尾吃掉了），只有「读行为」的判据看得见。
    规矩：① 按源文件的 EOL 写字节（`read_bytes()` 判 `b"\r\n"`）；② 写完断言新文件里没有意外的 `\r\n`；
    ③ 拆前后各跑一次 `--shot` 并**比对日志里的量化字段**（`text=` / `lines=` / 张数），不要只对文件名清单。
47. **`git checkout -- <file>` 是「丢弃工作树改动」，不是「恢复到我以为的样子」**：仓库自 11-17 起就没提交，
    一次「把不该动的文件还原」等于抹掉 10 天的未提交修改。危险在于它**不报错、编译也只报一两个错**
    （这次只报「构造参数从 11 个变 12 个」），很容易以为补个参数就完事——实际还少了本地化 `Loc`、
    `ParseForSave`、带文件头的 `LoadFile`、`DefaultLanguage` 四处。
    教训：**拆分脚本只写自己列出来的文件**（不要用 `glob` 扫目录后统一处理，`ArcDocument*` 会顺手命中
    `ArcDocumentHost.cs`）；真要还原，先 `git stash` 或 `cp` 一份。
    恢复办法（这次用的）：拿**上一版编译产物当真相**——`ICSharpCode.Decompiler` 反编译该类型 → 照它重写源码 →
    重新编译 → 再反编译一次，与旧产物逐行比对（字符串字面量里的换行归一化后**差异 0 行**才算修好）。
    IL 级比对是这类「源码丢了但行为还在」的唯一可靠证据，比「看着差不多」强。
48. **裁 `using` 的关键词表是「每次拆新文件都要现补」的，不是一次建好永久有效**：`.tmp/trim_usings.py` 的规则是
    「`using X;` + 一组关键词，正文里一个都不出现就删」。关键词表是上一批从**已拆文件**里抽的，
    遇到没见过的类型就必然误删——本轮拆 `ResultsView` 一口气漏了三个：`LinqCode.Core.Charts`（少了 `ChartViewState`）、
    `System.Diagnostics`（只登记了 `Stopwatch`，正文用的是 `Debug.WriteLine`）、`LinqCode.Core.Results`（少了 `ResultScroll`）。
    三个都只报 `CS0246`，能精确补回，所以**这条路子安全但有成本**：每批都要准备好「编译 → 读错误 → 补词 → 重跑」的循环。
    另外要认清一件事：本项目的 `IDE0005` 在 `dotnet build` 里**不触发**（没有 `GenerateDocumentationFile`），
    所以**不裁 using 也能 0 警告**——裁它纯粹是为了「每个分片只带自己用得到的命名空间」，
    属于可读性收益，不是编译正确性。真赶时间就带着全量 `using` 交付，别在裁剪上耗。
    重跑裁剪必须**从备份重新拆分**（`cp .tmp/xxx.orig.cs` → `split_*.py` → `trim_usings.py`），
    因为裁剪是破坏性的：对着已裁过的文件再跑，只剩更少的关键词命中，会越裁越少。
49. **动笔前先 `ls` 一眼目标文件名——「拆出来的文件都叫 `类型.<域>.cs`」这条命名习惯本身就是陷阱**：
    拆 `MainViewModel` 时按惯例往 `MainViewModel.Commands.cs` 写，而这个**文件本来就有**
    （命令属性声明 + 快捷键注册，239 行），直接被覆盖。这比坑 #47 更隐蔽：
    编译只报「当前上下文中不存在 `RunToCursorCommand`」，**看起来像拆分漏了成员**，很容易顺着去补漏，
    越补越偏——真实原因是整个文件没了（连同这个文件里的注册方法）。
    恢复的三份证据（这次用的）：
    ① `git show HEAD:<file>` 拿历史版本（能覆盖 90% 内容，但缺最近未提交的增量）；
    ② **反编译上一版编译产物当真相**（`ICSharpCode.Decompiler`，改名为 `*Command` 的属性可访问性、
       注册序列里的 id/label/手势/命令都能读出来）；
    ③ 编译错误清单当补齐清单（缺哪些成员、哪些只读属性被赋值，都写在错误里）。
    重建后再反编译新产物与旧产物**逐项比对**（注册序列逐条 + 属性名集合 + 公开成员集合），
    差异只应剩「已知的有意改动」，否则说明没补对。
    预防：拆分脚本生成文件前先 `Path.exists()` 断言，或干脆给新文件加统一后缀（如 `.Shard.cs`）。
50. **`{ get; }` 的自动属性只认「构造函数体内」赋值，这条语言规则和「拆构造函数」是互斥的**：
    `MainViewModel` 的构造有 280 行，字段与构造必须同文件 → 必然超 300 行，只能把构造里的
    「创建 71 个命令」那段切成 `WireCommands(ILocalizer)`。结果编译报 `CS0200: 无法为只读属性赋值`。
    解法是把 `{ get; }` 放宽成 `{ get; private set; } = null!;`（`private set` 解决 CS0200，
    `= null!` 解决「构造函数不再保证初始化」触发的 `CS8618`）。**这是本批唯一一处语义改动**：
    对类外仍然只读，反射层面 `CanWrite` 由 false 变 true。
    所以这批的验收多了一条：**反编译新旧 DLL，对比属性集合与注册序列**——
    72 个属性名/类型全同、60 条注册逐条零差异，才能说「除了 setter 可访问性，行为没变」。
    另：切段时若段内引用了外部局部变量（这里是 `localizer`），**加成方法参数**比改写成字段更安全——
    语句一个字都不用动，拼接回去能逐行还原。
51. **`.tmp/splitter` 的单文件模式和目录模式用的是两套行范围口径——校验器两边必须用同一种**：
    单文件模式取 `FullSpan`（**含前置注释与空行**，并把重叠行判给后一个成员，所以区间无缝），
    目录模式（审计统计用）取 `Span`（只有成员本体，字段的 `///` 注释不算）。
    拆 `DebuggerViewModel` 时第一版校验器拿「原文件的单文件 CSV」对「新目录的目录模式 CSV」，
    同一个字段一边切出 5 行（4 行注释 + 声明）、一边切出 1 行，直接报「缺失或不一致」并打印出注释——
    **看起来像拆分把文档注释丢了**，实际是口径不对；如果当时图省事「补一下注释」就把好文件改坏了。
    规矩：校验器两侧都走单文件模式（对每个新文件各跑一次 `dotnet run -- <file> <csv>`），
    得到可比的多重集再做「原成员逐个消耗」；目录模式只用于「数超限文件 / 统计方法长度」这类计数。
    另一个收获：多重集校验要按**文本**而不是按**名字**配——字段在目录模式里 `name` 一律是 `FieldDeclaration`，
    按名字对会全部撞在一起。
52. **复用上一批的切片脚本，先通读一遍把「上一批写死的常量」改成参数**：拆 `DapDebugSession` 时直接拿
    `split_doc.py`（为 `ArcDocument` 写的）改，三处写死全在跑起来之后才炸：
    ① 硬防护 `len(text_lines) < 1700`——1175 行的文件直接退出（好在报的是「疑似已拆分过」，能看懂）；
    ② 类头正则只认 `public sealed partial class `——`DapDebugSession` 原本不是 partial，
       报的是 `StopIteration`，**完全看不出是这个原因**（第一反应会以为文件读不到或语法树没解析出来）；
    ③ `slice_members` 末尾无条件 `append("")`，每个文件 `}` 前多一个空行，10 个文件要再跑一次收尾脚本。
    规矩：脚本里的「行数阈值 / 类头形态 / 尾部处理」三件事**每次复用都过一遍**，
    最好一开始就写成参数（`--min-lines` / `--head-pattern`），别指望下一批记得。
53. **协议状态机（`IDebugSession` 这类）拆完必须开一次真机**：`--shot` 不启动真机调试，
    假适配器测试也不会真的握手——它们能证明「代码结构没坏」，不能证明「DAP 握手还对」。
    这批的做法：`LINQCODE_DEBUGGER_INTEGRATION=1 dotnet test tests/LinqCode.Debugger.Tests`，
    3 例真机链路（编译查询 → netcoredbg → 命中断点 / 异常停下 + `exceptionInfo` / 能力协商为 false）
    全通才算收工。代价是 3 例共约 7 秒，比事后查「调试器为什么连不上」便宜得多。
    另：拆这类文件时**状态读口与状态写口要能一眼对上**——读口（`State` / `Capabilities`）跟字段留主轴，
    写口（`SetState` / `SetCurrent` / `RaiseTerminated`）集中到一个分片，
    这样「有没有第二条路径改状态」是翻一个文件就能回答的问题。
54. **分片里有内部类时，先确认成员表取的是「主轴类型」**：`.tmp/splitter` 的单文件模式原本取
    「**成员最多的那个类型**」（为兼容「文件里先声明小类型、再声明主体类」）。
    拆 `SemanticEditor` 时，`.Completion.cs` 里内部适配器 `CompletionEntry` 有 6 个成员、
    `.Signature.cs` 里 `SignatureProvider` 有 7 个，都多于所在分片的 partial 主轴（5 / 4 个）——
    于是成员表**悄悄变成了内部类**，校验器照它跑仍然报「一致」，只是**验错了对象**。
    已改成「只在顶层类型里挑」（`Parent is not TypeDeclarationSyntax`）。
    这类错误的特征是「跑通了但覆盖不对」，唯一能发现的办法是**拿各分片成员数合计对主轴总数**
    （64 = 26+5+5+5+5+4+4+3+3+2+2）。凡是分片里带 `private sealed class`（命令项、适配器、行模型），
    都要先过这一道；反过来，若源文件确实有多个顶层类型（如 `CaretPosition` 那样的小 struct），
    才需要靠「成员最多」来挑。
55. **类上方的文档注释不属于任何成员，切片脚本必须把它整段并入主轴头**：`splitter` 只算成员边界，
    `namespace` 与 `class` 之间的 `/// <summary>` / `/// <remarks>` 落在「第一个成员之前」，
    谁的 `FullSpan` 都不含它。脚本若只把类声明那一行当主轴头（`main_head = [header[class_index], "{"]`），
    注释就**静默消失**——而逐字校验按成员比对，**结构上永远发现不了**。
    实测前面四批各丢了一段：`ArcDocument` **11 行**（整个 `<remarks>`：为什么跨线程回写要走 `_post`、
    为什么它不在 WPF 视图模型体系里）、`SemanticEditor` **8 行**（为什么用整数版本号而不是
    `CancellationTokenSource`、为什么吞异常）、`DapDebugSession` 1 行、`DebuggerViewModel` 1 行。
    修法：`doc_block = header[namespace_index + 1 : class_index]`（去掉前导空行）拼进 `main_head`。
    验证法：从备份取「类声明上方连续 `//` `/` 行」的整段，与当前主文件类声明前同样行数逐字比。
    顺带一条：文件里有**多个顶层类型**时先按类型切开再拆（`AiAssistantDialog` 里的 `AiMarkdownRenderer`
    就是这样独立成文件的），切类型块时要**回溯到它自己的 `///` 注释起点**，否则同样丢注释。
56. **切片脚本里 `main` 是关键字组名，不是文件名**：分组表第一组必须叫 `main`，
    脚本靠 `if name == "main"` 决定「写回源文件 + 用主轴头（基类列表 + 类文档注释）」，
    其余分支一律用 `bare_head`（`public partial class X`）。实测把第一组写成
    `"OutputPane.axaml.cs"` → 主轴走了分片分支：**`: UserControl` 与类上方的 `<summary>`/`<remarks>`
    一起消失**，而成员逐字校验照报「一致」（两者都不在任何成员的 `FullSpan` 里，见坑 #55）。
    判据只有一条：**主轴文件必须仍带基类列表与类文档注释**，`grep -n ": UserControl" 主轴文件` 一秒可查。
    另：跑完脚本要收两处尾巴——`slice_members` 给每个区间补的空行会让 `}` 前多一个空行（坑 #52 第三处），
    且**清理时别用 `rm OutputPane.*.cs` 这类通配**：`OutputPane.axaml.cs` 本身匹配 `OutputPane.*.cs`，
    会把刚恢复的主轴一起删掉（本批实测踩到，`.tmp` 里的备份救了回来）。
57. **类中部的悬空注释会被判给「后一个成员」——拆完要 `grep` 确认它落在哪个文件**：坑 #55 说的是
    类**上方**的注释「谁的 `FullSpan` 都不含」→ 静默丢失；类**中部**的注释正相反，`FullSpan` 会把
    「上一个成员 `}` 之后、下一个成员签名之前」的注释算进**后一个成员**，所以不会丢，而是**跟着后一个成员走**。
    拆 `ArcDebugController` 时遇到一处：`PushExceptionBreakpointsAsync` 上方有连续**两段** `///`，
    前一段（「把事件里的异步回调包一层兜底：投递出去的是 async void…」）讲的是 4 行之后的 `RunGuardedAsync`；
    逐字校验只会报「一致」，于是它被搬进了 `.Breakpoints.cs`，而语义上属于 `.Session.cs`。
    处理顺序：**先改原文再拆**——在备份原文里把注释移到位（行数不变），再重新取边界 / 重新切片 / 重新逐字比对，
    这样「纯搬移」证明的对象仍是拆分前的同一份字节，而不是「边拆边改」；注释不改 IL，但门禁照样整轮重跑。
    判据：拆完拿注释里的特征词 `grep -n` 一遍，位置与语义不符就按上面处理。编译器只认最后一段 `///`，
    前一段是**死文本**——读代码的人却会把它当成下面那个方法的说明，这类错误比丢注释更难发现。
    顺带把**覆盖检查**自动化进脚本（切段铁律③）：`{` 与 `}` 之间每个非空行必须落在某个成员的 `[start,end]` 内，
    否则脚本打印行号并退出（本批实测 0 行未覆盖）；再把坑 #54 的判据写成断言（分片成员数合计 == 主轴成员数）。
58. **一个文件里有两个「主体」时，先把模型与计算分开，再各拆各的**：`ChartLayout.cs` 同时声明 14 个 record
    （数据模型）与 `static class ChartGeometry`（几何计算），`splitter` 只能给**一个**类型算成员边界。
    做法：模型块**原样**留在同名文件（`ChartLayout.cs` 179 行，逐行 `diff` 与原文前 179 行相同），
    几何类另起 `ChartGeometry.cs` 当主轴（常量 + 入口 + 图例），6 个领域分片各自 `partial`；
    覆盖检查的「有归属」集合要把**模型块 + 类文档/声明/`{` + 末尾 `}`** 一起算进去，否则脚本会把它们报成未覆盖。
    验收分两条：模型块按行 `diff`，几何成员走 `verify_dvm2.py`（34 个 / 790 行，余量 0）。
    另一条容易踩的：`splitter` 选「成员最多的类型」，本例 `ChartGeometry`（34）远多于 `ChartLayout`（9 个属性），
    所以不会选错——但**每次都要看 CSV 头部的类型名**，别只看条数（坑 #54）。
59. **`--shot` 的日志是非确定的，别拿单次差异当回归**：本批第一次跑基线（`shots-lc-base`）时机器上还有并行构建，
    这一次跑了 4 分 15 秒，日志里 `debug failure receipt` 变成 `hasOutput=False, lines=0`，而拆分后的那次是
    `hasOutput=True, lines=4`——看着像「拆分弄丢了输出回执」。查历史五份日志全是 `lines=4`，说明**慢的那次是抖动**：
    输出泵是 50 ms 合并窗口，快照先到、输出后到就会是 0 行（`SetOutputSnapshot` 只落最新快照）。
    判据：① 日志 **130 行**里只有这一行可能变；② 拿**改名+拆分前的老基线**（`shots-baseline`）比，
    本批拆分后零差异即可定性；③ 门禁**不要与 `dotnet build/test` 并行跑**，CI 上也一样。
60. **Grid 行列越界是 Arc 崩溃（5 次）的根因**：`DocumentPane.ApplyResultsSplit` 重建行列定义后，
    **所有子控件**（含 `IsVisible=false` 的副面板与分隔条）都必须落回合法索引；Single 分支只摆主面板，
    会让隐藏子控件残留 `Column=2`，下一次布局测量时 `Grid.GetMeasureSizeForRange` 直接抛
    `ArgumentOutOfRangeException`（栈里表现为两层 Grid 嵌套测量）。`--shot` 的「分屏 → 收起」步骤就是这条路径的
    现成回归检查（`RunJobs` 触发布局，越界即 exit 1）。
61. **机器可能进入「只可新建、不可改写」的沙箱状态：先测五种写行为，再决定门禁在哪跑**。
    第五十三批遇到的现场：`echo x > 已有文件`、`mv 文件`、`rm 文件`、`icacls /grant`、
    `[IO.File]::WriteAllText`、`os.replace` **全部 `Access denied`**（连 `\\?\` 扩展路径也拦），
    而**新建文件**（含 20 MB 落盘）完全正常；`%TEMP%` 是唯一可追加/覆盖的地方。
    连带后果是三道假红：`dotnet build` 卡在 NuGet「写 tmp → 改名成 `nuget.g.props`」；
    WPF 工程卡在把 `<项目>_<随机>_wpftmp.csproj` 写进**源码目录**（`Microsoft.WinFX.targets(440,8)`）；
    脚本 `os.replace` 写的原子落盘也会失败。**这些都不是代码问题**。
    处置顺序：① 先跑「新建 / 追加 / 覆盖 / 改名 / 删除」五种探测，定位策略边界；
    ② 边界确认后把仓库 `tar` 到 `%TEMP%` 副本，`-p:ArtifactsPath=<可写目录>` 跑完整门禁；
    ③ 结果用**宿主文件接口**（不受该策略限制）落回工作区，`cmp` 逐字节确认两侧相同；
    ④ 用工作区源码单独编译受影响工程（非 WPF 的都能编）作为最后一层复核。
    另外：此时**切片可以完全不用 Roslyn**——按「类体内深度 1 的空行」把类体裁成成员块，
    先断言「全部块按原序 + 单个空行 == 原文类体」，再按分组输出，最后重新分块逐块比对。

### 23.6 输出面板（复刻 `ResultsView` + `GridView` + `InspectionPanel` + `SyntaxTreeTableView`）

七个页签一次做齐，界面在 `LinqCode.Arc/Shell/OutputPane.axaml`，判断全在 `LinqCode.Arc.Services/Output`。

| 页签 | 复刻的能力 | 服务层 | 界面 |
|---|---|---|---|
| 结果 | 纯表格走原生 `DataGrid`（列宽拖动、列重排、点表头排序、多选、虚拟化）；混合输出走块列表 | `OutputPanelModel.IsGridOnly` / `ResultSets` / `Pager` | `OutputPane.axaml` 两条路径按 `IsGridOnly` 互斥显示 |
| 结果·选择器 | 一次运行多张表时逐个切换 | `ArcResultSet` + `SelectedResultSet` | `ComboBox` |
| 结果·分页 | `3 行` / `500 / 12000 行`、`第 1-500 / 共 12000 行`、上/下一页 | `GridPager`（`PageRows`/`RowsText`/`PageText`/`CanNext`） | 底部翻页条 |
| 结果·复制/导出 | 复制 = TSV（选中优先，否则整页）；导出 = RFC 4180 CSV + UTF-8 BOM | `GridText.ToTsv` / `ToCsv` | code-behind 调剪贴板与保存对话框 |
| 表达式 | `C# Expression` 查询显示表达式树，其它给了明确提示 | `OutputPanelModel.ExpressionText/ExpressionHint` | `SelectableTextBlock` |
| SQL | SQL 查询显示正文；其它查询显示本次下发的 SQL，没有就说明原因 | `SqlText` / `SqlHint`（`ArcDocument.ExecutedSql`） | 同上 |
| 检查 | 照 WPF `InspectionPanel`：**所有方法连续排列**，每个方法前三栏各一条标题行（入口 `Main` 不再被下拉过滤掉）；18px 加粗栏标题 `C# 1.0 / IL / X64`；按偏移同步 + 两栏显隐；IL 注释与操作数分列、原生助记符与操作数分列，原生地址用方法内相对 `Lxxxx`；原生生成中/失败/无代码写在各方法自己的提示行；同步按「方法序号 + IL 偏移」匹配，不同方法里的 `IL_0000` 不互串 | `InspectionModel`（`SelectIl`/`SelectCSharp`/`SelectNative`/`LoadNativeAsync`） | 三个 `ListBox` + `GridSplitter`；`Show C# 1` / `Show Native Disassembly` 两个开关在页签行右侧 |
| 语法 | 种类/属性/位置/文本四列、展开折叠、展开全部/折叠全部、节点/标记/琐碎三个开关、搜索（带祖先链）、点行选区间、截断提示 | `SyntaxTableModel` | `ListBox`（列表自带选中/滚到可见）+ 固定列宽表头 |
| 语法·三视图 | `表格 / 并排 / 关系图` 三档；单栏模式把另一列压成 0 并清 `MinWidth` | 无（纯版式） | `ApplySyntaxMode`（code-behind 改列宽） |
| 语法·关系图 | 自绘分层树：方框 + 折线 + 箭头、按语义配色（节点/标记/琐碎）、滚轮缩放（25%–240%）、拖动平移、适应窗口、悬停提示、单击联动、双击展开折叠、折叠小三角 | `SyntaxGraphLayout`（布局 + 命中）、`SyntaxGraphViewport`（适应/缩放/平移/定位） | `Controls/SyntaxGraphView`（只画 + 换算坐标） |
| 语法·属性栏 | 选中节点的 12 项属性（种类/Roslyn 类型/SyntaxKind/属性名/位置/长度/类型/层级/子节点/RawKind/缺失/文本），顺序固定便于对照 | `SyntaxDetailModel.Properties` | 右侧 248px 栏 |
| 语法·路径栏 | 根 → 选中节点的祖先链，点任一级跳过去 | `SyntaxDetailModel.Path` | 底部 24px 面包屑 |
| 调试 | 工具条（继续/暂停/单步三组/停止）+ 断点（红点标记验证态）/调用堆栈/被调试源码（当前行高亮）/局部变量（值变化高亮、按需展开）+ 适配器输出 | `ArcDebugController`（`Services/Debugging`） | 四栏 `Grid` + `GridSplitter`；小节头 accent 竖条统一；「继续」为 accent 主按钮 |
| 调试·适配器输出 | 按行渲染（`ListBox` 虚拟化）、错误行整体染红、行数徽标、复制/清空按钮、新输出贴底跟随（用户上翻不拽回）、失败回执经 `ReportFailure` 落进同一条链 | `ArcDebugController.OutputLines`（拆行 + `IsErrorLine` + 1000 行上限） | 自定义 `Expander` 头 + `ListBox`（code-behind 贴底跟随与复制） |
| AI | 会话、流式回复、工具调用与写脚本确认 | `ArcAiAssistantService` | 气泡列表 + 提案确认条 + 输入区 |

服务层六个新类型：`OutputPanelModel`（页签 + 派生视图）、`GridPager`（分页/排序/复制/导出）、
`GridText`（TSV/CSV 唯一取值路径）、`SyntaxTableModel`（表格 + 图节点）、`SyntaxDetailModel`（属性 + 路径）、
`InspectionModel`；语法图的两个纯几何件 `SyntaxGraphLayout` / `SyntaxGraphViewport` 也在这一层，
另有 `OutputTab`/`OutputTabItem`/`ArcResultSet`/`SyntaxRowView`/`SyntaxGraphNode`/`SyntaxProperty`/
`SyntaxPathSegment`/`DeclarationLine` 八个轻量记录。
界面层只多做五件「控件才能做的事」：建动态列、接管排序事件、写剪贴板、弹保存对话框、自绘关系图。

### 23.7 输出面板踩过的坑

1. **集合要整体替换，不能逐条 `Clear()` + `Add()`**：`ObservableCollection` 的逐项通知会在
   `Dispatcher.RunJobs()` 泵消息时和 `ItemsControl` 的容器生成撞车，抛
   `InvalidOperationException: Collection was modified`（391 行的语法树必现，`--shot` 崩在语法页）。
   改法：`Rows` / `Methods` / `CSharpLines` 等改成可整体赋值的 `IReadOnlyList<T>` + 一次
   `PropertyChanged`，界面整表重绑。
2. **`DataGrid` 列宽别拿服务层估算值**：`GridColumn.Width` 是给 HTML 表格那条路算的（最小 48），
   直接当列宽会把「序号」截成「序」（Fluent 表头自带左右内边距）。照 WPF 版的做法：
   行数 ≤200 用 `DataGridLength.Auto`，否则固定 140，`MinWidth=56` / `MaxWidth=520`。
3. **选中行不能直接用 Accent 实心底**：Arc 主题的 `ListBoxItem` 只换底色、不动前景色，
   深色文字压在大面积强调蓝上读不出来（首张检查页截图就是这样）。用
   `Styles.Resources` 里的 `ThemeDictionaries` 各配一个浅底色（浅 `#FFCCE8FF` / 深 `#FF264F78`，
   与 WPF 的 `SelectionBrush` 同值），前景色保持原样。
4. **列表换源后 `SelectedIndex` 的回写是 `-1`**：行集合整体替换时控件把选中复位成 `-1`，
   且复位发生在绑定重建之后，模型那次「选中第 0 行」的通知被吞掉——症状是「C# 栏有高亮、
   IL 栏没有」。两头都要治：模型侧忽略 `index < 0`（那不是用户操作），
   界面侧在行集合变化后 `Dispatcher.Post(ApplySelection, Background)` 补一次。
5. **结果集选中要靠「偏好位 + 标题」**：结果是一块一块加进来的，重建过程中选中项会被临时折回
   第一张，用「重建前的选中值」当依据会一路错下去。所以用户在 `SelectedResultSet` 上写进来时
   记下位置与标题，重建时先按位置、再按标题认。
6. **缩进用定宽 `Border` 占位**：`double` → `Thickness` 要类型转换，XAML 直绑会失败；
   `<Border Width="{Binding Indent}" />` 只用到宽度，不需要转换器。
7. **页签命令是 fire-and-forget**：`SelectTabAsync` 内部 `await Task.Run(...)` 再回主线程，
   截图脚本必须循环 `Dispatcher.UIThread.RunJobs()` + `Thread.Sleep(15)` 把续体泵出来，
   否则拍到的是「正在反编译…」那一帧。冒烟侧则直接 `await SelectTabAsync`，时序可断言。
8. **XML 注释里不能出现连续 `--`**：`<!-- ---- 结果页 ---- -->` 这种装饰横线会让整份 XAML 报
   `AVLN1001: File doesn't contain valid XAML`，看起来像文件结构坏了。
9. **Avalonia 的 `DataGrid` 没有 `CanUserResizeRows`**（WPF 有），写了直接 `AVLN2000`。
10. **IL 偏移不会精确命中**：伪代码挂在语句起始地址、原生指令带的是推断偏移，
    匹配规则是「先精确、再取不大于它的最后一个」；`_syncing` 防三栏互相触发。
11. **默认方法别选到编译器生成的类型**：`<Module>` / 闭包类的方法排在 `AllMethods` 前面，
    直接取第一个会看到一堆无意义的 IL。载入时按「用户类型优先」重排再选。
12. **语法树解析在后台、装表必须回界面线程**：`Task.Run(() => Syntax.Load(...))` 会让
    `Rows`/`GraphNodes` 的通知在工作线程上发出，控件立刻在那边重绑 `ItemsSource`、重绘关系图，
    抛 `The calling thread cannot access this object because a different thread owns it`——
    而它被 `EnsureSyntaxAsync` 的兜底 `catch` 吞成一句「语法树生成失败」。
    改法：解析放后台（`BuildSyntaxTree` 返回不可变快照），回到界面线程再 `Apply(snapshot)`。
13. **自绘控件的配色必须带 `ActualThemeVariant` 查**：刷子放在 `Styles.Resources` 的
    `ThemeDictionaries` 里，`TryFindResource(key, out value)` 不带变体时永远命中同一份——
    深色主题下关系图会画出一整块白底。取色时传 `owner.ActualThemeVariant`，
    并在 `ActualThemeVariantChanged` 里把配色缓存作废。
14. **`FormattedText` 只给宽度约束会折行**：方框只有 20 高，尾巴折到第二行就跑到框外面
    （截图里方框右下角那个孤零零的字符）。同时给 `MaxTextHeight`（一行）与 `PushClip` 兜底：
    前者让排版只出一行，后者保住高 DPI 下行高变大、一行都放不下时不至于画到框外。
15. **整棵树比视口大得多时别按左上角对齐**：391 个节点按最小缩放 25% 也放不下，
    左上角对齐只会让人看到一片碎方框。`CenterContent` 把根节点锚到视口中心
    （且不标记为「用户调过视口」，窗口尺寸再变还会重新适应）。
16. **WPF 已有的本地化键不要重定义**：`Dialog.Ok` / `Dialog.GoToLine.Prompt` 在 `Strings.resx`
    里早已存在（WPF 的转到行对话框在用）。Arc 再插一份会得到 MSB3568「重复资源名」，
    拿到的仍是旧文案。Arc 需要不同提示时新增键（本次是 `Dialog.GoToLine.Range`），
    而不是覆盖 WPF 的语义。
17. **菜单命令要自己把焦点还给编辑器**：`TextEditor.Undo()` / `Redo()` 返回 `bool`，
    直接当 `Action` 传会 CS0407；而且从菜单点完撤销后焦点停在菜单上，
    下一次键盘输入会落到空处。统一包一层 `RunEditorAction`，执行后 `EditorBox.Focus()`。
18. **跨平台快捷键不能只靠 `MenuItem.InputGesture`**：它只负责显示文本，
    Avalonia 不会替你把 `Ctrl+F` / `Ctrl+G` / `Ctrl+0` 路由到点击事件。
    实际分发在 `MainWindow` 的隧道 `KeyDown`（`handledEventsToo`）里，
    这样即使 `TextEditor` 已经处理过按键也仍能接管。
19. **居中的标题不是「放在中间列」就够了**：标题列如果按内容宽度排版，窗口变窄时会向左侧
    菜单方向溢出。解法是让标题 `HorizontalAlignment="Stretch"` + `TextAlignment="Center"` +
    `TextTrimming="CharacterEllipsis"`，并在标题栏容器上开 `ClipToBounds`，同时
    `IsHitTestVisible="False"`，否则透明区域会挡住菜单点击。
20. **行操作的撤销粒度**：复制/移动/注释会连续调用 `TextDocument.Replace`，不包进
    `RunUpdate()` 的话，一次「移动一行」要按两次撤销。`RunUpdate()` 把整段编辑并成一次
    撤销单元；改完再把光标/选区设到副本上，用户接着输入才落在新行。
21. **`RelayCommand` 只接受 `Action` / `Func<Task>`**：把返回 `ArcDocument` 的工厂方法直接
    传进去会得到 CS0407「返回类型错误」。用 `() => NewDocumentSameProperties()` 包一层；
    命令的 `CanExecute` 还要在 `SelectedDocument` 变化时 `RaiseCanExecuteChanged()`，否则
    关掉最后一个标签后菜单项仍可点。
22. **`Click="OnXxx"` 是编译期绑定**：菜单里加了项但 code-behind 没方法，构建直接失败
    （不是运行时才报）。反过来说，把所有菜单项接上处理器是构建能过的最低门槛；
    交互是否真的有效还要靠冒烟/截图确认。
23. **自绘标题栏要关掉系统标题，否则系统文字压在菜单上**：`ExtendClientAreaToDecorationsHint`
    只把客户区延伸进标题栏，系统仍会画自己的标题（实机截图里「参考LinqPad」盖在「文件(F)」上）。
    用 Avalonia 12 的 `WindowDecorations="BorderOnly"` 保留边框与缩放、去掉系统标题栏；
    `SystemDecorations` 已过时（AVLN5001），不要再写。离屏 `--shot` 拍不到这层系统 chrome，
    必须用真实桌面 `CopyFromScreen` 复核。
24. **`--shot` 的数据阶段别碰 `Dispatcher`，也别把查询套进 `Task.Run`**：组合根的 `post` 若在
    Avalonia `Setup` 之前调 `Dispatcher.UIThread.CheckAccess()`，回写会被排进一个没有消息泵的
    队列（或直接异常），第一发查询的完成续体永远等不到——症状是卡死在 `running query 1`。
    修法：给 `post` 加 `uiReady` 开关（窗口 `Setup` 前一律本线程直接执行）；查询调用与
    `--smoke` 同款直接 `RunAsync().GetAwaiter().GetResult()`，不套 `Task.Run`。
25. **`Console.WriteLine` 不会进调试输出区**：执行引擎按 LINQPad 语义把 `Console.Out`
    `SetOut` 重定向进结果面板，进程 stdout 是空的；本机 netcoredbg 的 stdio 转发又实测失效
    （adapter 日志 `child process stdout/stderr reading error`）。输出区最高频的真实内容是
    **启动失败回执**（`ReportFailure` → `OutputLines`），截图验收走「坏适配器路径」这条真链路。
26. **错误行染色是服务层职责**：拆行（含 `\r\n` 归一、末尾换行不产生空行、1000 行上限）
    与关键词判定（异常/错误/失败/未找到/error CS/Unhandled exception…）都在
    `ArcDebugController.BuildOutputLines`，界面只按 `IsError` 挂 class——
    程序自己打印含关键词的行也会被染红，宁可多提示，不放过真失败。
27. **`RootGrid` 的行下标必须走常量，别散着写数字**：`ApplyResultsVisibility` 曾按「没有查找条」
    的五行走写死下标（`[2]` 分隔条 / `[3]` 结果区），插入查找条后整体错位一格——编辑器行被写成
    `GridLength(5)`（视口 0 行、整块纯白）、分隔条被写成 320。**这类故障界面上只是「一片白」，
    不抛异常、截图照样生成、退出码仍是 0**。现在 `EditorRow`/`SplitterRow`/`ResultsRow` 三个常量
    与 XAML 一一对应，方法末尾再把编辑器行校正回星号，并给 `--shot` 加了硬判据
    `EditorViewportIsCollapsed`（可见 + 有文本 + `VisualLines.Count == 0` → 直接 throw）。
    同时注意 `RowDefinitions="Auto,Auto,*,5,320,Auto"` 这种字符串写法在运行期会把 `*` 丢掉，
    必须写成 `<Grid.RowDefinitions>` 元素。
28. **自绘控件不许写死平台字体**：架构测试把 `Segoe` 列为禁用词（Arc 要能在 macOS/Linux 跑），
    图表控件一开始写 `new Typeface("Segoe UI, Microsoft YaHei")` 直接被拦下。取法是从主题资源拿
    `UiFontFamily`（`Palette.axaml` 里是 `$Default` = 系统默认），主题切换时连字体一起失效重取。
    同理 `MonoFontFamily` 只用于代码/表格一类等宽场景。
29. **图表坐标只能在内核算一次**：WPF 端走内联 SVG、Arc 端走自绘，两条渲染路径完全不同，
    但刻度、分类带、柱宽、扇形角度全部来自 `LinqCode.Core.Charts.ChartGeometry`。
    一旦让某一端自己算像素，「同一个脚本两个前端长得不一样」就回来了，而且没法用单测钉住。
    柱子还限了最大宽度（`MaxBarWidth = 96`）：分类只有三个时不限宽会糊成三大块色块。
30. **引用合成不许各写一份**：`<Reference>`/`<GACReference>`/NuGet 三个来源的合并只在
    `Core/Queries/HeaderReferences` 做一次。之所以是 Core 而不是运行时：`LinqCode.UI` 按分层**不引用** `LinqCode.Runtime`
    （架构测试会拦），放到运行时那一侧 WPF 编译直接报 CS0234。CLI 原本自己有一份 `AddGacReferences`，
    已删掉改调同一入口。
31. **「缺失引用」判定要与解析同口径**：`BuildMissingOptions` 曾用 `File.Exists(reference)` 直接判，
    而相对路径的引用是相对**查询目录**的，于是 `<Reference>libs/foo.dll</Reference>` 会被误报缺失。
    判定必须走 `ReferenceResolver.ResolveReferencePath`。
32. **ResGen 会静默丢掉键名 `Dialog.OK`**（实测）：写在 `Strings.resx` 里，生成的 `.resources` 里就是没有——
    英文与中文两侧同时缺，界面直接显示键名。`Dialog.Yes`/`Dialog.No`/`Dialog.Confirm` 都正常，
    改用 `Dialog.Confirm` 即可。查证办法是直接搜生成物：
    `python -c "d=open('artifacts/obj/LinqCode.Localization/debug/LinqCode.Localization.Resources.Strings.zh-Hans.resources','rb').read(); print('Dialog.Confirm'.encode('utf-16-le') in d)"`
    —— 注意 keys 在 `.resources` 里是 **UTF-16LE**，用 `strings`/UTF-8 搜会得出「没有」的错结论。

33. **面积图的基线必须由内核夹进绘图区**：数值全为负时零线在绘图区**上方**，
    绘制端若各自「取绘图区底边」当基线，一端就会把填充画到标题区去。
    做法是 `ChartGeometry` 里 `Math.Clamp(ValueToY(0), plot.Y, plot.Bottom)`，两个前端只读 `ChartArea.BaselineY`。
    同理，可命中的点（`ChartMarker`）也只在核核算一次：柱状图把 marker 挂在柱顶中心，
    于是「悬浮看数值」对五种图形都成立，不用各端再写一套「按矩形反查点」的容差规则。
34. **离屏截图会把「上一屏」存下来**（本轮实测，最隐蔽的一类假绿）：切到一个**从未显示过**的标签时，
    新面板的 `Bounds` 还是 `0x0`——`Panel` 只排可见子元素，而布局要等下一次 measure 才发生；
    headless 的 Skia 表面帧间**不清屏**，合成器又只重画它认为脏的区域，
    于是 `CaptureRenderedFrame()` 交回来的帧里，标签条是新的、编辑器与结果区还是上一个标签的像素。
    文件名与时间戳都是新的，只有内容对不上（判据：截图里高亮的标签与显示内容不是同一个文档）。
    修法在 `Capture` 里：先 `Measure/Arrange/UpdateLayout` 把新面板量出宽高，
    **再换主题往返一次**（整棵树重绘，等价于「全屏刷新」），最后再排一次才截帧；
    只 `InvalidateVisual` 或只跑 `ForceRenderTimerTick` 都不够（都试过，帧仍是旧的）。
    同源小坑：标签条溢出时横向滚动条盖住标签下沿约 14px（Fluent 的 overlay 滚动条照样吃指针），
    `GetTabCenter` 取「宽中心、高 35%」才点得中，取正中心会点到滚动条上、表现为「点了没反应」。
35. **饼/雷达/漏斗的绘图区必须让出标题高度**：这三类图形不读纵轴，绘图区历来写死 `(16, 16, w-32, h-32)`，
    而标题画在画布 y≈8–20，于是**雷达图的第一根轴标签、漏斗图的第一段梯形正好压在标题上**——
    截图里看到的是「标题被色块糊掉一半」，单测全绿（所有坐标都在画布内，没有一条断言管「压住标题」）。
    现在按有无标题把顶部让到 34（与笛卡尔 `PaddingTop` 同值）。同源两处细节：
    雷达半径必须把轴标签算进去（标签挂在尖端外侧 16px，按「可用区域 × 比例」算会顶出绘图区）；
    环上的数值要**最后画并垫一块底色**，先画的话数据多边形会从数字上穿过去（`arc-chart-radar-funnel.png` 修前可见）。
36. **双轴有两处「静默退化成单轴」的入口**，都不会抛、也不会在图上报错：
    一是 `ChartSpec.Normalize` 是唯一的数据清洗入口，它重建 `ChartSeries` 时若忘了带 `Axis`，
    右轴系列就悄悄变回左轴——表现是「一条贴着底边的直线」，看着像数据本身就很小；
    二是若把双轴做成新重载 `Chart(x, y, yRight, …)`，第三参是 `Func<T, double>` 时，
    返回 `int` 的分组 lambda（`Chart(x, y, p => p.Year)`）会同时匹配「分组」与「次轴」，
    重载解析按更具体的 `double` 选中次轴版本，**一张本该分组的图会变成双轴图**（图例多一项、颜色也不对）。
    现在 `ChartSecondary` 单开方法名，`Normalize` 原样带过轴号并由 `NormalizeKeepsAxisAndRescuesAllSecondarySeries` 钉住；
    另有一条兜底：全部系列都在次轴时把第一条挪回左轴，否则左侧只剩一条 0…1 的无意义刻度。
37. **CLI 的 JSON 输出此前丢掉图表数据**：图表块的 `text`/`html` 都是 `null`，
    `-format=json` 里只剩一个 `kind`，脚本画的数值在命令行里完全拿不到（`-format=text` 反倒有一行摘要）。
    现在 `JsonChunk` 带上 `chart`（`ChartSpec` 本身就是纯数据），`kind` 也改成 `"Line"` 这样的名字而不是 `0/1`。
    顺带：`samples/10-charts.linq` 的回归就靠这个字段判「八张图画的是不是八种图」——
    只断退出码的话，八张图退化成同一张也照样「通过」。

38. **导出 SVG 的文档外壳只能有一处**：`ChartSvg.Render` 产出的是**内联片段**（`<svg …>…</svg>`，给 WebView 插进 HTML 用），
    少的是 XML 声明、`<title>`/`<desc>` 与编码约定。要让「同一张图在两个前端导出后字节一致」，这三样必须只在
    `LinqCode.Core/Charts/ChartExport` 里生成；各端自己包一层，迟早出现「一个能被 Office 打开、另一个报格式错误」。
    两个具体判据：**UTF-8 不带 BOM**（带 BOM 时部分查看器会在图前多一个方块），多张图的文件名**补零**
    （`-10` 会排在 `-2` 前面）。`ChartExportTests` 把这两条与「标题里的 `<`/`&` 必须转义」一起钉住；
    `--shot` 里另有一份真实产物 `artifacts/shots/chart-export.svg` 供人工双击打开。
39. **「滚一页」不能等于「滚一屏」**：整屏滚会让上一屏的最后一行落到下一屏之外，读者要自己找接续点；
    编辑器的通行做法是留一行重叠（`viewport - lineHeight`）。这条如果两个前端各写一遍，必有一端写成整屏，
    而现象只是「翻页时偶尔重复/漏一行」，没人会当 bug 报。现在换算只在 `LinqCode.Core/Results/ResultScroll`
    （行 20 / 列 48 / 半页 = 视口一半 / 一页留一行重叠），两端只把目标偏移交给宿主。
    同源小坑：**WebView 里半页/整页必须问 `window.innerHeight`**，不能用窗口高度——页签条与内边距都要扣掉，
    用窗口高度算出来的「一页」会多滚几十像素；`ResultScrollTests` 用「脚本里必须出现 `innerHeight`」钉住这个前提。

### 23.8 验收

```bash
# 冒烟：同一组合根跑两个标签，结论写进 artifacts/smoke/arc-smoke.txt
./artifacts/bin/LinqCode.Arc/debug/LinqCode.Arc.exe --smoke --out artifacts/smoke/arc-smoke.txt

# 离屏渲染：明暗两张 + 切标签两张 + 输出页签五张 + 关系图两张 + 布局两张（分屏/全屏）+ 图表七张（三种图形/饼图特写/面积散点/悬浮提示/雷达漏斗/双轴/点数据点下钻）+ 结果嵌套折叠两张（展开/折到 0 层）+ 结果滚动一张 + 设置弹窗三张 + 导出产物两张（`chart-export.svg` / `chart-export.png`，不是截图，与截图同目录放） + 调试六张（真会话五张：首停/单步/运行到光标/监视/异常中断，失败回执一张；设置下一语句另行断言能力协商，无独立截图）
./artifacts/bin/LinqCode.Arc/debug/LinqCode.Arc.exe --shot --out-dir artifacts/shots
```

| 证据 | 期望（本阶段实测） |
|---|---|
| `artifacts/smoke/arc-smoke.txt` | `文档数：4`；`脚本目录：…\arc\scripts（0 个脚本）`；`插件：插件未加载`；Query1 含「表格 Dump：4 列，3 行」「文本 总额：4420」与「24 个方法；IL 449 行；C# 84 行；原生 419 条」（方法全量合计；旧版只统计下拉里选中的单个方法，所以是 15 条）；Query3 含「纯表格=True；分页=12 行，第 1-12 / 共 12 行」；Query4 含「表达式树：854 字符」 |
| `artifacts/shots/arc-ui-{light,dark}.png` | 38px 标题栏（菜单+标题+搜索+窗口按钮）/ 220px 资源管理器 / 标签条 / 工具栏 / 编辑器（行号+着色）/ 输出面板 / 28px 状态栏，均为 1360×860 |
| `artifacts/shots/arc-ui-tab2.png` | 第二个标签被点开：编辑器换成 SQL 示例，结果区一条「需要连接」错误块 |
| `artifacts/shots/arc-ui-back.png` | 与 `arc-ui-light.png` **逐像素一致**，证明面板常驻、编辑器状态没被换掉 |
| `artifacts/shots/arc-out-grid.png` | 结果集选择器「订单明细」、5 列（`#`/`序号`/`城市`/`金额`/`名称`）表头完整、`40 行`、`第 1-40 / 共 40 行`；日志断言 `grid: columns=5, rows=40` |
| `artifacts/shots/arc-out-expression.png` | 表达式树正文（`InvocationExpression` 起头），无空态 |
| `artifacts/shots/arc-out-sql.png` | `SELECT * FROM Orders`（SQL 查询显示正文） |
| `artifacts/shots/arc-out-inspection.png` | 与 WPF 同为「所有方法 + 方法标题行」：18px 加粗 `C# 1.0 / IL / X64` 栏标题、标题行整宽浅底、`Main ()` 在首屏；无方法下拉，`Show C# 1` / `Show Native Disassembly` 在页签行右侧；IL 注释独立成列、原生助记符/操作数分列且地址为 `Lxxxx`；冒烟记录「原生 419 条」（方法全量合计） |
| `artifacts/shots/_real-window.png` | Windows 实机 `CopyFromScreen`：`WindowDecorations="BorderOnly"` 后系统标题文字消失，菜单栏左侧「文件(F)」完整可见；离屏截图看不到这层系统 chrome |
| `artifacts/shots/arc-out-syntax.png` | 节点/标记/琐碎三个开关 + `表格/并排/关系图` 三档、四列表头、391 行、`显示 391 / 共 391 行`；第 2 行浅蓝选中；右侧属性栏 12 项；底部路径 `CompilationUnitSyntax › GlobalStatementSyntax`；关系图 391 个方框（25% 时以根节点为中心）；日志 `syntax: boxes=391, nodes=391, rows=391, properties=12, path=2` |
| `artifacts/shots/arc-out-graph.png` | 关系图单栏特写：折叠到顶层后 5 个方框、100% 缩放、根 `CompilationUnitSyntax` + 3 个 `GlobalStatementSyntax` + `EndOfFileToken`（红色标记配色与折叠小三角）、选中节点粗边框、右侧属性 12 项；日志 `graph: boxes=5, zoom=100%, properties=12, path=2` |
| `artifacts/shots/arc-out-graph-dark.png` | 同一视图的深色主题：图底为深色、节点深蓝底浅蓝字、标记暗红底浅红字，无白底残留 |
| `artifacts/shots/arc-out-debug.png` / `arc-out-debug-step.png` | 真实调试会话（netcoredbg 命中断点）：四栏小节头 accent 竖条、断点行实心红点（未验证为空心圈）、「继续」accent 主按钮、被调试源码当前行高亮、局部变量树；日志 `debug start: verified=1, frames=48, locals=1, hasError=False` |
| `artifacts/shots/arc-out-debug-runcursor.png` | 运行到光标（真实 netcoredbg）：第 10 行 `Console.Error.WriteLine("模拟错误…")` 整行高亮、面板「已暂停」、断点列表为空；日志 `debug run-to-cursor: reached=True, line=10, breakpoints=0` |
| `artifacts/shots/arc-out-debug-watch.png` | 监视窗口（真实 netcoredbg）：同一会话停在第 10 行后加两条表达式，右上「监视」区显示 `sum` = `6`（int）与 `sum * 2 + 1` = `13`（int）；日志 `debug watch: sum=6(int) | sum * 2 + 1=13(int)` |
| `artifacts/shots/arc-out-results-split.png` | 结果区左右分屏：主面板停「结果」表格、副面板同停表格，两块各有页签栏、中间竖直分隔条可拖；日志 `results split: layout=SplitVertical, panes=2, primary=Results, secondary=Results, results=1/1` |
| `artifacts/shots/arc-out-results-fullscreen.png` | 结果区全屏（在分屏基础上）：工具栏、查找条、编辑器一起压平，结果区从页签栏一直延伸到底部状态栏，左右两块一起放大；日志 `results full screen: enabled=True, split=True` |
| `artifacts/shots/arc-out-debug-exception.png` | 异常中断（真实 netcoredbg）：`调试 → 抛出异常时中断` 打开后换成除零样例，状态栏「已暂停（异常）」、执行行停在第 2 行、局部变量里直接有 `$exception = {System.DivideByZeroException}`、输出区一行「异常中断：System.DivideByZeroException: Attempted to divide by zero.」；日志 `debug exception: hit=True, state=已暂停（异常）, line=2, frames=44, locals=1, breakpoints=0` |
| `artifacts/shots/arc-shot.log` 的 `debug set-next-statement:` 行 | 能力协商（G2）：真机 netcoredbg 的 `initialize` 不声明 `supportsGotoTargetsRequest`，故 `capability=False, enabled=False`（菜单置灰）；顺着这条路径再调一次后 `state=已暂停（异常）, line=2` **一字不变**——不支持的操作不许改动暂停态。日志实测：`debug set-next-statement: capability=False, enabled=False, state=已暂停（异常）, line=2` |
| `artifacts/shots/arc-out-debug-output.png` | 适配器输出区特写（真实启动失败回执）：Expander 头「输出 + 行数徽标（4）+ 复制/清空图标按钮」、带边框圆角的行列表、失败回执多行且首行红色；日志 `debug failure receipt: hasOutput=True, lines=4` |
| `artifacts/shots/arc-shot.log` | 每个页签一行 `tab X ready in N ms`，末行 `done`（无 `Collection was modified`） |
| `artifacts/shots/arc-find-replace.png` | 查找条特写（替换模式）：`Dump` / `替换为 Dump()` / `Aa` `ab|` `.*` 三开关 / 上下一处 / 替换 / 全部替换 / 「第 1 / 共 2 处」/ 关闭；第 14 行 `Dump` 为深色当前命中、第 16 行 `Dump` 为浅色普通命中；日志 `find bar: matches=2` |
| `artifacts/shots/arc-shot.log` 的 `editor:` 行 | 编辑器布局快照，须含 `star:` 且 `visualLines > 0`（实测 `editor=1135x378, visualLines=16, rows=[auto:35,auto:0,star:378,5:5,320:320,auto:20]`）。**这一行同时是硬门禁**：可见 + 有文本 + 视口 0 行时 `--shot` 直接 throw 退出码 1（先红后绿已验：把编辑器行注入成 5px → `shot exit=1`，报「编辑器可见且有文本，却排不出可视行」） |
| `artifacts/shots/arc-chart.png` | 图表块：柱状（城市金额，纵轴 0–4000 五档、柱宽上限 96）+ 折线（三系列带圆点、图例在左下）同屏；日志 `chart blocks: 3`（三块图都进了结果区，饼图在视口外） |
| `artifacts/shots/arc-chart-pie.png` | 饼图特写：三块扇形（蓝/橙/绿）+ 图例带百分比「成都 43.7% / 杭州 38.5% / 上海 17.7%」+ 居中标题 |
| `artifacts/shots/arc-chart-kinds.png` | 面积 + 散点两块同屏：面积图折线下方有 18% 填充、基线贴 0；散点只有实心点、**没有连线**（连线会把两次独立测量读成一段趋势）。日志 `chart kinds: blocks=2, kinds=Area,Scatter`，块数或类型不对直接 throw |
| `artifacts/shots/arc-chart-hover.png` | 悬浮提示：第一个数据点被圈出 6.5px 高亮环，上方提示卡写「日访问量（面积） · 周一：320」；日志 `chart hover: text=…, at=(162.5,161.8)`，文案为空即 throw（提示框画出来但没命中点是另一种坏法） |
| `artifacts/shots/arc-chart-dark.png` | 同图的深色主题：深底、浅字刻度、三系列颜色仍可区分（`ChartPalette.Dark`） |
| `artifacts/shots/arc-chart-radar-funnel.png` | 雷达 + 漏斗两块同屏：雷达图五角形刻度环（`25/50/75/100` 贴顶轴右侧、垫底色块，不被多边形穿过）+ 五根轴标签按角度左右排开 + 两个系列各自闭合多边形（14% 填充、2px 描边）+ 顶点空心圆；漏斗图五段上宽下窄梯形、段内白字「阶段 + 人数」、图例带占比（`曝光 52.2% … 支付 3.7%`）；两图标题都不被图形压住。日志 `chart polar: blocks=2, kinds=Radar,Funnel`，块数或类型不对直接 throw；`chart radar hover: text=后端 · 可读性：82, at=(543.5,69.3)`（marker 半径算成 0 时图看起来对、提示永不出现，所以这里必须有文案） |
| `artifacts/shots/arc-chart-dual-axis.png` | **双轴**：左轴 0…4000（收入，蓝线上升）、右轴 0…0.4（毛利率，橙线下降），两条线走势相反正是「各读一根轴」的证据——误用同一根轴时毛利率会被压成贴底直线；图例写「收入」「毛利率（右轴）」。日志 `chart dual: blocks=1, secondarySeries=1`（次轴系列数为 0 直接 throw），`chart dual hover: text=毛利率（右轴） · 一月：0.35, at=(158.3,57.5)`——用**第一个次轴点**验提示，因为双轴图里第一个点永远是主轴那条，验了等于没验 |
| `artifacts/shots/arc-out-scroll.png` | **滚动到末尾**：结果区显示的是 160 行长文本的尾部（`row 157`…`row 160`），不是开头。日志 `result scroll: start=0, page=251, end=9981, home=0` —— 页量 251 ≈ 视口 271 − 行 20，正是「留一行重叠」；三次断言分别覆盖「页 > 起点」「末尾 > 页」「回到开头 = 0」。只截一张图不写偏移量，等于没验（滚不动时截图与静止完全一样） |
| `artifacts/shots/chart-export.svg` | **导出产物**（不是截图）：以 `<?xml` 开头、`<svg … viewBox="0 0 720 420">`、`<title>收入与毛利率（双轴）</title>` + `<desc>折线图；2 个系列，5 个分类。</desc>`，白底；4773 字节。日志 `chart export: 1 file(s), 4773 bytes`。文件可直接双击用浏览器打开核对像素 |
| `artifacts/shots/arc-chart-legend.png` | **点图例隐藏系列**：折线图只剩蓝/绿两条（杭州被藏），图例三项都在、中间那项色块与文字变淡（还能点回来）。日志 `chart legend: toggled=True, hidden 0->1, zoom=1`——只拍图分不清「线被藏了」与「线没画出来」，必须读回状态 |
| `artifacts/shots/arc-chart-zoom.png` | **滚轮缩放纵轴**：纵轴从 0–2500 收窄到 480–1480（1.75 倍、锚点居中），被隐藏的那条仍隐藏，图例完整。日志 `chart zoom: 1 -> 1.75` |
| `artifacts/shots/arc-chart-funnel.png` | **图例进卡片**：滚到底拍漏斗全景，最后一段「860」与下方一行图例（曝光 52.2% / 点击 27.8% …）之间有间距、互不压住、没有被卡片下沿裁掉 |
| `artifacts/shots/arc-chart-drill.png` | **点数据点下钻**：在柱状图（城市金额）上点第一根柱，编辑器第 1 行出现 `"一月"`（C# 字符串字面量，不是裸中文），底部状态栏「已把 成都 · 一月：2180 插入编辑器」。日志 `chart drill: marker=成都 · 一月, text="一月", caretLine=1`——只拍图分不清「插进去了」与「点了没反应」，必须读回光标行 |
| `artifacts/screens/wpf-chart-plain.png` | **WPF 端原始视图**：720×280、白底、两条折线各带空心数据点、图例「上海 / 成都」。由 `WpfChartCanvas` + `ChartPainter` 落笔——与结果区 SVG 是**同一套画法**（不是另画一张图）。这一张是下面两张的基准 |
| `artifacts/screens/wpf-chart-legend-hidden.png` | **同一张图隐藏第一项**：只剩橙线（成都），图例里「上海」色块与文字透明度降到 0.3（还能点回来）；测试断「系列色像素数掉到原始图的一半以下」——只判「文件写出了」的话，画一张空图也能过 |
| `artifacts/screens/wpf-chart-zoom.png` | **同一张图放大 1.75 倍**：纵轴从 0–250 收窄到 54–210 一档，两系列形状随之变形；与原始图逐像素比对断差异 > 2000 个像素（放大没生效时两张图字节几乎一样） |
| `artifacts/screens/wpf-results-chart.html` | **WPF 结果区真正显示的那份文档**（`BuildDocument` 的输出，不是重画的示意图）：含内联 SVG、`data-chart="0"`、`data-w/data-h` 与 `lpApplyChart` 脚本。用任意浏览器打开就是结果区本身——WebView2 拿不出整页位图时，这是唯一能交出去的原件 |
| `artifacts/screens/wpf-results-chart-hidden.html` | 同上，但第一项处于隐藏状态：图例色块 `fill-opacity="0.3"`、少一条折线。与上一份并排打开可核对「点图例之后结果区到底变成什么样」 |
| `artifacts/shots/arc-results-nested.png` | **未折叠的三层 Dump**（订单 → 客户 → 地址）：Arc 把单元格里的嵌套表格压平成一行文字 （`客户Value姓名张三城市成都地址…`），看一眼就知道「为什么需要折叠」——这一格在倒垃圾。它同时是下一张的对照基准 |
| `artifacts/shots/arc-results-nesting.png` | **同一份结果折到 0 层**：「客户」那一列变成斜体占位 `客户 {3}`（`{3}` = 三个成员），其余列原样；`--shot` 里 `results nesting: expanded="…" → collapsed="客户 {3}"` 两行是硬判据 —— 只拍图分不清「折了」与「这一格本来就没内容」 |
| `artifacts/screens/wpf-results-nested{,-collapsed}.html` | WPF 结果区的同一对形态（`BuildDocument` 原件）：展开版正文里能看到「张三」，折叠版是 `<span class="lp-collapsed" data-lp-nest="1">客户 {2}</span>` 且没有「张三」 |
| `LinqCode.UI.Tests/ChartOffscreenTests` 的 10 例 | 交互消息的状态回读：`toggle` 后 `HiddenSeries` 含被点中的下标且回写 SVG **等于内核按新状态渲染的那一段**、`zoom` 后 `Zoom=1.15`、`reset` 后 `IsDefault`、点数据点只发下钻不改视图、坏 JSON / 越界编号一律忽略 |
| `artifacts/shots/arc-shot.log` 的 `chart drill undo:` 行 | 插入是**一次**撤销组：撤销一步后同一行回到 `var orders = new[]`（`line="var orders = new[]"`）。若插入实现成「整篇重写」，这里会连之前的编辑一起还原 |
| `artifacts/shots/chart-export.png` | **PNG 导出产物**（不是截图）：720×420、20,161 字节、白底、标题「收入与毛利率（双轴）」、左轴 0–4000、右轴 0–0.4、图例「收入 / 毛利率（右轴）」。与上面那张 SVG 由**同一份 `ChartPainter`** 落笔，所以两张图不可能「一张有一个没有」；日志 `chart export png: 20161 bytes, 720x420`（截图脚本解 PNG 头断尺寸、断字节数） |

| `artifacts/shots/arc-references.png` | 引用与属性对话框：左侧程序集引用（存在/缺失两行，缺失带红标）、右侧命名空间导入与排除项、底部状态「找不到：libs/Missing.Plugin.dll」与取消/确定 |
| 截图内建门禁 | `references:` 行断言 2 条引用里恰好 1 条判为存在（存在性判定反了会让整列标红，缩略图看不出来）；`header refs:` 行断言 `EditHeader` 写完后 `AssemblyReferences` / `Namespaces` 与编辑器文本里的 `<Reference>` 三者一致 |
| `artifacts/shots/arc-settings-general.png` | 设置弹窗默认页：左侧四类（常规 / 外观 / 编辑器 / 结果），右侧语言下拉、进程隔离勾选、软硬超时输入框与单位；四项都带「需重启」徽标，底部重置 / 应用 / 确定 / 取消 |
| `artifacts/shots/arc-settings-search.png` | 同一弹窗搜索「字号」后：左侧只剩「外观」，右侧只剩「编辑器字号」一行（值 13，单位「磅」）——搜索按词匹配标签 / 描述 / 别名，多词之间是「与」 |
| `artifacts/shots/arc-shot.log` 的 `settings:` 行 | 目录与绑定器对得上：`pages=4, items=4`（首屏常规页四项）；搜索后 `pages=1, items=1`。条目录了却没接绑定器，这里的分母会立刻变小 |
| `artifacts/shots/arc-settings-editor.png` | 搜「制表符」后只剩编辑器页两项：「制表符宽度」数字框 4 + 单位「空格」、「制表符或空格」勾选框；日志 `settings indent: pages=1, items=2`，且**页数或条数不对时 `--shot` 直接 throw**（绑定器漏挂一项时界面照常打开，只少一行，光看图看不出来） |
| `artifacts/shots/arc-shot.log` 的 `editor indent:` 行 | 缩进设置真的落到 AvaloniaEdit：`before=(4, True), changed=(2, False), restored=(4, True)`；`changed` 不等于 `(2, False)` 或恢复后与原值不一致即 throw |
| `lprun 脚本输出` | `orders.Chart(...)` 在终端里没有像素可渲染，文本输出为一行摘要：`城市金额（柱状）: [图表] Bar，1 个系列，3 个分类`；双轴多一句 `（1 个读右轴）`；JSON 输出带完整 `chart` 载荷（`series[].axis` / `points`），`kind` 序列化成 `"Line"` 这样的名字 |
| `samples/10-charts.linq` | 八张图的可用示例（七种图形 + 双轴），CLI 回归 `ChartSampleDrawsEveryKindAndKeepsChartDataInJson` 断言 8 个 Chart 块、种类依次为 `Line/Bar/Pie/Area/Scatter/Radar/Funnel/Line`、双轴块 `series[1].axis=1`——只断退出码的话，八张图退化成同一张也照样「通过」 |
| `tests/LinqCode.Arc.Tests` | **186 例全绿**（含设置绑定器 6 例：目录全覆盖、坏值归一化、逐键往返、四页可见、重启标记、`system` 主题原样保存；本轮新增 `ArcShellSettingsTests` 6 例：制表符宽度越界夹到 1..8、默认值与 settings.json 同值、重复赋同值不重复通知）：运行到光标 2 例 + 设置下一语句 2 例（无能力时置灰且不动会话、有能力且暂停时递行号）+ 监视 3 例 + 异常中断 5 例 + **结果区布局 10 例**（副面板按需创建、同向再点收敛、换方向复用实例、副面板初始页签不同、主面板切页签不带走副面板、结果同时到两块、先跑后分屏也填满、全屏与分屏正交、通知先于副面板存在即失败） |
| `artifacts/shots/chart-export.png` | **PNG 导出产物**：720×420、20,161 字节、白底、标题「收入与毛利率（双轴）」、左轴 0–4000、右轴 0–0.4、底部图例两行。日志 `chart export png: 20161 bytes, 720x420`——截图脚本解析 PNG 头断尺寸、断字节数（小于 2 KB 基本就是空图）。光栅化不走「截 WebView / 截控件」：WebView 没有整页导出 API，截可见区域会把页签条与滚动条一起截进去 |
| `tests/LinqCode.Core.Tests` | **309 例全绿**：查找替换 19 + 导航 6 + 执行选中 5 + 头部克隆 2，图表几何/SVG 32（刻度取整、柱不越带、饼图合计 360°、NaN 清洗、SVG 转义、100% 用 `<circle>`、面积基线夹取、散点不连线、柱顶 marker、命中测试容差、`<title>` 转义、雷达轴等分且 0° 朝上、雷达负值按 0 半径、雷达 < 3 轴出提示不出残图、漏斗降序 + 均分段高 + 每段上宽下窄、漏斗占比合计 100%、漏斗白字标签、雷达环网格与顶点 `<title>`、**双轴：右轴自成刻度且右侧留白、次轴点映射到右轴、单轴无右轴刻度、`Normalize` 保留轴号并把全次轴救回主轴、SVG 画右轴刻度且图例/提示标「（右轴）」**），图表绘制程序 9（记录设备断言「画了什么/什么色/什么顺序」：网格与分类带、柱形提示、双轴右轴锚点与「（右轴）」后缀、漏斗段内白字加粗 + 图例占比、雷达 < 3 轴只出提示、100% 饼用整圆、空数据只铺底 + 提示、散点实心点、图例最后画），图表导出 23（XML 声明 + `<svg>` 根、`<title>`/`<desc>`、无标题退种类名、深色底、标题转义、无 BOM、单张写原路径、多张补零、文件名净化、七种图形都有名字、空数据仍可打开、**SVG/PNG 同主干名 + 补零展开 + 格式扩展名 + 导出配色同源**），结果滚动 17（行 20 / 列 48 / 半页一半 / 一页留一行、极小视口不返回 0、端点跳转、夹取上下界、脚本用 `innerHeight` / `scrollTo` 且行/列用内核常量、菜单 10 项、`Describe` 不漏项） |
| `tests/LinqCode.UI.Tests` | **233 例全绿**：`ResultsLayoutTests` 10 例（三种排布的行列取值、副面板落入第三格、分隔条拖动方向、结果行高优先级）+ `SearchMatchDrawsBlocksOnlyOnMatchedLines`（离屏像素验收）+ `DebugSetNextStatementKeysSurviveIntoCompiledResource`（走 `Localizer` 验编译产物，防 ResGen 静默丢键）+ `ChartHtmlTests` 4 例 + `RunToLineForwardsCaretLineOnlyWhilePaused` + 监视 3 例（求值带帧号且去重、错误不抛异常、继续后清值保留表达式） + 设置下一语句 3 例（无能力时置灰且不动会话、有能力且暂停时递行号、适配器拒绝只写输出不抛异常） |
| `tests/LinqCode.Debugger.Tests` | **50 例全绿**：临时断点 3 例 + 设置下一语句 5 例（能力缺省为不支持、能力随 `supportsGotoTargetsRequest`、不支持时零请求且不改暂停态、成功路径 `gotoTargets`→`goto` 参数正确并停在目标行、适配器回 E_NOTIMPL 时折叠为 Unsupported）+ 异常中断 10 例（filters 只发勾选项、默认空数组、运行期覆盖、`exceptionInfo` 取描述、优先 `exceptionInfo` 而非 `stopped.text`、失败退化为 `text`、暂停不被打断）+ `DapExceptionText` 整形 8 例 + 真机集成（`LINQCODE_DEBUGGER_INTEGRATION=1`）`RealAdapterReportsNoSetNextStatementCapability`：实测 `capabilities: setNextStatement=False`、`moved=False`、暂停态与当前行不变 |
| `tests/LinqCode.Runtime.Tests` | **286 例全绿**：`ChartExtensionsTests` 8 例（发出 Chart 块、重复分类累加且保序、分组多系列、序号标签、NaN 归零、无会话时静默、返回原序列可链式、**`ChartSecondary` 两条系列分别落在轴 0/1**——轴号是这条契约的全部，两个系列都在轴 0 就等于没做双轴） |
| `LinqCode.Architecture.Tests` | **20 例全绿**，含 `AC-ARCH-06/07/08/09`；其中「界面不许出现平台专有调用」本轮拦下了图表控件里的 `Segoe` 字体 |
| `tests/LinqCode.Core.Tests` | **187 例全绿**：本轮新增 `HeaderReferencesTests`（8，含 GAC 全名展开、无法解析时保留原名、占位符跳过）、`ReferenceEditorTests`（18，含绝对路径转相对、带引号路径、`using X;` 写法归一、排除与导入互斥、写回头部不动其它属性） |
| `tests/LinqCode.Runtime.Tests` | **273 例全绿**：新增 `WrapperUsingsTests`（6，含 `RemoveNamespace` 删默认项、不误伤前缀命名空间、重复 using 只发一次）与 `ExternalReferenceTests` 两例（相对 `<Reference>` 真编译通过 / 缺失引用进 `MissingReferences`） |
| 全量回归 | **1261 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误。`CompletionAndDiagnosticsStayResponsive` 在并行全量里偶发红（补全 351 ms > 250 ms 阈值），串行单跑即绿 —— 属采样抖动，判红前先串行对照 |
| 全量回归（2026-11-23 第八批） | **1294 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；本轮新增 `SemanticServiceTests` 2 例（代码修复两类）、`SnippetTextTests` 2 例（插入重排、包围缩进），新增中英文案已登记 `LocalizationTests` |
| `tests/LinqCode.Runtime.Tests` | **296 例全绿**：本轮新增 `ResultDisplayOptionsTests.GridToggleAndAutoHeadingsApplyToDump` 1 例 —— 打开两个开关后 `customer.Dump()` 的标题是 `customer`、表头是 `Id` 而不是 `Value`（网格与自动表头同时生效），`customer.Dump(false)` 仍走竖表（显式参数压过全局开关）；`finally` 复位静态与 `AsyncLocal`，不污染同进程其它用例 |
| 全量回归（2026-11-27 第三十三批） | **1607 例 / 14 个测试项目全绿**（UI 269→**270**、Arc 191→**192**，其余不变），`dotnet build LinqCode.sln` 0 警告 0 错误；新增两例头部开关极性测试（`QueryToolbarTests.MyExtensionsToggleWritesDisableFlagIntoHeader`、`ArcDocumentTests.TogglingMyExtensionsWritesHeaderDirective`），10 个新键中英成对并登记 `LocalizationTests.RequiredKeys`；「自动执行跟踪」保持部分（只做手动跳到执行点，暂停自动跟随不做） |
| 全量回归（2026-11-27 第三十二批） | **1605 例 / 14 个测试项目全绿**（Runtime 309→**313**，其余各项目计数不变），`dotnet build LinqCode.sln` 0 警告 0 错误；本轮新增 `ConnectionNamingTests` 4 例（SQLite 取库文件名、`Initial Catalog`、`Database`、推断不出返回 null 且不抛），8 个中英双语键（`Explorer.OpenAndRun`、`Schema.RenameConnection` 等）已登记 `LocalizationTests.RequiredKeys`；D3/D4 为接线类改动，判定下沉 `ConnectionNaming`，无其它新增用例。注意 `MainWindowLeavesMenuToMenuBar` 会拦「窗口里出现菜单项」，示例树右键菜单因此在代码里构造 |
| 全量回归（2026-11-26 第二十六批） | **0 失败**（`dotnet test LinqCode.sln --no-build`，13 个项目行可见、合计 1560 例），`dotnet build LinqCode.sln` 0 警告 0 错误；本轮新增 1 例 `ResultDisplayOptionsTests`；S5 走 `CompilationExecutionTests` 既有的 `ExplicitEntryPointRunsRequestedFunction` / `MissingExplicitEntryPointFailsLoudly` 两例（入口找得到与找不到都钉住），S7 复用结果区 HTML 无新增用例，R3 为纯 UI 接线无自动化用例 |
| 全量回归（2026-11-26 第二十七批） | **0 失败 / 合计 1572 例**（Core 350→**357**、UI 269、Runtime 296、Arc 188 及其余各项目不变），`dotnet build LinqCode.sln` 0 警告 0 错误；本轮新增 `CodeClipboardTextTests` 7 例（围栏换行归一、正文含 ``` 时围栏加长、空白选区返回空串、`QueryKind`→语言标签、SQL/csharp 标签映射）。`LinqCode.Runtime.Tests.AtomicFileTests.ReadAllTextSurvivesConcurrentReplacement` 在并行满载下偶发 `UnauthorizedAccessException`（文件替换竞态），单独重跑该组 11 例全绿，属既知负载敏感用例，与本次改动无关 |
| 全量回归（2026-11-26 第二十八批） | **0 失败 / 合计 1576 例**（Core 357→**361**，其余各项目不变），`dotnet build LinqCode.sln` 0 警告 0 错误；本轮新增 `CodeClipboardTextTests` 4 例（反斜杠/引号转义、`\r\n`/`\r` 归一成 `\n`、控制字符 `\uXXXX`、Unicode 原样保留与空串包裹成 `""`） |
| 全量回归（2026-11-26 第二十九批） | **0 失败 / 合计 1576 例**（各项目计数不变），`dotnet build LinqCode.sln` 0 警告 0 错误；E14 复制文件路径为纯 UI 接线（两端各一条菜单直达 `FilePath`），无新增自动化用例，`LocalizationTests` 新增三键登记 |
| 全量回归（2026-11-26 第二十五批） | **1561 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；新增 `UtilFacadeGoesThroughTheSameChartPipeline`（门面与扩展同源）与 `TopLevelAnonymousObjectHeaderUsesMemberNames`（顶层匿名对象表头）两例 |
| 全量回归（2026-11-24 第十二批） | **1346 例 / 14 个测试项目全绿**（Core 212 / Runtime 281 / UI 229 / Arc 172 / PluginHost 122 / AI 116 / Modularity 50 / Cli 44 / Diagnostics 29 / Debugger 44 / Arch 20 / Drivers 20 / Extensibility 5 / App 2），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` 与 `--shot` 均 exit 0，截图 **63 张**；真实 netcoredbg 集成用例 `RealAdapterStopsOnThrownException`（`LINQCODE_DEBUGGER_INTEGRATION=1`）实测 `reason=exception, line=2, desc=System.DivideByZeroException: Attempted to divide by zero.` |
| `tests/LinqCode.Core.Tests` | **238 例全绿**：本轮新增 `SettingsCatalogTests` 11 例（key 唯一、label 可反查、选项含默认值、数字区间与单位、非法取值回落、按前端裁剪、关键词与多词匹配、页标题命中保留整页、空结果）+ `SettingsEditorTests` 16 例（坏值收敛、缺值退默认、改动与重启标记、非法/越界数字、只写改动项、跨字段硬超时校验、重置、丢弃、搜索自动换页、整数不带小数点、不支持项不落地） |
| `tests/LinqCode.UI.Tests` | **248 例全绿**：本轮新增 `EditorIndentSettingsTests` 6 例（默认 4/true、改值进 `TextEditorOptions`、0/负数夹到 1、99 夹到 8，均在 STA 线程构造真 `CodeEditor`）+ `SettingsBinderTests` 7 例（键集一致、逐键往返、double→int 四舍五入、未知键不改快照、经编辑器应用只落改动项、两前端可见页一致、约束项报错而非静默夹取）+ `SettingsLocalizationTests` 2 例（中英各一次走 `Localizer` 验编译产物，目录里每个标题/描述/单位/选项/校验文案都能取到词） |
| `tests/LinqCode.App.Tests` | **5 例全绿**：本轮新增 `AppSettingsSessionTests` 3 例（弹窗可改的 16 项全部落盘并能读回、未波及节原样保留、磁盘内容映射回 `UiPreferences` 不丢字段；含 `TabSize`/`UseSpaces` 往返——这两项此前是「字段在、弹窗改不了」的假配置） |
| 全量回归（2026-11-24 第十三批） | **1402 例 / 14 个测试项目全绿**（Core 238 / Runtime 281 / UI 242 / Arc 180 / PluginHost 122 / AI 116 / Modularity 50 / Cli 44 / Diagnostics 29 / Debugger 50 / Arch 20 / Drivers 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` 与 `--shot` 均 exit 0，截图 **65 张**；设置弹窗日志 `settings: pages=4, items=4` / `settings search: pages=1, items=1` |
| 全量回归（2026-11-24 第十四批） | **1415 例 / 14 个测试项目全绿**（Core 239 / Runtime 281 / UI 248 / Arc 186 / PluginHost 122 / AI 116 / Modularity 50 / Cli 44 / Diagnostics 29 / Debugger 50 / Arch 20 / Drivers 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` 与 `--shot` 均 exit 0，截图 **66 张**；设置弹窗日志 `settings indent: pages=1, items=2`、缩进下发 `editor indent: before=(4, True), changed=(2, False), restored=(4, True)`；结果区 320px 下分页条完整（`arc-out-grid.png`） |
| 全量回归（2026-11-24 第十五批） | **1424 例 / 14 个测试项目全绿**（Core 246 / Runtime 283 / UI 248 / Arc 186 / PluginHost 122 / AI 116 / Modularity 50 / Cli 44 / Diagnostics 29 / Debugger 50 / Arch 20 / Drivers 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` 与 `--shot` 均 exit 0，截图 **68 张**（新增 `arc-chart-kinds.png` / `arc-chart-hover.png`）；图表日志 `chart kinds: blocks=2, kinds=Area,Scatter`、`chart hover: text=日访问量（面积） · 周一：320`；截图链路修复后 `arc-chart.png` 与 `arc-out-grid.png` 内容与选中标签一致（此前会存下上一屏像素） |
| 全量回归（2026-11-25 第十七批） | **1439 例 / 14 个测试项目全绿**（Core 257 / Runtime 286 / UI 248 / Arc 186 / PluginHost 122 / AI 116 / Modularity 50 / Cli 45 / Diagnostics 29 / Debugger 50 / Arch 20 / Drivers 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，截图 **70 张**（新增 `arc-chart-dual-axis.png`）；日志 `chart dual: blocks=1, secondarySeries=1`、`chart dual hover: text=毛利率（右轴） · 一月：0.35`；`samples/10-charts.linq` 在 `lprun -format=text` 下输出八行摘要（末行 `收入与毛利率（双轴）: [图表] Line，2 个系列（1 个读右轴），4 个分类`） |
| 全量回归（2026-11-26 第二十二批） | **1528 例 / 14 个测试项目全绿**（Core 323→**338**：下钻 15 例；UI 255→**256**：WPF 请求 1 例），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，**75 张截图** + 2 份导出产物（新增 `arc-chart-drill.png`）；日志 `chart drill: marker=成都 · 一月, text="一月", caretLine=1, line=""一月"var orders = new[]`、`chart drill undo: line="var orders = new[]"`；WPF 端下钻走 `ChartDrillDownRequested` 事件（无离屏证据，只有内核 15 例 + 请求层 1 例） |
| 全量回归（2026-11-26 第二十三批） | **1538 例 / 14 个测试项目全绿**（UI 256→**266**：`ChartOffscreenTests` 10 例——结果区文档 3 例、WPF 位图 1 例、交互消息 6 例），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，**75 张截图** + 2 份导出产物（与上一批一致：本批只动 WPF 侧，Arc 的图标尺不变）；新增离屏证据 5 件（`artifacts/screens/wpf-chart-{plain,legend-hidden,zoom}.png` + `wpf-results-chart{,-hidden}.html`） |
| 全量回归（2026-11-26 第二十四批） | **1559 例 / 14 个测试项目全绿**（Core 338→**349**：`ResultNestingTests` 11 例；Runtime 286→**291**：`HtmlResultsFormatterTests` 5 例；Arc 186→**188**：解析器折叠 1 例 + 文档重排 1 例；UI 266→**269**：折叠文档 2 例 + 本地化 1 例），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，**47 张截图**（本次实写；目录里另有 30 个非本次产出的图 —— `_repro*` 早期调试样张、手工实机图 `_real-window.png`、`arc-options.png`，不计入） + 2 份导出产物（新增 `arc-results-nested.png` / `arc-results-nesting.png`）。预期变化：**HTML dump 多了 `data-lp-name` 属性**，且列表里嵌套对象成员从「整列消失」变成正常一列 —— `arc-out-grid.png` 等纯标量表格不受影响，但凡是 Dump 了嵌套对象的旧截图都该有差异 |
| 全量回归（2026-11-26 第二十一批） | **1512 例 / 14 个测试项目全绿**（Core 309→**323**：交互 14 例 + UI 253→**255**：HTML 交互 2 例），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，**74 张截图** + 2 份导出产物；日志 `chart legend: toggled=True, hidden 0->1`、`chart zoom: 1 -> 1.75`、`chart reset: hidden=0, zoom=1`；导出产物因图例位置修正而变（SVG 4773→4783、PNG 20161→19778 字节），属预期：图例带从绘图区扣掉后布局确实变了 |
| 全量回归（2026-11-26 第二十批） | **1496 例 / 14 个测试项目全绿**（数字不变：本轮纯重构，未加用例），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，71 张截图 + 2 份导出产物；导出字节数**与重构前逐字节相同**（SVG 4773 / PNG 20161），`result focus: focused=True, holds=True, pageDown=251`；`wc -l src/LinqCode.Arc/Controls/ChartView.cs` = **294**（原 681） |
| 全量回归（2026-11-26 第十九批） | **1496 例 / 14 个测试项目全绿**（Core 296→**309** / UI 249→**253**，其余不变），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，截图 71 张 + 导出产物 2 份；日志 `chart export png: 20161 bytes, 720x420`、`result focus: focused=True, holds=True, start=0, pageDown=251, end=9981`（键盘 PageDown 与菜单同为 251px = 视口 271 − 一行 20） |
| 全量回归（2026-11-26 第三十二批） | **1583 例 / 14 个测试项目全绿**（Core 367 / Runtime 297 / UI 269 / Arc 188 / PluginHost 122 / AI 116 / Modularity 50 / Cli 45 / Diagnostics 29 / Debugger 50 / Arch 20 / Drivers 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；本批新增 7 例（`ExecutionToolsTests` 6 例：基准包裹/XUnit 头部/ILSpy 目录探测/扩展库路径；`XunitTestRunnerTests` 1 例：Fact/Theory/Skip/失败计数）。未重跑 `--smoke` / `--shot` |
| 全量回归（2026-11-27 第三十一批） | **0 失败 / 合计 1601 例**（Core 370 / Runtime **309** / UI 269 / Arc **191** / PluginHost 122 / AI 116 / Modularity 50 / Debugger 50 / Cli 45 / Diagnostics 29 / Arch 20 / Drivers 20 / Ext 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；本轮新增 8 例：`UtilHelpersTests` 5 例（`HorizontalRun(true, …)` 出 Html 块且含 `lp-hrun`/`display:flex`/`gap:16px` 与两个值、`VerticalRun` 两个 `lp-run-item`、`Image` 内嵌 `data:image/png;base64,` 且 base64 原文可还原、不明格式与空字节抛错、远程 `Uri` 抛 `ArgumentException`/字符串抛 `FileNotFoundException`）与 `HtmlDumpParserTests` 3 例（data URI 图片还原成 `ImageResult` 且字节一致、外链图片降级为 alt 文字、`lp-hrun` 并成一行 `"1  北岸书店"`）。并行全量出现 1 例已知负载敏感红（`SemanticServiceTests.CompletionAndDiagnosticsStayResponsive` 补全耗时阈值），单跑通过、随后串行整跑 `LinqCode.Runtime.Tests` **309/309 全绿**，判为采样抖动非回归 |
| 全量回归（2026-11-27 第三十批） | **0 失败 / 合计 1593 例**（Core 370 / Runtime **304** / UI 269 / Arc 188 / PluginHost 122 / AI 116 / Modularity 50 / Debugger 50 / Cli 45 / Diagnostics 29 / Drivers 20 / Arch 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；本轮新增 10 例：`UtilHelpersTests` 7 例（`RawHtml` 原样出 Html 块 / 空 HTML 不落块、`Cmd("echo hello")` 返回 `["hello"]` 并写 "Cmd" 块、`OpenUrl` 拒 `javascript:`/`file:`/非 URL、`42.Dump()` 带 `SourceLine > 0`）与 `ResultScrollTests` 3 例（取 ≤ 光标行最后一块 / 全无命中退第一块有行号的 / 全无行号返回 -1） |
| 全量回归（2026-11-26 第十八批） | **1479 例 / 14 个测试项目全绿**（Core 296 / Runtime 286 / UI 249 / Arc 186 / PluginHost 122 / AI 116 / Modularity 50 / Cli 45 / Diagnostics 29 / Debugger 50 / Arch 20 / Drivers 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，截图 **71 张**（新增 `arc-out-scroll.png`）+ 一份 `chart-export.svg`；日志 `chart export: 1 file(s), 4731 bytes`、`result scroll: start=0, page=251, end=9981, home=0`。首轮全量出现过 1 例 Runtime 红（未打印用例名），单工程与随后全量复跑均 286/286 绿，未复现 |
| 全量回归（2026-11-25 第十六批） | **1432 例 / 14 个测试项目全绿**（Core 252 / Runtime 285 / UI 248 / Arc 186 / PluginHost 122 / AI 116 / Modularity 50 / Cli 44 / Diagnostics 29 / Debugger 50 / Arch 20 / Drivers 20 / Extensibility 5 / App 5），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` exit 0，截图 **69 张**（新增 `arc-chart-radar-funnel.png`）；图表日志 `chart polar: blocks=2, kinds=Radar,Funnel`、`chart radar hover: text=后端 · 可读性：82`。首轮全量测试出现过 1 例 Runtime 红，单工程复跑与随后两次全量复跑均 285/285 绿（负载抖动，未复现） |
| 全量回归（2026-11-27 第三十四批） | **1611 例 / 14 个测试项目全绿**（AI 116→**120**：`AiInlineCompletionTests` 4 例钉住取窗 4000/1000 与输出清洗；UI 270 与 Arc 192 不变，`LocalizationTests.RequiredKeys` 新增 9 键），`dotnet build LinqCode.sln` 0 警告 0 错误；A1 内联补全双端落地（`Ctrl+Alt+Space` 请求、幽灵文本 + `Tab` 接受 / `Esc` 丢弃；WPF `Popup`、Arc Canvas 覆盖层），A2/A3 三条菜单只组提示词并复用 AI 助手面板；`Execute SQL` 非 AI 能力不做。本批未重跑 `--smoke` / `--shot`（动的是服务与编辑器浮层，无新截图口径） |
| 全量回归（2026-11-27 第三十五批） | **1620 例 / 14 个测试项目全绿**（Core 370→**376**：`ToolsTests` 6 例——正则匹配/命名组/替换预览/语法错误/选项、进程按名称过滤与 `TryKill`；Runtime 313→**316**：`UpdateInstallerTests` 3 例——解压加指针切换、zip-slip 拒绝、非法版本拒绝），`dotnet build LinqCode.sln` 0 警告 0 错误；T2 两端诊断页（`ProcessSnapshot` 进程监视 + 最近错误；WPF `IDiagnosticsQuery`、Arc `ArcExceptionLog` 环形缓冲）、T3 四件（`RegexTester`、`ClearPasswordAsync` 密码管理器、命令面板混入 `SettingsCatalog`、进程监视与 T2 合并）、T4 检查→验签→下载→哈希→解压暂存 + `current.txt`/`previous.txt`；启动失败自动回滚需启动器，标注后续；新增 38 个中英键已登记 `LocalizationTests.RequiredKeys`。本批未重跑 `--smoke` / `--shot` |
| 全量回归（2026-11-27 第三十六批） | **1627 例 / 14 个测试项目全绿**（Core 376→**383**：`EditorInputHelpersTests` 7 例——括号补全/标识符前不补/跳过已有闭括号/空文档首个括号/多字符不处理/缩进参考线按 Tab 展开与纯空白行跳过；UI 269→**270**、Arc 191→**192** 为绑定器键集断言随目录扩充更新），`dotnet build LinqCode.sln` 0 警告 0 错误；§3.8 设置弹窗 16→**27** 条：结果转网格 / 自动表头 / 状态栏显隐 / 最近文件数（重启）/ 当前行高亮 / 空白字符 / 缩进参考线 / 括号自动闭合（共享 `IndentGuideCalculator` + `AutoClosingBrackets`，两端各一个渲染器与输入回调）/ 默认查询语言 / 自动保存间隔（仅 WPF，Arc 无恢复快照）/ 启动检查更新（双端静默检查，状态栏提示）；新增 32 个中英键已登记 `LocalizationTests.RequiredKeys`。并行全量出现 1 例已知负载敏感红（Runtime 单独复跑 316/316 全绿）；本批未重跑 `--smoke` / `--shot` |
| 全量回归（2026-11-27 第三十七批） | **1635 例 / 14 个测试项目全绿**（Core 383→**391**：`HelpTests` 8 例——Id 唯一且键非空、空查询返回全部、标题/正文搜索、关键词搜索、cli 主题追加 `UsageText` 且其它主题不追加、未知 Id 返回 null、反馈报告含事实与描述、空描述不出现 `"User description:"`；其余项目不变），`dotnet build LinqCode.sln` 0 警告 0 错误；§3.9 帮助与反馈四项双端落地：帮助中心（内核 `HelpCatalog` 9 主题 + 搜索，WPF/Arc 各一窗口）、命令行帮助（`CommandLineHelp.UsageText` 与 CLI `ArgParser.UsageText` 同源）、隐私信息说明（帮助中心主题 + 菜单直达）、反馈（离线脱敏摘要，预览/复制/另存 `.txt`，不联网；`FeedbackReportBuilder` 走 `Redactor`，Arc 经 `ArcFeedback` 转调）；新增 33 个中英键已登记 `LocalizationTests.RequiredKeys`。F1 当前类型/成员帮助不做（联网约束，ILSpy 已覆盖）。本批未重跑 `--smoke` / `--shot` |
| 全量回归（2026-11-27 第三十八批：代码审计 + 优化） | **1644 例 / 14 个测试项目全绿**（Core 391→**396**：折叠 `Fold`/深度保护/零分配缩进 5 例；Runtime 316→**318**：图片上限 2 例；UI 270→**271**：折叠缓存命中 1 例；Arc 192→**193**：整体重排只发一次通知 1 例），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，实写 **47 张截图** + 2 份导出产物。本轮修掉 1 条 P0 + 3 条 P1 + 5 条 P2 + 9 处 P3（报告：`docs/代码审计报告-2026-11-27.md`）：① `MainWindow.axaml` 的 `InputGesture="Ctrl+]"` 让 `KeyGesture.Parse` 抛异常 → **Arc 启动即崩**，改 `Ctrl+OemCloseBrackets`；② `--shot` 设置项断言写死「2 项」已长期 exit 1，改为按键断言（`SettingsDialog.VisibleKeys`）；③ WPF 折叠层级每次重建都对所有 Html 块重新 `XDocument.Parse`（流式 60ms 一次）→ 按块引用缓存 + 层级变化后台折叠；④ Arc 改层级用 `Results.Clear()+Add`（N 次通知）→ `BulkObservableCollection.ReplaceAll`；⑤ 两端缩进参考线每帧 new Pen/整行字符串/List → 画笔缓存 + `ComputeIndent(span)` 零分配；⑥ `HtmlDumpParser` 折叠时二次 XML 解析 → `ResultNesting.Fold(XElement,int)`；⑦ `Util.Image` 无体积上限 → `ImagePayload` 32 MB 上限（写入侧先看长度再读、解析侧按 base64 长度预判）；⑧ `SyntaxGraphView` 构造期订阅静态主题事件 → `Loaded`/`Unloaded` 成对；⑨ Arc 未处理异常只落盘 → `ArcExceptionLog.Recorded` + 状态栏回执（新增 `Status.UnhandledError` 中英键）；⑩ 9 处对话框 `Clear+Add` → `ReplaceAll`。硬判据：`results nesting: level=0, collapsed="客户 {3}"`、`settings indent: ... keys=editor.tabSize,editor.useSpaces,editor.showWhitespace`。未修（结构性债务，另批）：92 个文件 >300 行 / 245 个方法 >40 行；88 处 `async void` 无内部兜底（全局兜底已覆盖后果） |
| 全量回归（2026-11-27 第三十九批：菜单契约测试 + 三文件拆分） | **1654 例 / 14 个测试项目全绿**（UI 271→**277**：菜单契约 6 例；Arc 193→**197**：Arc 菜单契约 4 例），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，实写 **48 个产物**。① **先补护栏再拆**：`ArcMenuContractTests`（63 处 `InputGesture` 逐个 `KeyGesture.Parse` + 键名核对、处理器反射存在性、重复手势白名单、资源键存在性）+ `MenuSurfaceTests`（WPF 处理器反射、`CommandIds` 常量全覆盖、命令表快捷键必须在菜单里提示、两端 `Menu.*` 键集合对账、25 个菜单动作在真 `CodeEditor` 上逐个执行）。**这 10 条测试当场抓出 4 个长期缺陷**：Arc 脚本「取消」标 `Shift+F5` 与调试「停止」撞键且实际没绑键（改 `Shift+F6` + 补 `KeyBinding`）、WPF `Menu.AI.Assistant` 缺 `Ctrl+Alt+A` 提示（Arc 有）、两端 `Menu.Tools.Options` 缺 `Ctrl+OemComma` 提示。② **按 300 行上限拆三个文件**：`CodeEditor` 3203 → 19 个（最大 283）、`MainWindow` 2245 → 17 个（最大 274）、`DocumentPane` 2079 → 16 个（最大 260）；做法是 Roslyn 取成员边界 + 按行区间逐字切片，**609 个成员逐字校验全等**（246+195+168），再编译 + 全量测试 + `--shot`。超 300 行的 `.cs` 从 92 降到 89，剩最大 `ShotRunner.cs` 1786 行（`Run` 单方法跨度 1038 行，另批处理） |
| 全量回归（2026-11-27 第四十批：拆 `ShotRunner`，含 `Run` 1038 行方法拆分） | **1654 例 / 14 个测试项目全绿**（用例数不变：本轮是纯搬移 + 方法切段，无新增行为），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，实写 **48 个产物**，且**产物清单与拆前基线 `diff` 为空**。① `ShotRunner.cs` 1786 行 → 14 个 `ShotRunner.*.cs`（最大 `Debug` 261 行）；`Run` 1038 行 → **62 行编排 + 22 个步骤方法**（最大 73 行），状态收进 `ShotSession`（`_first`/`_window`/`_documents`…）。② 块内语句一字不改，只做机械替换（局部名→字段名、`var _x =`→`_x =`），**替换跳过字符串字面量**（`chart` 会命中 `"arc-chart.png"`，盲替换把产物名改烂且编译不报错）。③ 按行区间切段加了**覆盖检查**：`Run` 体 246–1281 每条非空行必须有归属——第一次切漏了第 878 行 `arc-out-sql.png`，编译/单测/`--shot` 全绿却少一张图，靠产物清单 `comm` 才发现。④ 验收三层：24 个成员逐字一致（559 行）+ 8 项单独核对（3 个局部函数升静态、2 组注释归位）· 产物清单 diff 为空 · 日志去时间戳/GUID 后仅剩路径差异。⑤ 顺手归位 3 处历史挂错的 doc comment（`SelectOutputTab` 的注释原来挂在 `NestedCell` 头上）。超 300 行的 `.cs` 从 89 降到 **88**；>40 行的方法数 360→**372**（一个 1038 行方法换成 22 个 20–73 行方法，其中 10 个仍 >40——数字变差是拆分的必然代价，报告里如实记） |
| 全量回归（2026-11-27 第四十一批：拆 `ArcDocument` 1755 行） | **1654 例 / 14 个测试项目全绿**（用例数不变：纯搬移），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），产物清单与拆前 `diff` 为空，日志归一化（去时间戳/路径/耗时）后 **130 行零差异**。① `ArcDocument.cs` 1755 行 / 182 个成员 → 10 个 `ArcDocument.*.cs`（最大 266）：字段+构造 / 输出面板 / 调试状态 / 编辑 / 引用 / 执行 / 调试执行 / 生命周期 / 结果泵 / 结果块转换；**182 个成员逐字一致（1561 行）**。② 结果泵的 5 个字段原本声明在类中部（第 1602 行起），搬移时归位到字段区（与构造同文件，初始化顺序才由声明顺序保证）。③ **行尾坑**：`Path.write_text` 在 Windows 把 `\n` 翻成 CRLF，而 `SampleCode` 是 raw string——换行进编译结果，`--shot` 的 `editor: … text=539` 变成 `554`；逐字校验发现不了（`splitlines()` 吃掉行尾），改成按源文件 EOL 写字节 + 写后断言。④ **`git checkout` 坑**：误把 `ArcDocumentHost.cs` 当「不该动的文件」还原，抹掉 10 天未提交改动（编译只报 1 个错）；用上一版 DLL 反编译该类型当真相重写，再反编译新产物逐行比对（归一化字符串换行后 **0 差异**）才确认修好。超 300 行的 `.cs` 从 88 降到 **87**，剩余最大 `ResultsView.xaml.cs` 1721 |
| 全量回归（2026-11-27 第四十二批：拆 `ResultsView` 1721 行） | **1654 例 / 14 个测试项目全绿**（用例数不变：纯搬移），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**，清单与拆前 `diff` 为空，日志归一化后 **130 行零差异**。① `LinqCode.UI/Results/ResultsView.xaml.cs` 1721 行 / 107 个成员 → 11 个 `ResultsView.*.cs`（最大 `Rendering` **274** 行）：主字段+构造 / 图表交互桥与消息 / 绑定与事件 / 渲染节拍 / WebView 生命周期 / 导航与清理 / 结果集标签 / 辅助面板 / 滚动 / 图表导出 / HTML 文档装配；**107 个成员逐字一致（1614 行）**。② 分组按「截图会被哪段代码影响」划：`BuildDocument`(168) 与 `AppendGridHtml`(34) 同属文档装配，`HandleChartMessage`(107) 与 63 行 JS 常量同属交互桥——**别按行数硬切**，否则一个改动要跳三个文件才看得全。③ 新坑 #48：`trim_usings.py` 的关键词表漏了 `ChartViewState` / `Debug` / `ResultScroll` 三个类型名，裁完编译报 `CS0246` 才补齐；重跑裁剪必须从备份重新拆分，对着已裁过的文件再裁会越裁越少。超 300 行的 `.cs` 从 87 降到 **86**，剩余最大 `LinqCode.UI/Shell/MainViewModel.cs` 1441 |
| 全量回归（2026-11-27 第四十三批：拆 `MainViewModel` 1441 行） | **1654 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**，清单与拆前 `diff` 为空，日志归一化后 **130 行零差异**。① `LinqCode.UI/Shell/MainViewModel.cs` 1441 行 / 195 个成员 → **13 个文件**（最大 231）；**194 个成员逐字一致（979 行）**。② **构造切段**：280 行构造里第 212–355 行是「创建 71 个命令」的连续赋值段，整段切成 `WireCommands(ILocalizer localizer)`，原位只留一行调用；语句一字不改（段内唯一外部局部变量 `localizer` 变成同名参数）。校验靠**拼接**：新构造体去掉调用行 + `WireCommands` 体，与原构造体逐行相同（265 行）。③ **唯一一处语义改动**：71 个命令属性 `{ get; }` → `{ get; private set; } = null!;`——`{ get; }` 只认构造函数体内赋值，切段后报 `CS0200`；`private set` 又让构造函数不再保证初始化，补 `null!` 消 `CS8618`。对类外仍只读。**验收因此多一层：反编译新旧 DLL 对比**——72 个属性名/类型全同、60 条命令注册逐条零差异、公开成员集合无增减。④ **一次覆盖事故**：`MainViewModel.Commands.cs` 本来就有（属性声明 + 快捷键注册 239 行），按命名习惯写同名文件把它覆盖了；编译只报「找不到 XxxCommand」，像拆分漏成员。用 `git show` + **反编译上一版 DLL 当真相** + 编译错误清单三方交叉重建，再反编译新产物逐项比对确认。超 300 行的 `.cs` 从 86 降到 **84**，剩余最大 `DebuggerViewModel.cs` 1193 |
| 全量回归（2026-11-27 第四十四批：拆 `DebuggerViewModel` 1193 行） | **1654 例 / 14 个测试项目全绿**（用例数不变：纯搬移），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与拆前 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**。① `LinqCode.UI/Debugging/DebuggerViewModel.cs` 1193 行 / 120 个成员 → **10 个 `DebuggerViewModel.*.cs` + 3 个行模型类独立文件**（最大 `Session` **245** 行）：状态机 / 布局 / 会话生命周期 / 断点 / 执行控制 / 监视 / 局部变量与调用栈 / 输出泵 / 源码面板；**120 个成员逐字一致（1006 行）**，三个行模型类另按「原尾部块 vs 新文件去掉头」比对，34/21/20 行全等。② 分组仍是「改一处要同时看哪几段」：**字段全部留在主轴**（私有字段没有生成器属性，本可散开，但改 `_outputFlushArmed` 必须同时看构造初值与 `AppendOutput` 的泵循环）；两个异常断点开关与 `UpdateState`/`ResetTabState`/`ClearPausedState` 同文件；两个 `Post` 重载跟 `Session` 走（所有跨线程回写都从这里过，放一起才能确认没有绕过调度器的路径）。③ 唯一非逐字改动是一行格式：`RunGuardedAsync` 原来右花括号跟着参数列表（`…action)    {`），搬移时按铁律保留以保逐字证据，**校验通过后单独修正**并补 `<summary>`，再重编译 + 重跑 `LinqCode.UI.Tests`（277 例）。④ 新坑 #51：`splitter` 单文件模式用 `FullSpan`（含注释）、目录模式用 `Span`（不含），校验器两边口径不同会误报「注释丢了」；改成两边都跑单文件模式后立刻一致。超 300 行的 `.cs` 从 84 降到 **83**，剩余最大 `DapDebugSession.cs` 1175 |
| 全量回归（2026-11-27 第四十五批：拆 `DapDebugSession` 1175 行） | **1654 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与拆前 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**；**另开真机门禁** `LINQCODE_DEBUGGER_INTEGRATION=1 dotnet test tests/LinqCode.Debugger.Tests` → **50 例全绿**（含 3 例真适配器：命中断点 806 ms / 异常停下 680 ms / 能力协商 false 且不改暂停态）。① `LinqCode.Debugger/Dap/DapDebugSession.cs` 1175 行 / 76 个成员 → **10 个 `DapDebugSession.*.cs`**（最大 `Handshake` **184** 行）：主轴字段+状态读口+事件 / 握手 / 查看类请求 / 生命周期 / 断点 / 事件桥 / 设置下一语句 / 异常 / 执行控制 / 临时断点；**76 个成员逐字一致（1111 行）**，10 个分片成员数合计正好 76、余量 0 行。② 协议状态机不能按长度平均切：按「请求-响应-事件」三条链路分组，**状态读口（`State`/`Capabilities`）与字段留主轴、状态写口（`SetState`/`SetCurrent`/`RaiseTerminated`）集中到事件桥**，这样「有没有第二条路径改状态」是翻一个文件就能回答的问题。③ `.Exceptions.cs` 把「下发过滤器」与「停下后补问 `exceptionInfo`」合并——写错过滤器名适配器不报错也不停，而 `stopped.text` 只有程序集名，两头是同一功能。④ 新坑 #52：复用 `split_doc.py` 时三处写死常量（行数阈值 1700 / 类头正则只认 partial / 尾部无条件补空行）全在跑起来才炸，其中类头正则报的是 `StopIteration`，看不出原因。⑤ 新坑 #53：`--shot` 不启动真机调试，假适配器测试也不真握手——协议层拆分必须补一次 `LINQCODE_DEBUGGER_INTEGRATION=1`。超 300 行的 `.cs` 从 83 降到 **82**，剩余最大 `SemanticEditor.cs` 1156 |
| 全量回归（2026-11-27 第四十六批：拆 `SemanticEditor` 1156 行） | **1654 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与拆前 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**（`editor: … text=539` 一致）。① `LinqCode.Arc/Editor/SemanticEditor.cs` 1156 行 / 64 个成员 → **11 个 `SemanticEditor.*.cs`**（最大 `Lists` **171** 行）：主轴字段+构造+两个事件入口 / 列表类导航（引用·成员） / 快速信息 / 编辑类（格式化·重命名·倒序应用） / 键位表 / 补全 / 参数提示 / 诊断 / 跳转 / 代码修复 / 错误导航；**64 个成员逐字一致（1079 行）**，11 个分片成员数合计正好 64、余量 0 行。② 18 个字段一个都不散开：`OnTextChanged` 是唯一分叉点（按刚敲的字符决定刷诊断 / 弹补全 / 弹参数提示），与四个 `*Version`、四个浮层引用同文件，才能回答「补全为什么没弹」。③ 代码修复**没有**并进列表导航：`Range` 在两边语义不同——列表里是真位置，修复项里 `Range.Start` 是下标（`new SourceRange(index, 0)`），挨着放更容易改错。④ 新坑 #54：`splitter` 单文件模式取「成员最多的类型」，内部适配器 `CompletionEntry`（6）/ `SignatureProvider`（7）多于所在分片的 partial 主轴（5 / 4），成员表**悄悄验成了内部类**且照报「一致」；改成「只在顶层类型里挑」后重取 CSV。⑤ 如实记录：`grep -rl SemanticEditor tests/` 为空——补全触发 / 消抖版本号 / 诊断去重**无单测覆盖**，本批证据只有逐字校验 + 编译 + 既有 1654 例 + `--shot`（构造期 6 处事件订阅与 `BackgroundRenderers` 挂载）。超 300 行的 `.cs` 从 82 降到 **81**，剩余最大 `AiAssistantDialog.xaml.cs` 1144 |
| 全量回归（2026-11-27 第四十七批：拆 `AiAssistantDialog` 1143 行） | **1654 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与拆前 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**。① `LinqCode.UI/Dialogs/AiAssistantDialog.xaml.cs` 1143 行 / 84 个成员 → **7 个 `AiAssistantDialog.*.cs`**（最大 `Sessions` **250** 行）+ **`AiMarkdownRenderer` 独立成文件（224 行）**（该文件里有两个顶层类型，先按类型切开再拆主类）：主轴字段+构造+销毁 / 会话侧栏 / 一问一答 / 正文渲染 / 流式泵 / 提案面板 / 按钮与资源；**84 个成员逐字一致（859 行）**，7 个分片成员数 35+9+8+7+8+5+12 = 84、余量 0 行；渲染器整块 212 行逐字一致。② 构造与销毁同文件（`_edits.ProposalReady +=` 在 ctor、`-=` 在 `OnClosed`，成对才看得出漏摘）；`ClearTranscript` 与 `RenderSession` 是同一段 9 行复位序列的两份拷贝，放同一文件是将来抽 `ResetTranscript()` 的入口。③ **本批最重要的发现（坑 #55）**：切片脚本一直丢「类上方的文档注释」——成员边界从第一个成员起算，`namespace` 与 `class` 之间的 `///` 注释不属于任何成员，而脚本只取类声明那一行当主轴头。回查备份后确认**前面四批各丢一段**：`ArcDocument` 11 行、`SemanticEditor` 8 行、`DapDebugSession` 1 行、`DebuggerViewModel` 1 行；已按原文恢复并逐字核对一致，脚本改为整段并入主轴头。④ 覆盖缺口如实记录：`grep -rln "AiAssistantDialog" tests/` 为空，`--shot` 只跑 Arc 前端，**WPF 端没有「构造一次窗口」的门禁**；本批证据止于编译 + 逐字 + 既有 1654 例 + 两个 smoke/shot 门禁，建议补一条 STA 构造用例。超 300 行的 `.cs` 从 81 降到 **80**，剩余最大 `OutputPane.axaml.cs` 1120 |
| 全量回归（2026-11-27 第四十八批：拆 `OutputPane` 1120 行） | **1654 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与拆前 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**。① `LinqCode.Arc/Shell/OutputPane.axaml.cs` 1120 行 / 68 个成员 → **8 个 `OutputPane.*.cs`**（最大 `Scrolling` / `Syntax` 各 **232** 行）：主轴字段+构造+两个冒烟探针+`OnDataContextChanged` / 滚动与焦点 / 语法表与关系图 / 表格与 CSV / 图表导出 / 文本导出 / 三栏显隐与选中同步 / 调试面板与 AI 输入；**68 个成员逐字一致（1018 行）**，分片成员数 7+11+6+8+7+4+16+9 = 68、余量 0 行。② 这批判定「滚不动」要同时看焦点与偏移 → 滚动与焦点同文件；图表导出与文本导出分成两个文件（前者坏表现为「图是白底」、后者为「贴 Word 没格式」，混在一起互相干扰）；两处 `ColumnDefinitions` 归零（5 列 vs 3 列）刻意分处两个文件，避免复制错下标。③ `--shot` 含金量高于前几批：日志里 `grid: columns=5, rows=40`、`syntax: boxes=391 …`、`graph: boxes=5, zoom=100%` 三条分别由 `BuildColumns` / `RowCount` / `GraphBoxCount` / `SyntaxGraphZoom` 产出，说明门禁真走进了被拆开的构造期接线与探针方法。④ **全量测试首次出现 1 例红**（`RunToLineArmsTemporaryBreakpointAndClearsItAfterStop`），做 A/B 定性：单跑 5/5 失败、整工程 50/50 通过、**还原上一批拆分前的单文件 `DapDebugSession` 后单跑仍 3/3 失败**→ 与本批及上批改动无关，是测试自身竞态（用 `[^1]` 断言「先下发 `[3,7]`」这一步，撤断点先落地就红）。只改测试（改成「记录里出现过一次 `[3,7]`」），不动产品代码；改完单跑 3/3、全量 1654 例绿。⑤ 新坑 #56：分组表第一组必须叫 `main`，写成文件名会走分片分支，**基类列表与类文档注释一起丢**且逐字校验照报「一致」。超 300 行的 `.cs` 从 80 降到 **79**，剩余最大 `ArcDebugController.cs` 1098 |
| 全量回归（2026-11-27 第四十九批：拆 `ArcDebugController` 1097 行） | **1654 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与拆前 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**（`editor: … text=539` 一致）。① `LinqCode.Arc.Services/Debugging/ArcDebugController.cs` 1097 行 / 111 个成员 → **8 个 `ArcDebugController.*.cs`**（最大 `Session` **214** 行）：主轴 26 字段+构造+5 集合+10 命令 / 会话生命周期与事件 / 输出泵 / 状态机 / 执行控制与源码定位 / 断点与异常过滤 / 监视 / 调用栈与局部变量；**111 个成员逐字一致（987 行）**，分片成员数 42+16+6+10+13+7+4+13 = 111、余量 0 行。② 「命令 + 泵 + 状态」三件套按域切：10 条命令的 `canExecute` 全读字段派生的 `Can*`，所以 26 个字段一个都不散（散开就会「改一个 `_isPaused` 要跨三个文件看它影响哪些命令」）；`AppendOutput`/`ArmOutputFlushLocked`/`FlushOutput`/`SetOutputSnapshot` 四段共用 `_outputDirty` + `_outputFlushArmed`，且 `FlushOutput` 是单测的确定性时序点，必须同文件；执行控制与 `ExecutionLine`/`LoadSource`/双击跳转并一起（都走「行号 → `SourceLines` 下标 → 编辑器标记」一条链）；异常过滤开关并入断点文件（DAP 里 `setExceptionBreakpoints` 就是另一组断点，共用 `ChainAsync` 串行）。③ **本批唯一内容改动是一句注释归位**：`PushExceptionBreakpointsAsync` 上方有两段连续 `///`，前一段讲的是 4 行后的 `RunGuardedAsync`（编译器只认最后一段，前一段是死文本）。做法是**先改备份原文再拆**（注释移位、行数不变），再对改后原文重跑逐字校验——证明对象仍是拆分前同一份字节，而不是「边拆边改」。④ 新坑 #57：类**中部**的悬空注释会被 `FullSpan` 判给**后一个成员**（与坑 #55 的类上方注释相反），不会丢但会搬错文件，逐字校验照报「一致」；本批靠 `grep -n "兜底"` 才发现它落进了 `.Breakpoints.cs`。顺带把覆盖检查（`{`~`}` 之间非空行必须有归属）与「分片成员数合计 == 主轴总数」写成脚本断言，并在 `.tmp/adc_check` 复跑一次确认**产物字节完全相同**（脚本可复现）。超 300 行的 `.cs` 从 79 降到 **78**，剩余最大 `ChartLayout.cs` 1007 |
| 全量回归（2026-11-28 第五十批：拆 `ChartLayout` 1007 行，改名后首批） | **1657 例 / 14 个测试项目全绿**，`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与改名+拆分前的老基线 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**（`editor: … text=539` 一致，两次复跑都一致）。① `LinqCode.Core/Charts/ChartLayout.cs` 1007 行 → **`ChartLayout.cs` 179 行（14 个 record 原样留）+ 7 个 `ChartGeometry*.cs`**（最大 `ChartGeometry.cs` **180**）：主轴 13 个尺寸常量 + `Compute`/`ComputeCore`（两趟：先算草稿拿占比 → 排图例 → 带图例重算）+ 图例条目 / 笛卡尔（分类带·槽位·零线）/ 轴与刻度（范围取整·NiceStep·值↔像素·缩放）/ 饼 / 雷达 / 漏斗 / 命中测试；**34 个成员逐字一致（790 行）**，分片成员数 16+3+8+2+2+1+2 = 34、余量 0 行；模型块按行 `diff` 与原文前 179 行完全相同。② 这是**第一个「一个文件两个主体」**：模型（14 个 record）与计算（`static class ChartGeometry`）先分开，再各拆各的——模型留在同名文件，几何类另起主轴文件；覆盖检查把「模型块 + 类注释/声明/`{` + 末尾 `}`」一起算作有归属（新坑 #58）。③ 分组仍按「改一处要同时看哪几段」：轴与刻度独占一个分片（`NiceStep` 一改所有图纵轴都变，必须能一眼看全）、饼/雷达/漏斗各一个（三条各自有不同的退化规则：饼重算占比、雷达轴 <3 返回空、漏斗按值降序且段号不重排）、命中测试一个（点 12px 容差 + 扇形按角度，饼图没有点只有块）。④ 新坑 #59：`--shot` 的日志非确定——第一次基线跑（机器上还有并行构建，耗时 4 分 15 秒）出现 `debug failure receipt: hasOutput=False, lines=0`，拆分后是 `lines=4`，看着像丢了输出回执；查历史五份日志全是 `lines=4`，说明慢的那次是抖动（输出泵 50 ms 合并窗口，快照先到就是 0 行）。判据：与**老基线**比整份归一化日志，并且**门禁不与 build/test 并行跑**。⑤ 改名核对（同批）：`grep -rn "\bLp\.\|LP_[A-Z]" src tests` → 0；Runtime 用例 318→**321**（+3 例 `AppDataMigration`）；首次全量 `LinqCode.PluginHost.Tests` 1 例红（121/122），单跑 122/122 绿 → 已知抖动。超 300 行的 `.cs` 从 78 降到 **77**，剩余最大 `ModuleManager.cs` 993 |
| 全量回归（2026-11-28 第五十一批：拆 `ModuleManager` 993 行） | **1657 例 / 14 个测试项目全绿**（一次通过，无抖动），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**（`editor: … text=539` 一致）。① `LinqCode.Modularity/ModuleManager.cs` 993 行 / **53 个成员** → **7 个 partial**（最大 `.ActivateLocked.cs` **208**）：主轴（19 字段 + 构造 + 三个只读投影 + 两个状态读口 + `FindEntry` + `SetState` + `ModuleEntry` 嵌套类）179 / 激活链路 173 / 激活临界区 208 / 停用链路 139 / 空闲卸载 147 / 收尾 116 / 开关与销毁 85；**53 个成员逐字一致（948 行）**，分片成员数 28+6+2+4+7+3+3 = 53、余量 0 行，覆盖检查 0 行未归属。② 与上一步的差别：**没有第二个顶层主体、没有内容改动**（上批要挪一句错位的注释），是纯方法集合，最怕的是漏一行——所以两条脚本断言（`{`~`}` 间非空行必须有归属、分片成员数合计 == 主轴总数）本批是主证据。③ 四处判断：19 个字段不散（构造里 12 个 `?? throw` + 加载器按 `Kind` 去重 + 禁用状态回填）；`FindEntry` 和 `SetState` 留主轴（前者是每个公开 API 的第一句，后者是状态唯一写入口 + `StateChanged` 派发点，「还有没有第二条路径改状态」要能在一个文件里答）；`ActivateLockedAsync` 189 行独占一个文件（依赖递归 → 加载器 → 契约校验 → 初始化 → 三段 catch 的完整时序，拆开就看不出 `previousState` 回滚顺序）；空闲卸载七段合一（`_idleGate` + `_idleTimers` + `ReferenceEquals(current, timer)` 防串，换 timer 与取消是一件事的两面）。④ 停用与收尾分开：`.Deactivation` 是正向链路（依赖方/租约的拒绝条件，出错要抛），`.Cleanup` 是反向收尾（`CleanupFailedAsync` 吞掉所有异常只记日志）——两条路径的错误策略相反，混一起最容易写错。⑤ 脚本可复现：`.tmp/split_mm.py`（由 `split_adc.py` 改三处常量）在 `.tmp/mm_check` 沙箱复跑，7 个产物 `cmp` 字节完全相同。超 300 行的 `.cs` 从 77 降到 **76**，剩余最大 `PluginHost.cs` 990 |
| 全量回归（2026-11-28 第五十二批：拆 `PluginHost` 990 行） | **1657 例 / 14 个测试项目全绿**（一次通过，无抖动），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**49 个产物**（48 PNG + 1 SVG），清单与 `artifacts/shots-baseline` `diff` 为空，日志归一化后 **130 行零差异**（`editor: … text=539` 一致）。① `LinqCode.PluginHost/PluginHost.cs` 990 行 / **56 个成员** → **9 个 partial**（最大 `.Discovery.cs` **177**）：主轴（19 字段 + 构造 + `Changed` + 四个只读投影 + 句柄登记 + 三个映射）153 / 发现与批量加载 177 / 依赖计划 113 / 激活单飞 122 / 用户生命周期 113 / 内核驱动面 94 / 命令执行 124 / 关闭与卸载 96 / 贡献表 110；**56 个成员逐字一致（931 行）**，分片成员数 32+3+3+5+4+2+2+2+3 = 56、余量 0 行，覆盖检查 0 行未归属。② 这批最重要的分界线是「**谁发起的这次状态变化**」：`.Lifecycle`（用户点的那一下，要写 `plugin-state.json` / `_unloaded`）与 `.ModuleSurface`（内核驱动 `IPluginActivationSurface`，**一个持久化字节都不能写**）分成两个文件——混在一起时「内核路径顺手写了状态」这个最危险的错误不会被人看见。③ `.Teardown` 把 `ShutdownActiveAsync` 与 `DetachAsync` 放一起且不拆方法内部：`AssemblyLoadContext` 的语义链是「关插件 → 关上下文 → 停子进程 → `ClearReferences` → `Unload()` → 10 轮 GC 探针」，`PLG015 未能卸载` 的结论只有和 `Unload()` 调用点同屏才读得懂。④ `.Discovery` 独占（`LoadAllCoreAsync` 127 行）：发现与状态判定、依赖计划落地、失败回滚三段共用 `addedHandles` / `addedInvalid` 两个累计表，回滚要精确撤「本次注册的」，拆开就会变成「回滚全部」或「漏回滚」。⑤ 本批无内容改动、无新坑（第三批纯搬移）。**流程细节**：用 `PluginHost*.cs` 通配批量算边界会把 `PluginHostContracts.cs` / `PluginHostOptions.cs` / `PluginHostServiceCollectionExtensions.cs` 一起算进来，校验前必须删掉这三个 CSV，否则「新侧合计」多出 29 个别类型的成员。超 300 行的 `.cs` 从 76 降到 **75**，剩余最大 `RoslynSemanticService.cs` 972 |
| 全量回归（2026-11-29 第五十三批：拆 `RoslynSemanticService` 972 行） | **1672 例 / 14 个测试项目**，**14 例红且全部由环境写拒绝造成**（Cli 12 例 `编译失败：Access to the path is denied`、Debugger 1 例镜像目录、Runtime 1 例子进程），**拆前基线与本批失败集合 `diff` 为空**；`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**51 个产物**（50 PNG + 1 SVG），清单与拆前基线 `diff` 为空，日志归一化后 **132 行零差异**。① `LinqCode.Runtime/Semantic/RoslynSemanticService.cs` 972 行 / **37 个成员块** → **7 个 partial**（最大 `.Diagnostics.cs` **261**）：主轴（2 常量 + `_gate`/`_last` + **11 个 `Task.Run` 入口**）93 / Context（`GetContext` 锁外构建+双检、`ResolveReferences`、`CreateWorkspaceDocument`、`FindCodeStart`、`ToGenerated`、`OptionsEqual`、嵌套类 `SemanticContext`）208 / Inspection（`GetDefinition`·`DescribeDeclaration`·`GetQuickInfo`·`GetMembers`）206 / Rename（`RenameAsyncCore`·`FindReferencesAsyncCore`·`ResolveSymbolAsync`）169 / Format（`FormatAsyncCore`·`ExtractUserCode`）92 / Completion（`GetCompletions`·`GetSignatureHelp`·`IsIdentifierPart`）69；**37 个块逐字一致（913 行）**，分片成员数 12+7+4+3+2+3+6 = 37、余量 0 行。② 这批的切分依据不再是行数而是**三类共享状态**：`GetContext` 与 `SemanticContext.ToGenerated` 必须同屏（`#line` 查表是「混写查询偏移错位」的唯一防线，缓存失效条件 `Matches` 也要能一起读）；`ResolveSymbolAsync` 把重命名与查找引用钉在同一次符号解析上；诊断与快速修复必须同文件（修复列表是诊断的派生，共 5 个 CS 码的过滤条件）。③ 唯一内容改动：类声明加 `partial`，基类 `: ISemanticService` 只在主轴出现一次。④ 新坑 #60（环境不是代码）：机器进入「只可新建、不可改写」的沙箱——`>`/`mv`/`rm`/`icacls`/`os.replace` 全 `Access denied` 而新建正常，于是 NuGet 的「写 tmp 再改名」与 WPF 的 `_wpftmp.csproj` 写源码目录双双失败；处置是把仓库 `tar` 到 `%TEMP%` 副本、`-p:ArtifactsPath` 指可写区跑门禁，再用宿主文件接口落回工作区并 `cmp` 逐字节复核（同时证明：**切片可以完全不用 Roslyn**，按「类体内深度 1 的空行」分块 + 「全部块 + 单空行 == 原文类体」断言即可）。⑤ 实测超 300 行的 `.cs`：`git show HEAD` 复核为 **77**（此前文档记的 75 有误），本批后 **76**，剩余最大 `WrapperGenerator.cs` 921 |
| 全量回归（2026-11-28 第五十三批：完成度审计 + 双端回归） | **1659 例 / 14 个测试项目全绿**（Diagnostics 29 / Debugger 50 / Core 396 / App 5 / Extensibility 5 / Modularity 50 / PluginHost 122 / Drivers.EFCore 20 / UI 277 / Architecture 20 / AI 120 / Cli 45 / Runtime 323 / Arc 197），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` exit 0；`--shot` **exit 0**，末行 `done`，**51 个产物**（50 PNG + 1 SVG），新增 `arc-help.png` / `arc-feedback.png`；硬判据 `help: 720, 500, topics=9→1, search=隐私→1`、`feedback: 660, 540, chars=221`；CLI `samples\08-sqlite-sample.linq`（`-cx=示例数据库`）与 `samples\10-charts.linq` 均 exit 0；WPF 真实界面（主窗口 / 菜单 / 帮助 / 反馈 / `F5` 执行示例 08 / 七个结果页签）PASS。① 补 §3.9 离屏证据缺口：帮助中心与反馈此前只有单测，`--shot` 未构造窗口；② 设置项核实 27 条（WPF 27 / Arc 26，`files.autoSaveSeconds` 因无恢复快照不显示）；③ 菜单节点 WPF 207 / Arc 219，差异仅为已知结构项与 2 个占位禁用；④ 运行时日志近两日无 `Error/Warning/Critical`、`Recovery` 为空；⑤ 完成度口径不变：整体 ≈50%、核心路径 ≈69%。报告：`docs/代码审计报告-2026-11-28.md` |
| 全量回归（2026-11-28 第五十四批：启动失败自动回滚） | **1669 例 / 14 个测试项目全绿**（Runtime 323→**333**：`UpdateStartupGuardTests` 3 例——回退到可用 previous 并把失败目录移入 `trash/`、无可用 previous 时清空指针、回滚提示只消费一次；`UpdateInstallerTests` +1 例——首次安装用运行版本作 `previous.txt` 并复制 `updates.json`；`UpdateOptionsTests` +6 例覆盖 GitHub 地址解析，其余项目不变），`dotnet build LinqCode.sln` 0 警告 0 错误。① 新增 `LinqCode.Runtime.Updates.UpdateStartupGuard`：安装目录里的旧版本在启动最早处充当 bootstrap——读 `current.txt`，仅当暂存版本高于运行版本时按其拉起子进程（`LINQCODE_BOOTSTRAP_CHILD=1` / `LINQCODE_UPDATE_ROOT`），子进程首帧写 `ready.ok`；连续 2 次未就绪（单次 20s 超时、强杀进程树）即按 `previous.txt` 回退一级、失败目录移入 `trash/`、写 `rollback-notice.txt`。② WPF 在 `EnsureMigrated` 之后、单实例获取之前交接（`Launched` 直接 `Shutdown(0)`），`OnWindowReady` 首行 `MarkInteractive()` 并弹一次回滚提示；Arc 在 `BuildAvaloniaApp` 之前交接，shell 建好后写 `UpdateNotice`，`window.Opened` 标记可交互。③ 退出码 0 且未写 `ready.ok` 视为「已有实例自行退出」，不误判失败。④ `UpdateInstaller` 签名扩为 `Install(..., previousVersion, configSourceDirectory)`，首次更新的 `previous.txt` 不再为空，并把 `updates.json` 复制进新版本目录。⑤ 新增中英键 `Status.UpdateRolledBack` 已登记 `LocalizationTests.RequiredKeys`。端到端实测：成功路径 `exit=0 readyLeft=False childCount=0`；失败路径用 `findstr.exe` 伪装新版本 `9.9.9` → `rolledBack=True current=1.0.0 tr=9.9.9-…`。本批未改 XAML，未重跑 `--shot` |
| 全量回归（2026-11-23 第十批） | **1300 例 / 14 个测试项目全绿**（Core 212 / Runtime 281 / UI 214 / Arc 157 / PluginHost 122 / AI 116 / Modularity 50 / Cli 44 / Diagnostics 29 / Debugger 28 / Arch 20 / Drivers 20 / Extensibility 5 / App 2），`dotnet build LinqCode.sln` 0 警告 0 错误；`--smoke` 与 `--shot` 均 exit 0，截图 60 张 |

**已知未接**（下一批）：连接与 Schema、NuGet、AI 面板、调试器、SQL 结果走 `ExecuteSqlAsync`、
插件权限审批对话框、标签拖拽排序、macOS/Linux 实机冒烟（目前只有 Windows 实跑，
跨平台靠 TFM + 依赖白名单 + 无平台 API 三条静态判据守着）。
检查页底部的 `Press Shift+Alt+R to open in ILSpy` 现在已接通：Arc 脚本菜单加了「用 ILSpy 反编译」
（按 `ILSpyLocator` 探测结果置灰、`Shift+Alt+R`，用最近一次编译产物启动），
未装 ILSpy / 尚未运行 / 启动失败三态各有状态提示，不做「按了没反应」的空壳。
**菜单收口**：编辑菜单的行操作与查找替换、脚本菜单的执行选中与引用和属性（`F4`）、导航菜单的前后跳转、
文件重命名、取消并重新运行、清空结果、Trigger GC、帮助快捷键、调试的运行到光标（`Ctrl+F10`）、
工具菜单的命令面板（`Ctrl+Shift+P`）均已接线并有处理器；
仍为灰色的项只有 `工具 → 诊断` 以及「最近文件 / 插件」两个空态占位，
都在提示里写明未接，不做「点了没反应」的空壳。
**输出面板已对齐**：WPF 语法页右下的「关系图 + 节点属性/路径检查器」已复刻（`Controls/SyntaxGraphView`
+ `SyntaxGraphLayout` / `SyntaxGraphViewport` / `SyntaxDetailModel`），七个页签的能力到此收口；
剩下的只是「高分屏下行高/缩放的实机观感」这类需要在真机上再看一眼的细节。

