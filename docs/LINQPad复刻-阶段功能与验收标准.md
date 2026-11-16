# LINQPad 复刻：解决方案 · 项目 · 模块 · 方法与验收标准

> 配套文档：
> [开发架构文档](LINQPad复刻开发架构文档.md) ·
> [四子系统深挖](LINQPad复刻-四个子系统深挖.md) ·
> [编程与架构规范](LINQPad复刻-编程与架构规范.md) ·
> [架构增强设计](LINQPad复刻-架构增强设计.md) ·
> [阶段实施提示词](LINQPad复刻-阶段实施提示词.md) ·
> [文件格式与配置规范](LINQPad复刻-文件格式与配置规范.md) ·
> [依赖与许可证台账](LINQPad复刻-依赖与许可证台账.md) ·
> [安全与隐私规范](LINQPad复刻-安全与隐私规范.md) ·
> [发布与运维手册](LINQPad复刻-发布与运维手册.md)
> 版本：v2.4（补安全/运维验收挂钩）
> 用法：先看层级，再看项目，再看模块方法，最后按阶段门禁验收。

---

## 0. 层级与命名

### 0.1 四级结构

```
解决方案 Lp.sln
 └─ 项目（EXE / DLL）
     └─ 模块（一个项目内的职责分区）
         └─ 方法（公开签名 + 行为 + 验收）
```

### 0.2 命名规则

| 层级 | 规则 | 示例 |
|---|---|---|
| 解决方案 | `Lp.sln` | — |
| 项目 | `Lp.<域>` | `Lp.Runtime`、`Lp.UI` |
| 模块 | 项目内按职责命名 | `Compilation`、`Results` |
| 验收编号 | `AC-<项目缩写>-<模块缩写>-NN` | `AC-RT-CMP-01` |
| 阶段 | `M0`–`M8` | — |

### 0.3 方法签名约定

- 异步方法以 `Async` 结尾，`CancellationToken` 为最后一个参数。
- 返回集合用 `IReadOnlyList<T>` / `ImmutableArray<T>`。
- 可预期失败用 `Result<T>` / `TryX`；意外失败抛异常。
- 所有跨项目 DTO 定义在 `Lp.Abstractions` 或 `Lp.Protocol`。

### 0.4 项目类型图例

- **EXE**：可启动进程（`Lp.App`、`Lp.Host`、`Lp.Cli`）。
- **DLL**：类库（其余全部）。

---

## 1. 解决方案总览

### 1.1 项目清单

> 列「主要交付阶段」与 1.3 矩阵一致：只列有 ● 的阶段，○ 代表少量改动不单列。

| # | 项目 | 类型 | TFM | 主要交付阶段 | 职责 |
|---|---|---|---|---|---|
| 1 | `Lp.Core` | DLL | net10.0 | M0–M1 | 查询模型、对象图、文本工具、上限常量 |
| 2 | `Lp.Abstractions` | DLL | net10.0 | M0–M8 | 执行/结果契约、错误模型、DTO（全程随 API 演进） |
| 3 | `Lp.Protocol` | DLL | net10.0 | M0–M2、M6 | IPC 消息、握手、序列化、版本 |
| 4 | `Lp.Runtime` | DLL | net10.0 | M1–M4、M6 | 编译、执行编排、结果写出、设置、NuGet、查询文件 |
| 5 | `Lp.Platform.Abstractions` | DLL | net10.0 | M0、M7 | 平台能力接口 |
| 6 | `Lp.Platform.Windows` | DLL | net10.0-windows | M0、M5、M7 | DPAPI、注册表、Win32、WebView2、单实例 |
| 7 | `Lp.Platform.Mac` | DLL | net10.0 | M7 | Keychain、路径、单实例 |
| 8 | `Lp.Platform.Linux` | DLL | net10.0 | M7 | libsecret、XDG、单实例 |
| 9 | `Lp.Diagnostics` | DLL | net10.0 | M0、M2–M8 | 日志、脱敏、错误上报、全局兜底、性能埋点 |
| 10 | `Lp.Localization` | DLL | net10.0 | M0、M4、M8 | 资源、本地化器、内容回退 |
| 11 | `Lp.PluginHost` | DLL | net10.0 | M0、M6 | 插件发现、清单、加载、权限、健康 |
| 12 | `Lp.Extensibility` | DLL | net10.0 | M3、M6 | 对外 SDK：驱动、插件、命令、渲染、语言 |
| 13 | `Lp.Drivers.EFCore` | DLL | net10.0 | M3 | EF Core 静态/动态驱动、Schema、网格适配 |
| 14 | `Lp.AI` | DLL | net10.0 | **M8** | Provider、聊天、上下文、工具、审批、内联编辑 |
| 15 | `Lp.Debugger` | DLL | net10.0 | M5 | DAP 客户端、调试会话、断点、变量 |
| 16 | `Lp.Host` | **EXE** | net10.0 | M2、M5 | 脚本宿主进程：IPC 服务端、执行、输出捕获 |
| 17 | `Lp.UI` | DLL | net10.0-windows | M2–M8 | WPF 外壳、编辑器、结果、网格、Schema、对话框 |
| 18 | `Lp.Cli` | **EXE** | net10.0 | M4、M7 | 命令行入口、参数解析、格式化输出 |
| 19 | `Lp.App` | **EXE** | net10.0-windows | M0、M2、M7 | 组合根、生命周期、单实例、更新、便携模式 |
| 20 | `Lp.Modularity` | DLL | net10.0 | M7 后（架构优化 P1–P4） | 模块内核：注册/校验/图、懒激活、租约、贡献点、健康与卸载探针 |
| 21 | `Lp.InstructionAssistant` | **EXE** | net10.0-windows | M5 后（工具拆分） | 独立进程的指令助手，经工具栏外部工具目录启动 |
| 22 | `Lp.Core.Tests` | DLL | net10.0 | M0 | Core 单元测试 |
| 23 | `Lp.Runtime.Tests` | DLL | net10.0 | M1 | 编译/执行/设置集成测试 |
| 24 | `Lp.Architecture.Tests` | DLL | net10.0 | M0 | 依赖方向与禁止引用 |
| 25 | `Lp.AI.Tests` | DLL | net10.0 | M8 | AI Provider/Chat/工具/审批/diff/Safety |
| 26 | `Lp.Modularity.Tests` | DLL | net10.0 | M7 后 | 模块图、激活、租约、卸载与健康 |
| 27 | 其余模块测试项目 | DLL | net10.0 | 对应阶段 | 见 §18 |
| 28 | `Lp.Arc` | **EXE** | net10.0 | 前端重构（新增） | Avalonia + TKCode.Arc 界面层：只接服务层，与 WPF 版并行 |
| 29 | `Lp.Arc.Services` | DLL | net10.0 | 同上 | 新前端的服务层：文档/结果/插件/资源管理器/便携平台 + 组合根 `ArcComposition` |
| 30 | `Lp.Arc.Tests` | DLL | net10.0 | 同上 | 结果块解析与表格布局、文档与标签生命周期、插件菜单、便携平台标注、无界面组合根 |

### 1.2 依赖方向

```
Lp.App (EXE)
 ├─ Lp.UI ──────────────┐
 ├─ Lp.Cli ─────────────┤
 ├─ Lp.Host (EXE) ──────┤
 ├─ Lp.PluginHost ──────┤
 ├─ Lp.Drivers.EFCore ──┤
 ├─ Lp.AI ──────────────┤
 ├─ Lp.Modularity ──────┤
 └─ Lp.Debugger ────────┤
                        ▼
                 Lp.Runtime ── Lp.Protocol ── Lp.Abstractions ── Lp.Core
                        │
                        ├─ Lp.Diagnostics
                        ├─ Lp.Localization（仅外壳）
                        └─ Lp.Platform.Abstractions ← Platform.{Windows,Mac,Linux}

Lp.Extensibility ── Lp.Abstractions ── Lp.Core
Lp.Drivers.EFCore ── Lp.Extensibility

Lp.Arc (EXE，Avalonia 界面层) ── Lp.Abstractions / Lp.Localization
 └─ Lp.Arc.Services (DLL，服务层 + 组合根)
     ├─ 内核：Lp.Runtime ── Lp.Protocol ── Lp.Core
     ├─ 内核：Lp.Modularity ── Lp.Abstractions
     ├─ 插件：Lp.PluginHost ── Lp.Abstractions
     └─ 平台：Lp.Platform.Abstractions ←（Windows/Mac/Linux 各自实现）
（Lp.Arc 不引用 Lp.UI / Lp.App / Lp.Host / Lp.Core / Lp.Runtime / Lp.Modularity / Lp.PluginHost / Lp.Platform.*）
```

**硬约束**：`Lp.Core` 不引用 UI/网络/数据库；`Lp.Extensibility` 不引用 UI/Host/AI；`Lp.UI` 不引用 `Lp.Host`；
`Lp.Arc` 按 `ui + 服务 + 插件 + 内核` 分层——界面层不引用任何 WPF 前端工程、宿主内核与平台实现，
只认服务层 `Lp.Arc.Services` 与契约层；服务层是唯一同时接内核与插件的地方，且不得回头引用任何界面工程。

### 1.3 阶段交付矩阵

| 项目 | M0 | M1 | M2 | M3 | M4 | M5 | M6 | M7 | M8 |
|---|---|---|---|---|---|---|---|---|---|
| Lp.Core | ● | ● | ○ | ○ | ○ | ○ | ○ | ○ | ○ |
| Lp.Abstractions | ● | ● | ● | ● | ● | ● | ● | ● | ● |
| Lp.Protocol | ● |  | ● | ○ | ○ | ○ | ● | ○ | ○ |
| Lp.Runtime |  | ● | ● | ● | ● | ○ | ● | ○ | ○ |
| Platform.Abstractions | ● |  | ○ |  |  |  |  | ● | ○ |
| Platform.Windows | ● |  | ○ |  |  | ○ |  | ● | ○ |
| Platform.Mac / Linux |  |  |  |  |  |  |  | ● |  |
| Lp.Diagnostics | ● | ○ | ● | ● | ● | ● | ● | ● | ● |
| Lp.Localization | ● |  | ○ |  | ● | ○ | ○ | ○ | ● |
| Lp.PluginHost | ● |  |  |  |  |  | ● | ○ |  |
| Lp.Extensibility |  |  |  | ● | ○ |  | ● | ○ |  |
| Lp.Drivers.EFCore |  |  |  | ● | ○ |  | ○ | ○ |  |
| Lp.AI |  |  |  |  |  |  |  |  | ● |
| Lp.Debugger |  |  |  |  |  | ● |  |  | ○ |
| Lp.Host |  |  | ● | ○ | ○ | ● | ○ |  | ○ |
| Lp.UI |  |  | ● | ● | ● | ● | ● | ● | ● |
| Lp.Cli |  |  |  |  | ● |  |  | ● | ○ |
| Lp.App | ● |  | ● |  |  |  |  | ● | ○ |

图例：● 主要交付　○ 少量改动

> 架构优化 P1–P4 新增 `Lp.Modularity`（模块内核）与 `Lp.InstructionAssistant`（独立工具进程），不属于 M0–M8 阶段门禁；模块内核验收见 §22。

### 1.4 v1 范围与功能归属

> 本表是「复刻所有功能」与「v1 可交付」之间的唯一裁决口径。未列入本表的功能不得开工。

| 功能域 | 参考模块 | v1 | 阶段 | 说明 |
|---|---|---|---|---|
| 主窗口/标签/三棵树 | M01、M03 | 是 | M2/M4 | 三棵树先占位，M3 接 Schema |
| 命令/菜单/快捷键 | M02 | 是 | M4 | 命令注册表统一入口 |
| `.linq` 模型与格式 | M04 | 是 | M1 | 见[文件格式规范](LINQPad复刻-文件格式与配置规范.md) |
| 编辑器基础（高亮/折叠/查找） | M05 | 是 | M4 | AvalonEdit |
| Vi 模式 / 多光标 / 书签 | M05 | 否 | Backlog | v1 后按需 |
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
| 诊断与日志 | M22 | 是 | M0/M2 | 脱敏 + 兜底，见[安全规范](LINQPad复刻-安全与隐私规范.md) |
| 安全与隐私 | — | 是 | M3/M8 | 密钥存储、脱敏、SSRF、AI 写入审批 |
| 电子表格 / 绘图 / 透视 | M23 | 否 | Backlog | 不阻塞 v1 |
| `Uncapsulator` / `SumTypes` | M23 | 否 | Backlog | 保留命名空间占位 |
| 跨平台 GUI | — | 否 | v1.5+ | v1 仅 Windows GUI（D1） |
| Runtime/CLI 跨平台构建 | — | 是 | M7 | macOS/Linux 仅构建与冒烟 |

**非目标（v1 明确不做）**

1. 不做完整 T-SQL 解析器与查询计划可视化。
2. 不做 VB/F# 语言前端（保留 `Kind` 读取兼容）。
3. 不做 Copilot LSP / Claude Code 集成；**MCP 外部集成已纳入 M4**，边界见[安全规范 §5.1](LINQPad复刻-安全与隐私规范.md)。
4. 不做插件市场；插件签名校验与进程外插件宿主已落地，不再列为非目标。
5. 不做遥测与云端同步。

### 1.5 欠债登记规则

- 本表标「否」的功能：只在 Backlog 登记，不写代码、不建项目、不预埋 UI 入口。
- 确需预留：只允许**接口 + 空实现 + `NotImplementedException`**，并在代码注释标 `ponytail:` 与解锁阶段。
- 「v1.5 / Backlog」功能若要提前，必须先改本表并调整第 19 节门禁。

---

## 2. `Lp.Core`（DLL）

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

## 3. `Lp.Abstractions`（DLL）

**职责**：跨项目契约与 DTO，不含实现。
**依赖**：`Lp.Core`。

### 3.1 模块 `ExecutionContracts`

| 方法 | 说明 |
|---|---|
| `IQuerySession.StartAsync(CancellationToken)` | 启动会话 |
| `IQuerySession.ExecuteAsync(CompiledQuery, CancellationToken)` | 执行一次查询 |
| `IQuerySession.CancelAsync()` | 软取消 |
| `IQueryCompiler.CompileAsync(QueryDocument, CompileOptions, CancellationToken)` | 编译 |
| `IExecutionEngine.RunAsync(QueryDocument, IResultSink, CancellationToken)` | 端到端执行 |

**验收**：契约可被 `Lp.Host` 与 `Lp.UI` 同时实现/消费，无框架类型泄漏（AC-ABS-EX-01）。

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

**验收**：错误码稳定、消息键可本地化（AC-ABS-ER-01）；错误码前缀必须落在[编程与架构规范 §7.3 全局错误码段位](LINQPad复刻-编程与架构规范.md#73-全局错误码段位)内，插件沿用 `PLG###`。

### 3.4 模块 `PluginContracts`

| 类型 | 说明 |
|---|---|
| `IPlugin` | 插件入口（Initialize/Shutdown） |
| `IPluginContext` | 注册能力与获取服务 |
| `PluginMetadata` / `PluginCapabilities` | 元数据与能力标志 |

**验收**：契约不引用 UI/Host 类型（AC-ABS-PL-01）。

---

## 4. `Lp.Protocol`（DLL）

**职责**：GUI 与宿主进程的消息契约。
**依赖**：`Lp.Core`、`Lp.Abstractions`。

### 4.1 模块 `Messages`

| 类型 | 说明 |
|---|---|
| `HelloRequest/HelloResponse` | 握手与版本 |
| `ExecuteQueryRequest` | 执行请求（查询 ID、程序集、连接、参数） |
| `ResultChunk` | 结果块（序号、载荷） |
| `QueryStatus` | 状态（启动/运行/完成/取消/失败） |
| `ErrorPayload` | 跨进程错误 |

**验收**：消息字段只含可序列化 DTO（AC-PRO-MSG-01）。

### 4.2 模块 `Handshake`

| 方法 | 说明 |
|---|---|
| `ProtocolHandshake.NegotiateAsync(HelloRequest, CancellationToken)` | 版本协商 |
| `ProtocolVersion.IsCompatible(int remote)` | 兼容判定 |

**验收**：不支持版本返回拒绝原因，不无限重试（AC-PRO-HS-01）。

### 4.3 模块 `Serialization`

> **传输选型（ADR-0002）**：RPC 走 `StreamJsonRpc` over Named Pipe；`Framing` 仅用于结果大载荷的独立数据通道（不参与 RPC 请求/响应）。两者共用 `IMessageSerializer` 配置，不各自实现协议。

| 方法 | 说明 |
|---|---|
| `IMessageSerializer.Serialize<T>(T)` | 序列化 |
| `IMessageSerializer.Deserialize<T>(ReadOnlyMemory<byte>)` | 反序列化 |
| `Framing.WriteAsync(Stream, ReadOnlyMemory<byte>, CancellationToken)` | 长度前缀分帧 |
| `Framing.ReadAsync(Stream, CancellationToken)` | 读一帧 |

**验收**：1000 条消息压测无粘包/丢包（AC-PRO-SER-01）；单帧超限拒绝（AC-PRO-SER-02）。

---

## 5. `Lp.Runtime`（DLL）

**职责**：编译、执行编排、结果写出、设置、NuGet、查询文件。
**依赖**：`Lp.Core`、`Lp.Abstractions`、`Lp.Protocol`、`Lp.Diagnostics`。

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

## 6. `Lp.Platform` 族

### 6.1 `Lp.Platform.Abstractions`（DLL）

**模块**：`Capabilities`、`Paths`、`Security`、`Desktop`。

| 方法/属性 | 说明 |
|---|---|
| `IPlatformServices.Kind` / `Capabilities` | 平台与能力 |
| `IAppPaths.UserData` / `LocalData` / `Temp` / `Plugins` / `Recovery` | 路径 |
| `IPasswordStore.Protect(string)` / `Unprotect(string)` | 安全存储 |
| `IWebViewFactory.Create()` | 创建结果视图 |
| `ISingleInstance.TryAcquire(string)` / `ForwardAsync(string[])` | 单实例 |
| `IProcessLauncher.Start(ProcessStartOptions)` | 启动进程 |
| `IFileDialogService.OpenFile/SaveFile` | 文件对话框 |

**验收**：契约测试在三平台实现上跑通（AC-PLT-ABS-01）；能力标志与实际实现一致（AC-PLT-ABS-02）。

### 6.2 `Lp.Platform.Windows`（DLL）

**模块**：`Dpapi`、`Registry`、`Win32`、`WebView2`、`Theme`、`SingleInstance`。

| 方法 | 说明 |
|---|---|
| `DpapiPasswordStore.Protect/Unprotect` | DPAPI CurrentUser |
| `FileAssociation.Register(string ext, string command)` / `Unregister` | 文件关联 |
| `WebView2Factory.Create()` | 创建 WebView2 |
| `ThemeService.GetSystemTheme()` | 深浅色检测 |
| `MutexSingleInstance.TryAcquire(string)` | 命名互斥 |

**验收**：DPAPI 往返一致（AC-PLT-WIN-01）；关联注册/注销无残留（AC-PLT-WIN-02）；单实例第二次启动转发参数（AC-PLT-WIN-03）。

### 6.3 `Lp.Platform.Mac` / `Lp.Platform.Linux`（DLL，M7）

**模块**：`Keychain`/`Libsecret`、`Paths`、`SingleInstance`。
**验收**：契约测试通过（AC-PLT-UNIX-01）；无安全存储时要求主密码且不明文（AC-PLT-UNIX-02）。

---

## 7. `Lp.Diagnostics`（DLL）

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

## 8. `Lp.Localization`（DLL）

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

## 9. `Lp.PluginHost`（DLL）

**模块**：`Discovery`、`Manifest`、`Loader`、`Permissions`、`Health`。

| 方法 | 说明 |
|---|---|
| `PluginHost.LoadAllAsync(CancellationToken)` | 发现并加载全部 |
| `PluginHost.EnableAsync(string id)` / `DisableAsync` / `UnloadAsync` | 生命周期 |
| `PluginManifest.Load(string dir)` / `Validate()` / `IsCompatibleWithHost()` | 清单 |
| `PermissionBroker.RequestAsync(PluginPermissions, CancellationToken)` | 权限确认 |
| `PluginHealthMonitor.RecordFailure(string id)` / `ShouldDisable(string id)` | 熔断 |

**验收**：编号与[插件规范 §12](LINQPad复刻-插件规范.md#12-验收清单对应-ac-plg-)的 `AC-PLG-01`–`AC-PLG-12` 一一对应，本节只列 PluginHost 直接相关的 5 条。

| ID | 验收项 | 判定 |
|---|---|---|
| AC-PLG-04 | 初始化异常 | 该插件 Faulted，主程序可用 |
| AC-PLG-05 | 连续 3 次失败 | 自动 Disabled |
| AC-PLG-06 | 卸载 | 弱引用 GC 后为 null |
| AC-PLG-07 | 版本不兼容 | 拒绝加载并给出原因 |
| AC-PLG-08 | 权限拒绝 | 对应能力注册被拒 |

---

## 10. `Lp.Extensibility`（DLL）

**职责**：对外 SDK，第三方驱动/插件唯一引用入口。
**依赖**：`Lp.Abstractions`、`Lp.Core`。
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

## 11. `Lp.Drivers.EFCore`（DLL）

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

## 12. `Lp.AI`（DLL，M8，最后接入）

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

**安全与边界**：密钥只存 `ISecretStore`；默认拒绝外部重定向；工具结果统一截断；写工具只生成提案、绝不直接落盘；UI 只认 `Lp.Abstractions.Ai`，实现由组合根注入。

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
| AC-AI-08 | 架构 | `Lp.AI` 只引用 `Lp.Abstractions`；`Lp.UI` 不引用 `Lp.AI` |
| AC-AI-09 | 并发编辑 | 提案生成后文档变化，接受返回 `AI008` 并提示重新生成 |
| AC-AI-10 | 技能边界 | 用户技能默认禁用；越界 ID/路径、符号链接、超长提示词被拒绝 |
| AC-AI-11 | 记忆边界 | 记忆目录沙箱；覆盖非空内容需审批；活动记忆注入时标注“不受信任” |

### 12.1 M3 会话持久化

会话按 GUID 存 `%LOCALAPPDATA%/Lp/ai/sessions/{id}.json`，活动指针在 `sessions-state.json`；只写 `user`/`assistant` 文本。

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

## 13. `Lp.Debugger`（DLL）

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

---

## 14. `Lp.Host`（EXE）

**职责**：脚本宿主进程，唯一执行用户代码的进程。
**模块**：`Startup`、`IpcServer`、`QueryExecutor`、`OutputCapture`、`Lifetime`。

| 方法 | 说明 |
|---|---|
| `Program.Main(string[] args)` | 解析管道名/查询 ID，连接 GUI |
| `IpcServer.AcceptAsync(CancellationToken)` | 接受连接并握手 |
| `QueryExecutor.ExecuteAsync(ExecuteQueryRequest, CancellationToken)` | 加载程序集并执行 |
| `OutputCapture.Redirect()` | 重定向 Console 为结果消息 |
| `Heartbeat.Start(TimeSpan)` | 心跳上报 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-HOST-01 | 握手 | 版本不兼容明确拒绝 |
| AC-HOST-02 | 执行 | 正常返回结果块 |
| AC-HOST-03 | 异常 | 序列化错误，进程不退出（可继续下一查询） |
| AC-HOST-04 | 输出顺序 | Console 与 Dump 顺序一致 |
| AC-HOST-05 | 心跳 | GUI 侧 5 s 无心跳标记无响应 |

---

## 15. `Lp.UI`（DLL）

**职责**：WPF 外壳与所有视图。
**依赖**：`Lp.Abstractions`、`Lp.Protocol`、`Lp.Localization`、`Lp.Diagnostics`。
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
| `QueryInspectionService.InspectNativeAsync(...)` | 经 `Lp.Host --inspect` 对当前运行时已 JIT 的方法做 x64 反汇编（Iced，仅 Host 进程） |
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

## 16. `Lp.Cli`（EXE）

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

## 17. `Lp.App`（EXE）

**模块**：`CompositionRoot`、`Lifecycle`、`SingleInstance`、`Update`、`Portable`。

| 方法 | 说明 |
|---|---|
| `CompositionRoot.Build(string[] args)` | 组装服务与外壳 |
| `AppLifecycle.StartAsync(string[] args)` | 启动 UI 或 CLI |
| `SingleInstance.TryAcquire(string name)` / `ForwardAsync` | 单实例 |
| `UpdateService.CheckAsync/DownloadAsync/ApplyOnExit` | 更新 |
| `PortableMode.IsActive` / `DataRoot` | 便携检测 |

**验收**

| ID | 验收项 | 判定 |
|---|---|---|
| AC-APP-01 | 冷启动 | < 2.5 s 可输入 |
| AC-APP-02 | 便携模式 | 数据写入程序目录，不写注册表 |
| AC-APP-03 | 单实例 | 第二次启动转发参数 |
| AC-APP-04 | 更新失败 | 旧版本可启动，提示原因 |
| AC-APP-05 | 设置损坏 | 备份并默认启动 |

---

## 18. 测试项目

| 项目 | 类型 | 模块 | 验收 |
|---|---|---|---|
| `Lp.Core.Tests` | DLL | QueryModel/ObjectGraph/Text | 覆盖 ≥ 70%，含 4 个往返用例 |
| `Lp.Runtime.Tests` | DLL | Compilation/Execution/Settings | 编译/取消/崩溃/设置损坏 |
| `Lp.Architecture.Tests` | DLL | DependencyRules | 依赖方向硬约束全绿 |
| `Lp.AI.Tests` | DLL | Provider/Chat/Tools/Approval/InlineEdit/Safety | AI-01~09 的单测/集成覆盖 |
| `Lp.Modularity.Tests` | DLL | ModuleGraph/Activation/Lease/Unload | MOD-01~12 的单测/集成覆盖 |
| `Lp.UI.Tests` | DLL | Shell/Results/Grid/Commands/AIPanel | 视图模型与命令行为 |
| `Lp.Arc.Tests` | DLL | HtmlDumpParser/GridLayout/ArcDocument/ArcDocumentHost/ArcPluginService/ArcPlatformServices/ArcComposition | 结果块解析、列宽、编译-执行编排、标签生命周期、插件菜单与文本回写、便携平台能力标注、无界面组合根 |
| `Lp.Cli.Tests` | DLL | ArgParsing/Runner/Output | 参数、退出码、格式化输出 |
| `Lp.PluginHost.Tests` | DLL | Discovery/Manifest/Loader/Health | 清单 v2、隔离、熔断、卸载 |
| `Lp.Diagnostics.Tests` / `Lp.Debugger.Tests` / `Lp.Drivers.EFCore.Tests` / `Lp.Extensibility.Tests` / `Lp.App.Tests` | DLL | 对应模块 | 对应阶段 AC |

**架构测试必须覆盖**：

| ID | 断言 |
|---|---|
| AC-ARCH-01 | `Lp.Core` 引用的程序集不含 `PresentationFramework`、`System.Windows.Forms`、`System.Net.Http` |
| AC-ARCH-02 | `Lp.Extensibility` 不引用 `Lp.UI`、`Lp.Host`、`Lp.AI` |
| AC-ARCH-03 | `Lp.UI` 不引用 `Lp.Host`、`Lp.Runtime`、`Lp.Modularity`、`Lp.Diagnostics`、`Lp.PluginHost`、`Lp.Debugger`、`Lp.AI` |
| AC-ARCH-04 | `Lp.AI` 只引用 `Lp.Abstractions` |
| AC-ARCH-05 | `Lp.Modularity` 只引用 `Lp.Abstractions`；`Lp.App` 同时引用 Modularity 与 AI |
| AC-ARCH-06 | `Lp.Arc` 不引用 `Lp.UI`、`Lp.App`、`Lp.Host`（两个前端互不认识） |
| AC-ARCH-07 | `Lp.Arc` 只认服务层与契约层：引用 `Lp.Arc.Services` + `Lp.Abstractions`，**不**引用 `Lp.Core`/`Lp.Runtime`/`Lp.Modularity`/`Lp.PluginHost`/`Lp.Diagnostics`/`Lp.Debugger`/`Lp.Extensibility`/`Lp.Platform.*` |
| AC-ARCH-08 | `Lp.Arc.Services` 是唯一同时接内核与插件的地方：引用 `Lp.Runtime`+`Lp.Modularity`+`Lp.PluginHost`+`Lp.Platform.Abstractions`，且不引用 `Lp.Arc`/`Lp.UI`/`Lp.App` |
| AC-ARCH-09 | 跨平台硬约束：`Lp.Arc` 与 `Lp.Arc.Services` 的 TFM 均为 `net10.0`；源码（非注释行）不出现 `DllImport`/`Microsoft.Win32`/`RegistryKey`/`ProtectedData`/`new Mutex`/`Lp.Platform.Windows`/`Segoe`/`Avalonia.Win32`/`System.Windows.Forms` |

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
| M7 | Platform.Mac/Linux（仅 Runtime/CLI 可构建与冒烟，GUI 仍 Windows）；App.SingleInstance/Update/Portable；**本地全流程验收**（不含授权校验） | AC-PLT-UNIX-01/02、AC-APP-01~05、AC-OPS-01~06、AC-ARCH-01~03、全量回归 |
| M8 | **AI 全模块；UI.AIPanel**；接入 AI 后的全量回归 | AC-AI-01~06、AC-UI-AI-01/02、AC-SEC-04/06、全量回归 |

**门禁规则**：本阶段「必须完成」的模块全部通过对应验收，且通用 DoD（零警告、格式、测试、架构测试、无 P0、文档、示例、回滚方案）全部满足。

---

## 20. 追溯矩阵（项目 → 模块 → 阶段 → 验收前缀）

| 项目 | 模块 | 阶段（与 1.1/1.3 一致） | 验收前缀 |
|---|---|---|---|
| `Lp.Core` | QueryModel / ObjectGraph / Text / Limits | M0–M1 | `AC-CORE-*` |
| `Lp.Abstractions` | Execution / Results / Error / Plugin 契约 | M0–M8 | `AC-ABS-*` |
| `Lp.Protocol` | Messages / Handshake / Serialization | M0–M2、M6 | `AC-PRO-*` |
| `Lp.Runtime` | Compilation / Execution / Results / Settings / NuGet / QueryFiles | M1–M4、M6 | `AC-RT-*` |
| `Lp.Platform.Abstractions` | Capabilities / Paths / Security / Desktop | M0、M7 | `AC-PLT-ABS-*` |
| `Lp.Platform.Windows` | Dpapi / Registry / Win32 / WebView2 / Theme / SingleInstance | M0、M5、M7 | `AC-PLT-WIN-*` |
| `Lp.Platform.Mac/Linux` | Keychain/Libsecret / Paths / SingleInstance | M7 | `AC-PLT-UNIX-*` |
| `Lp.Diagnostics` | Logging / Redaction / ErrorReporting / CrashGuard / Performance | M0、M2–M8 | `AC-DIAG-*` |
| `Lp.Localization` | Resources / Locator / ContentFallback | M0、M4、M8 | `AC-LOC-*` |
| `Lp.PluginHost` | Discovery / Manifest / Loader / Permissions / Health | M0、M6 | `AC-PLG-*` |
| `Lp.Extensibility` | Driver / Plugin / Commands / Renderers / Languages | M3、M6 | `AC-EXT-*` |
| `Lp.Drivers.EFCore` | Static / Dynamic / Schema / GridAdapter | M3 | `AC-DRV-*` |
| `Lp.AI` | Providers / Chat / Context / Tools / Approval / InlineEdit / Safety | **M8** | `AC-AI-*` |
| `Lp.Debugger` | DapClient / Session / Breakpoints / Variables | M5 | `AC-DBG-*` |
| `Lp.Host` | Startup / IpcServer / QueryExecutor / OutputCapture / Lifetime | M2、M5 | `AC-HOST-*` |
| `Lp.UI` | Shell / Editor / Semantic / Results / Grid / Schema / Dialogs / AIPanel / DebugPanel / Commands | M2–M8 | `AC-UI-*` |
| `Lp.Arc.Services` | Documents / Results / Plugins / Explorer / Platform / Composition | M2–M8 | `AC-ARC-SVC-*`（见 §23） |
| `Lp.Cli` | ArgParsing / Runner / Output / ExitCodes | M4、M7 | `AC-CLI-*` |
| `Lp.App` | CompositionRoot / Lifecycle / SingleInstance / Update / Portable | M0、M2、M7 | `AC-APP-*` |
| 安全（跨切面） | Secrets / Redaction / Egress / Export / AI Write | M3、M6、M8 | `AC-SEC-*`（[安全规范](LINQPad复刻-安全与隐私规范.md)） |
| 发布运维（跨切面） | Install / Update / Rollback / Portable / SupportBundle | M7 | `AC-OPS-*`（[运维手册](LINQPad复刻-发布与运维手册.md)） |
| 测试项目 | Unit / Integration / Architecture | M0–M8 | `AC-ARCH-*` |

---

## 21. 使用建议

1. **排期**：以第 19 节为准，一个阶段 = 一批项目/模块 + 一组验收前缀。
2. **AI 最后**：严格按 M0→M7→M8 推进。M0–M7 期间不写 AI 业务代码，只保留契约占位；M7 的「本地全流程验收」通过后才启动 M8。
3. **任务拆分**：一个模块一张任务卡，方法表就是任务卡里的「实现清单」。
4. **验收**：按 `AC-<项目>-<模块>-NN` 建测试用例，编号与测试方法一一对应。
5. **变更**：新增方法先加到对应模块表，再补验收编号；不允许「有实现无验收」。
6. **阶段提示词**：每个阶段的实施提示词、重点、可忽略项、联动项见 [阶段实施提示词](LINQPad复刻-阶段实施提示词.md)。
7. **格式与依赖**：磁盘格式以 [文件格式与配置规范](LINQPad复刻-文件格式与配置规范.md) 为准；新增依赖必须先登记到 [依赖与许可证台账](LINQPad复刻-依赖与许可证台账.md)。
8. **范围裁决**：v1 做什么以 1.4 节为准；表外功能一律不开工。
9. **安全**：密钥、脱敏、出网、导出、AI 写入以 [安全与隐私规范](LINQPad复刻-安全与隐私规范.md) 为准；`AC-SEC-*` 随对应阶段验收。
10. **发布**：安装、更新、回滚、便携、支持包以 [发布与运维手册](LINQPad复刻-发布与运维手册.md) 为准；M7 门禁含 `AC-OPS-01~06`。

---

## 22. 架构优化补充验收（P1–P6）

> 依据：[内核组合插件优化方案](LINQPad复刻-内核组合插件优化方案.md) §7.8/§8.8/§11 与[架构优化验收报告](LINQPad复刻-架构优化验收报告.md)。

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
| AC-MOD-13 | 回退通道 | `LP_MODULES_RUNTIME=legacy` 时 `ActivateStartupAsync` 不激活任何模块（状态保持 `Registered`），应用仍可用容器注册的服务；未知值按 `v2` 处理 |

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
| AC-OPS-08 | 清单能被发布产物自己验签 | `Lp.Arc.exe --update-check <manifest> --package <zip> --public-key <pem>` 退出码 0（读取 + 验签 + 哈希三段都过）；把清单 `notes` 改一个字符后同命令退出码 1，报告写明「签名与清单内容不匹配」 |
| AC-OPS-09 | 篡改安装包被拒 | 清单不动、把 zip 改 1 字节 → 验签仍通过但哈希段失败，退出码 1 并打印清单值/实际值 |
| AC-OPS-10 | 通道、降级与最低版本 | 通道不一致 → `ChannelMismatch` 且不提示安装；清单版本低于本地 → `DowngradeRejected`；本地版本低于 `minVersion` 且清单更高 → `Available` + `IsMandatory`；清单版本不高于本地却声明更高的 `minVersion` → `ManifestInconsistent` |

以上三条由 `Lp.Core.Tests`（40 条）覆盖判定逻辑，`package-arc.ps1` 每次发布实跑 AC-OPS-08/09 两条真门禁
（篡改自检固定执行，不通过则删除 zip 与清单并退出码 1）。客户端「下载安装」尚未实现，见运维手册 §4.1。

### 22.3 AI 补充

AI-01~09 见 §12；其中 AI-07/08/09 已由 `Lp.AI.Tests` 与 `Lp.Architecture.Tests` 覆盖，AI-01 首字延迟需真实 Provider 手工验收（报告记录未实测原因）。

### 22.4 P6 回归命令

```powershell
dotnet restore Lp.sln --locked-mode
dotnet build Lp.sln -c Release -warnaserror
dotnet test Lp.sln -c Release --no-build
```

手工：插件未加载可见 → 首次点击激活 → 管理器停用/卸载 → 诊断/导出 → AI 面板与 5 工具 → 示例脚本 CLI 冒烟。

---

## 23. `Lp.Arc`（Avalonia 前端）+ `Lp.Arc.Services`（服务层）

第二个界面。目的不是替代 `Lp.UI`，而是验证两句话在真实代码里成立：
「功能与界面分离」——同一套编译/执行/结果管线，换个 UI 框架能原样接上；
「Avalonia 跨平台」——界面层不含任何平台依赖，能编译成 `net10.0` 并跑到 Windows/macOS/Linux。

### 23.1 定位、分层与边界

分四层，方向单行、不许回环：

```
ui        Lp.Arc            (EXE)   只画：窗口/面板/样式/图标，零业务
  │  ProjectReference
服务      Lp.Arc.Services   (DLL)   文档·结果·插件·资源管理器·便携平台 + 组合根 ArcComposition
  │  ProjectReference
插件/内核  Lp.PluginHost · Lp.Runtime · Lp.Modularity · Lp.Platform.Abstractions
```

| 项 | `Lp.Arc`（ui） | `Lp.Arc.Services`（服务） |
|---|---|---|
| TFM | `net10.0`（**不是** `net10.0-windows`） | `net10.0` |
| 界面库 | Avalonia 12.1.6 + TKCode.Arc 1.1.0 + AvaloniaEdit 12.0.0 | 无（只有 DI + Logging） |
| 引用 | `Lp.Arc.Services`、`Lp.Abstractions`、`Lp.Localization` | `Lp.Abstractions`、`Lp.Core`、`Lp.Runtime`、`Lp.Modularity`、`Lp.PluginHost`、`Lp.Platform.Abstractions` |
| 明确不引用 | `Lp.UI`、`Lp.App`、`Lp.Host`、`Lp.Core`、`Lp.Runtime`、`Lp.Modularity`、`Lp.PluginHost`、`Lp.Platform.*` | `Lp.Arc`、`Lp.UI`、`Lp.App` |
| 组合根 | 无（`App.axaml.cs` 只调服务层的 `ArcComposition.Create`） | `ArcComposition.Create(ArcStartupOptions)` |
| 验收锚点 | `AC-ARCH-06/07/09` | `AC-ARCH-08/09` |

**为什么 Avalonia 12 是硬绑定**：`TKCode.Arc` 的 nuspec 声明 `Avalonia [12.1.5, 13.0.0)`，
低于 12.1.5 直接还原失败；升 Avalonia 前先看 Arc 的 `build/Versions.props`。

**跨平台的四条硬约束**（都由架构测试守着，不是口头约定）：

| 约束 | 违规后果 | 实现手法 |
|---|---|---|
| TFM 必须是 `net10.0` | 写成 `-windows` 就再也引不到非 Windows 运行时 | `Assert.Equal("net10.0", TFM)` |
| 不许引用 `Lp.Platform.Windows` | 它是 `net10.0-windows`（DPAPI/注册表/命名互斥体），便携工程根本引不了 | 便携实现 `ArcPlatformServices` 只依赖 `Lp.Platform.Abstractions` |
| 不许平台字体 | `Segoe MDL2 Assets` 在 macOS/Linux 上缺字，图标变豆腐块 | 图标改 `Assets/Icons.cs` 里的 `Geometry.Parse("F0 M…")` 矢量 |
| 不许 Win32 调用 | `SendMessage(WM_NCLBUTTONDOWN)` 拖窗口只有 Windows 有 | 标题栏拖动改 Avalonia 的 `BeginMoveDrag(e)` |

平台差异的**唯一**入口是 `ArcPlatformServices`，而且它的 `Capabilities` 只报真正做了的两项
（`SingleInstance`、`SystemTheme`）：单实例用「独占打开锁文件」（三系统都成立，不用命名互斥体），
凭据存储 `IsAvailable => false` 且只存内存——宁可不持久化，也不把口令降级成明文写盘。

### 23.2 复刻 WPF 的布局

以 `Lp.UI/Shell/MainWindow.xaml`（697 行）+ `Themes/BaseTheme.xaml`（774 行）为基准，
尺寸与分区逐项对齐，换框架不换布局：

| 区域 | 尺寸 | 内容 |
|---|---|---|
| 自绘标题栏 | 高 **38** | 18px 圆角 logo + 菜单（文件/编辑/导航/视图/查询/调试/工具/AI/帮助，与 WPF `MenuBar` 同构）+ 居中「LINQPad 复刻」+ **252×26** 全局搜索（`Ctrl+Q`）+ 三枚窗口按钮（46×38，关闭态 `Danger` 底） |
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
| 写 C# 查询 | `Lp.Arc/Shell/DocumentPane.axaml` + `Editor/EditorHighlighting.cs` | AvaloniaEdit + 自建 xshd，按主题注入色值 |
| 多标签 | `Lp.Arc.Services/Documents/ArcDocumentHost.cs` | 每个标签一个 `ArcDocument` + 一份常驻面板；`Ctrl+N` 新建、`Ctrl+Shift+N` 按当前语言/运行时新建、`Ctrl+W` 关闭、中键关闭 |
| 标签状态 | `ArcDocument.IsStale` / `HasError` | 跑完又改代码 → 标题带 `*`；上次失败 → 标签红点 |
| 编译 | `ArcDocument.RunAsync` → `IQueryCompiler` | `EmitPdb=false`，行列号来自 `DiagnosticInfo` |
| 执行 | `IQuerySessionFactory.Create` + `UseProcessIsolation=false` | 进程内会话；`Lp.Host.exe` 还没随新前端发布 |
| 结果呈现 | `Results/ArcResultSink.cs` → `DocumentResult` | 文本 / 表格 / 错误 / 诊断四类块，按子类选模板 |
| HTML 结果 | `Results/HtmlDumpParser.cs` | 把 `lp-dump` 标记还原成原生表格，不引 WebView |
| 输出面板 | `Shell/OutputPane.axaml(.cs)` + `Services/Output/*` | 结果/表达式/SQL/检查/语法/调试/AI 七个页签，含分页、复制、导出 CSV、三栏反汇编、语法树（表格 + 关系图 + 属性 + 路径）；详见 23.6 |
| 取消 | `CancelCommand` → `IQuerySession.CancelAsync` | 先软取消，再由会话强杀；`脚本 → 取消并重新运行` 会等 `IsRunning` 落点后再起跑 |
| 运行控制 | `MainWindow.axaml.cs` + `ArcDocument` | 取消并重新运行 / 清空结果 / 触发 GC（`Script → Trigger GC`，状态栏回显前后内存） |
| 插件菜单 | `Plugins/ArcPluginService.cs` | 订阅宿主的 `Changed`，把命令表映射成菜单项；插件写回的文本落到当前标签 |
| 脚本/示例 | `Explorer/ArcExplorerService.cs` | 脚本目录走 `IAppPaths`（不写死 `%LOCALAPPDATA%`）；3 个内置示例 |
| 主题 | `MainWindow.ApplyTheme` + `ArcTheme.Apply` | 明/暗切换同时重设编辑器着色与 `RequestedThemeVariant` |
| 文件 | `MainWindow` + `ArcDocumentHost` + `IQueryFileService` | 打开（`Ctrl+O`，Avalonia `StorageProvider`）/ 保存（`Ctrl+S`）/ 另存为（`Ctrl+Shift+S`）/ 全部保存 / 重命名 / 最近文件 / 重新加载 / 打开所在文件夹；脏标记 `*`，关标签与关窗前逐个「保存 / 放弃 / 取消」 |
| 设置 | `Services/Settings/ArcSettingsStore` + `Dialogs/OptionsDialog` | 独立 `arc/settings.json`（不抢 WPF 的 `settings.json`）；语言 / 主题 / 字号 / 换行 / 热重载 / 面板显隐 / 进程隔离 / 软硬取消超时；保存走临时文件 + 原子替换，坏 JSON 回默认值 |
| 编辑命令 | `Shell/DocumentPane.axaml.cs` + `MainWindow.axaml.cs` | 撤销 / 重做 / 剪切 / 复制 / 粘贴 / 全选直接转给当前 `TextEditor`；查找 / 查找下一个 / 上一个（`Ctrl+F` / `F3` / `Shift+F3`，带绕回）；转到行（`Ctrl+G`）；复制行 / 上移 / 下移（`Ctrl+D` / `Alt+Up` / `Alt+Down`）；切换、添加、移除行注释（`Ctrl+/`）；字号增大 / 减小 / 重置（`Ctrl+OemPlus` / `Ctrl+OemMinus` / `Ctrl+0`）并落盘 |
| 帮助 | `Dialogs/ShortcutsDialog.axaml` | `帮助 → 快捷键` 列出实际已接的键位；`关于` 写明本前端已接与未接范围 |
| 剪贴板 | `Lp.Arc/Platform/AvaloniaClipboardBackend.cs` | 实现服务层 `IArcClipboard`，由组合根桥接到插件宿主 |

### 23.4 分层的三个接线细节

1. **剪贴板要跨两层**：插件宿主需要 `IPluginClipboardBackend`（在 `Lp.PluginHost`），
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
   `Avalonia.Themes.Fluent` 包；缺这层还会连带报「找不到 `Lp.Arc.App` 的预编译 XAML」——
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

### 23.6 输出面板（复刻 `ResultsView` + `GridView` + `InspectionPanel` + `SyntaxTreeTableView`）

七个页签一次做齐，界面在 `Lp.Arc/Shell/OutputPane.axaml`，判断全在 `Lp.Arc.Services/Output`。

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
| 调试 / AI | 未接入，页签给明确说明 | — | — |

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
    只把客户区延伸进标题栏，系统仍会画自己的标题（实机截图里「LINQPad 复刻」盖在「文件(F)」上）。
    用 Avalonia 12 的 `WindowDecorations="BorderOnly"` 保留边框与缩放、去掉系统标题栏；
    `SystemDecorations` 已过时（AVLN5001），不要再写。离屏 `--shot` 拍不到这层系统 chrome，
    必须用真实桌面 `CopyFromScreen` 复核。

### 23.8 验收

```bash
# 冒烟：同一组合根跑两个标签，结论写进 artifacts/smoke/arc-smoke.txt
./artifacts/bin/Lp.Arc/debug/Lp.Arc.exe --smoke --out artifacts/smoke/arc-smoke.txt

# 离屏渲染：明暗两张 + 切标签两张 + 输出页签五张 + 关系图两张（浅色 + 深色，不需要真实桌面）
./artifacts/bin/Lp.Arc/debug/Lp.Arc.exe --shot --out-dir artifacts/shots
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
| `artifacts/shots/arc-shot.log` | 每个页签一行 `tab X ready in N ms`，末行 `done`（无 `Collection was modified`） |
| `artifacts/shots/arc-options.png` | 选项对话框：语言 / 进程隔离 / 结果面板 / 软硬取消超时 / 重启提示 / 保存与取消，控件与文案均已本地化 |
| `tests/Lp.Arc.Tests` | **126 例全绿**：检查页新增「所有方法带标题行」「`Main` 入口可见」「跨方法同偏移不串选中」三个用例，并保留 IL 注释分列、原生相对地址、原生失败提示等原有覆盖 |
| `Lp.Architecture.Tests` | **20 例全绿**，含 `AC-ARCH-06/07/08/09` |
| 全量回归 | **1009 例 / 14 个测试项目全绿**，`dotnet build Lp.sln` 0 警告 0 错误 |

**已知未接**（下一批）：连接与 Schema、NuGet、AI 面板、调试器、SQL 结果走 `ExecuteSqlAsync`、
插件权限审批对话框、标签拖拽排序、macOS/Linux 实机冒烟（目前只有 Windows 实跑，
跨平台靠 TFM + 依赖白名单 + 无平台 API 三条静态判据守着）。
检查页底部的 `Press Shift+Alt+R to open in ILSpy` 没有照搬：Arc 还没接 ILSpy 启动协议，
显示一条按了没反应的快捷键比不显示更差；等外部工具链接通后再补这一行。
**菜单收口**：编辑菜单的行操作、文件重命名、取消并重新运行、清空结果、Trigger GC、帮助快捷键
均已接线并有处理器；仍为灰色的项（执行选中、引用/NuGet、调试、连接、命令面板、AI）在
`关于` 与禁用项提示里明确标为未接，不做「点了没反应」的空壳。
**输出面板已对齐**：WPF 语法页右下的「关系图 + 节点属性/路径检查器」已复刻（`Controls/SyntaxGraphView`
+ `SyntaxGraphLayout` / `SyntaxGraphViewport` / `SyntaxDetailModel`），七个页签的能力到此收口；
剩下的只是「高分屏下行高/缩放的实机观感」这类需要在真机上再看一眼的细节。

