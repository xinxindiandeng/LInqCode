# 参考LinqPad：阶段实施提示词

> 配套文档：
> [开发架构文档](LINQCode开发架构文档.md) ·
> [阶段功能与验收标准](LINQCode-阶段功能与验收标准.md) ·
> [编程与架构规范](LINQCode-编程与架构规范.md) ·
> [架构增强设计](LINQCode-架构增强设计.md) ·
> [插件规范](LINQCode-插件规范.md) ·
> [文件格式与配置规范](LINQCode-文件格式与配置规范.md) ·
> [依赖与许可证台账](LINQCode-依赖与许可证台账.md) ·
> [安全与隐私规范](LINQCode-安全与隐私规范.md) ·
> [发布与运维手册](LINQCode-发布与运维手册.md)
> 版本：v1.2（接入安全与发布运维文档）
> 用途：每个阶段开一个新会话，粘贴「通用前置块 + 本阶段提示词」，让实施者只做当前阶段的事。

---

## 0. 使用方式

1. **一个阶段一个会话**：不要把 M0 和 M2 混在一个会话里，上下文会互相污染。
2. **顺序固定**：M0 → M1 → M2 → M3 → M4 → M5 → M6 → M7 → M8。**M8（AI）必须最后**。
3. **三段式输入**：通用前置块 + 阶段提示词 +（可选）上一阶段遗留问题清单。
4. **阶段完成判据**：本阶段门禁 AC 全绿 + `dotnet build` 零警告 + 全量测试通过 + 可演示。
5. **不允许跨阶段预埋业务代码**：可以留接口/空实现，不可以提前写 AI、插件 UI、跨平台实现。

### 0.1 为什么 AI 放最后

AI 的工具（读脚本、写脚本、取错误、取 Schema、运行脚本）全部依赖前面阶段的能力：

| AI 工具 | 依赖阶段 | 依赖能力 |
|---|---|---|
| 读/写当前脚本 | M4 | 编辑器文档模型与变更通知 |
| 取编译错误 | M1 | 结构化诊断 |
| 运行脚本并取结果 | M2 | 执行会话 + 结果管线 |
| 取 Schema / 表结构 | M3 | 驱动与 Schema 模型 |
| 内联 diff 应用 | M4 | 编辑器装饰层 |
| 密钥存储 | M0 | 平台密码存储 |

前置没跑通就接 AI，等于把所有未验证问题叠在 AI 上，无法定位。

---

## 1. 通用前置块（每个会话都粘）

```text
你是本项目的实施工程师。工作区：g:\学习demo\CsharpDemo\LinqPadDemo

先读这些文档（按顺序）：
1. docs/LINQCode-阶段功能与验收标准.md —— 层级、项目、模块、方法、AC 编号
2. docs/LINQCode-编程与架构规范.md —— 命名、分层、依赖方向、反例
3. docs/LINQCode-架构增强设计.md —— 契约层、组合根、异常、本地化、平台抽象
4. docs/LINQCode-文件格式与配置规范.md —— 磁盘格式、schema、原子写、迁移
5. docs/LINQCode-依赖与许可证台账.md —— 允许的依赖与许可证、版本锁定
6. 本阶段涉及的其它文档（见阶段提示词）

硬性规则：
- 只实现我指定的阶段，不提前做后续阶段。特别地：M0–M7 不写任何 AI 业务代码，只允许空接口/占位。
- 先给实施计划（要改/新建的文件、模块、AC 覆盖、风险），我确认后再写代码。
- 复用优先：已有工具方法、契约、项目结构先用；不新增未在文档中声明的依赖或项目。
- 新增任何第三方依赖前，先登记到《依赖与许可证台账》并确认许可证允许；未登记不得合入。
- 依赖方向不可破：Core 不引用 UI/网络/数据库；UI 不引用 Host；Extensibility 不引用 UI/Host/AI。
- 每个公开方法都要能对应到文档里的模块方法与 AC 编号；不允许“有实现无验收”。
- 单个类不超过 300 行，方法不超过 40 行，参数不超过 5 个。
- 中文注释；只在逻辑不直观处写注释，不写废话注释。
- 异常按四类处理：Expected（Result）、Recoverable（捕获+提示）、Fault（兜底+日志）、Fatal（安全退出）。不吞异常。
- 错误码必须落在《编程与架构规范》§7.3 的段位内（CORE/RT/PRO/HOST/DB/UI/SET/AI），插件沿用 `PLG###`；新增码必须同时有 zh-Hans 与 en 资源。
- 完成后输出：
  1) 改动文件清单；
  2) AC 逐条结果（通过/未通过/未覆盖 + 原因）；
  3) dotnet build 与 dotnet test 的真实输出摘要；
  4) 本阶段遗留问题与下一阶段需要注意的联动点。
- 不要修改 docs/ 之外的探测产物，不要反编译或破解参考程序。
```

---

## 2. 阶段索引

| 阶段 | 一句话目标 | 可演示产物 | 门禁 |
|---|---|---|---|
| M0 | 解决方案骨架与契约先行 | `dotnet build` 通过、架构测试全绿 | AC-ARCH-01~03、AC-DIAG、AC-LOC-01/02、AC-PLT-WIN-01 |
| M1 | 查询模型与编译 | 编译 `.linq` 出 DLL/PDB，诊断到行列 | AC-CORE-*、AC-RT-CMP-*、AC-EXT-03 |
| M2 | 执行隔离与结果 | 窗口里 F5 看到 `2`，可取消、宿主崩溃不退出 | AC-RT-EXE/RES、AC-PRO-*、AC-HOST-*、AC-UI-SHELL/RES |
| M3 | 数据与 SQL | 连库、浏览表、LINQ 出网格 | AC-EXT、AC-DRV、AC-RT-SET/NUG、AC-UI-GRID/SCH、AC-SEC-01~03/05 |
| M4 | 生产力 | 补全/诊断/CLI/多语言可用 | AC-UI-ED/SEM/CMD、AC-RT-QF、AC-CLI、AC-LOC-03/04 |
| M5 | 调试 | 断点命中看到变量 | AC-DBG、AC-UI-DBG |
| M6 | 插件 | 示例插件加载/禁用/卸载 | AC-PLG-01~12、AC-EXT、AC-UI 插件管理 |
| M7 | 发布基线 | 干净机器跑通本地全流程 | AC-PLT-UNIX、AC-APP、AC-OPS-01~06、AC-ARCH、全量回归 |
| M8 | AI（最后） | AI 改脚本并接受 diff | AC-AI-01~06、AC-UI-AI-01/02、AC-SEC-04/06 |

---

## 3. M0 基建（契约先行）

**目标**：解决方案能构建、项目边界立住、契约冻结，不写业务。

**重点**

- 22 个项目骨架 + 目标框架 + 依赖方向；`Directory.Build.props` 统一 LangVersion、Nullable、TreatWarningsAsErrors。
- `LinqCode.Abstractions` 的执行/结果/错误/插件契约先定形状（方法可空实现）。
- `LinqCode.Protocol` 消息 DTO + 版本号 + 分帧接口。
- `LinqCode.Diagnostics` 全局兜底与日志脱敏；`LinqCode.Localization` 资源骨架与回退链。
- 3 条架构测试（禁止引用）先写，先红后绿。

**可以先忽略**

- 任何 UI 窗口、编辑器、执行逻辑、数据库、NuGet 还原、插件加载实现、Mac/Linux、AI。
- 性能优化、完整异常文案、完整语言包。

**需要联动**

- 所有后续阶段都会消费本阶段的契约；契约改名成本最高，先求稳定。
- `IPlatformServices` 的接口形状会被 M3 密码存储、M7 跨平台实现复用。
- `PluginHost` 只做清单解析，不做加载（加载在 M6）。

**提示词**

```text
实施 M0 基建阶段，只做骨架与契约，不写业务。

范围：
- 创建 LinqCode.sln 与文档 1.1 节列出的 22 个项目（含 3 个测试项目），设置 TFM 与项目引用。
- Directory.Build.props：net10.0、Nullable=enable、TreatWarningsAsErrors=true、LangVersion=latest。
- Directory.Packages.props + global.json + NuGet 锁文件；依赖版本按《依赖与许可证台账》登记，禁止在 csproj 写版本。
- .editorconfig：基础格式规则。
- LinqCode.Abstractions：ExecutionContracts / ResultContracts / ErrorModel / PluginContracts 的接口与 DTO（无实现）。
- LinqCode.Protocol：Messages / Handshake / Serialization 的 DTO 与接口，协议版本常量。
- LinqCode.Diagnostics：ILogger 抽象封装、Redaction、CrashGuard、ErrorReporter 接口与最小实现。
- LinqCode.Localization：资源骨架、ILocalizer、回退链 zh-Hans→zh→en。
- LinqCode.Platform.Abstractions + LinqCode.Platform.Windows：能力标志、路径、密码存储、单实例、WebView2 工厂接口 + Windows 最小实现。
- LinqCode.PluginHost：plugin.json 解析与校验（不加载程序集）。
- LinqCode.App：组合根与生命周期骨架（不启动真实 UI）。
- 3 个测试项目；LinqCode.Architecture.Tests 写 3 条断言（AC-ARCH-01~03）。

不要做：UI 窗口、编译/执行、数据库、NuGet、插件加载、跨平台、AI。

完成标准：dotnet build 零警告；dotnet test 全绿；架构测试 3 条通过；给出契约清单与我确认。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test
```

---

## 4. M1 查询模型与编译

**目标**：不启动 UI 也能把 `.linq` 编译成 DLL/PDB，并给出可定位的诊断。

**重点**

- `QueryDocument` 往返保真：未知头部元素必须保留（否则会破坏用户文件）。
- 编码与换行保留（BOM/CRLF），中文路径可用。
- 对象图构建先解决循环引用与深度/长度上限，它是 M2 结果渲染的地基。
- 编译缓存键要含查询文本哈希 + 引用集合 + 编译选项。

**可以先忽略**

- 执行、结果渲染、UI、IPC 运行时、数据库、NuGet 真实下载（可先用本地引用）。
- 高级编译选项（优化级别、调试符号策略的完整矩阵）。

**需要联动**

- `CompileOptions` / `CompileResult` / `Diagnostic` DTO 会被 M2 Host、M4 编辑器、M8 AI 工具消费，字段一次定稳。
- `DiagnosticMapper` 的行列映射必须与 M4 编辑器坐标系一致（1-based 还是 0-based 先写清）。
- `ObjectNode` 是 M2 结果管线与 M8 工具读取结果的唯一中间表示。

**提示词**

```text
实施 M1 查询模型与编译阶段。

范围（严格按《文件格式与配置规范》第 1 节实现）：
- LinqCode.Core.QueryModel：QueryDocument.Parse/ToFileText、QueryHeader.Read/Write（保留未知元素）、QueryKindDetector。
- LinqCode.Core.Text：TextFile.Read/Write、EncodingDetector、LineEnding.Normalize。
- LinqCode.Core.ObjectGraph：ObjectNodeBuilder（循环引用、深度、元素上限）、ListNode、ScalarNode。
- LinqCode.Core.Limits：ResultLimits 与截断标记。
- LinqCode.Runtime.Compilation：RoslynQueryCompiler、ReferenceResolver、NamespaceBuilder、DiagnosticMapper、CompileCache。
- LinqCode.Runtime.QueryFiles：OpenAsync/SaveAsync（保编码）、最近文件。
- 对应单元测试，覆盖 AC-CORE-QM-01~04、AC-CORE-TX-01~03、AC-RT-CMP-01~04。

不要做：执行、结果渲染、UI、数据库、NuGet 联网、AI。
不要引入 Roslyn 之外的编译依赖。

完成标准：1+1 编译出 DLL+PDB；语法错误定位到行列且不抛异常；.linq 往返语义等价且未知元素保留；测试全绿。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test LinqCode.Core.Tests
dotnet test LinqCode.Runtime.Tests
```

---

## 5. M2 执行隔离与结果

**目标**：GUI 与脚本执行分离，F5 出结果，脚本崩溃/死循环不拖垮 GUI。

**重点**

- 先跑通进程内 `LocalQuerySession`，再切到 `ProcessQuerySession`；顺序反了会同时调 IPC 和执行两个变量。
- 取消分软/硬：软取消协作式，硬取消 kill 宿主并重建。
- 宿主崩溃只重建一次，第二次失败要给出可操作提示，不无限重启。
- 编辑器在 M2 只做最简文本框占位（能取文本即可），高亮/折叠/补全留到 M4；不得提前引入 AvalonEdit。
- 结果块带序号，保证 Console 与 Dump 顺序一致。
- WebView2 渲染 HTML 前必须做转义与 CSP 限制。

**可以先忽略**

- 编辑器补全、网格交互、Schema、数据库、调试、插件、AI。
- 结果面板的高级交互（透视、图表、导出格式长尾）。

**需要联动**

- `ResultChunk` 字段一旦被 Host 与 UI 同时使用就冻结；M8 工具读取执行结果也走它。
- 取消语义会被 M5 调试复用（暂停≠取消）。
- `IShell` 生命周期与 M7 单实例/恢复联动。

**提示词**

```text
实施 M2 执行隔离与结果阶段。

范围：
- LinqCode.Runtime.Execution：QuerySessionFactory、ProcessQuerySession、LocalQuerySession、CancelController（软/硬）、Watchdog。
- LinqCode.Runtime.Results：ResultsWriter、DumpExtensions、DumpContainer、HtmlResultsFormatter、TextResultsFormatter。
- LinqCode.Protocol：Messages/Handshake/Serialization 完整实现（版本协商、长度前缀分帧、超限拒绝）。
- LinqCode.Host：启动、IPC 服务端、查询执行、输出捕获、生命周期与优雅退出。
- LinqCode.UI：Shell（主窗口骨架、查询标签）、Results（WebView2 结果面板）。
- LinqCode.App：生命周期与组合根接线。
- 测试：AC-RT-EXE-01~04、AC-RT-RES-01~03、AC-PRO-MSG/HS/SER、AC-HOST-01~05、AC-UI-SHELL-01、AC-UI-RES-01。

不要做：补全/Vi、网格、Schema、数据库、调试、插件、AI 审批与工具。
不要为了“以后接 AI”提前加工具执行器。

完成标准：新建 C# 脚本写 1+1，F5 显示 2；死循环软取消 2s 内、硬取消 5s 内；kill 宿主后 GUI 不退出并能再次运行；Console 与 Dump 顺序一致。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test
dotnet run --project LinqCode.App
# 手工：1+1 → F5 → 看到 2；写 while(true){} → 取消；任务管理器结束 LinqCode.Host → 再运行
```

---

## 6. M3 数据与 SQL

**目标**：连一个真实数据库，浏览 Schema，LINQ 查询出网格。

**重点**

- 驱动契约先稳定（`DataContextDriver` 成员多，先做最小子集，未实现成员显式抛 `NotSupportedException` 并记录）。
- 驱动依赖在独立 ALC 中解析，缺依赖只报缺失程序集名，不让主程序崩。
- Schema 懒加载，单节点目标 < 300 ms，避免打开连接就全库扫描。
- 密码只走 `IPasswordStore`，日志与异常消息必须脱敏；密钥、导出、日志按[安全与隐私规范](LINQCode-安全与隐私规范.md)第 1、2、4 节执行。
- SQL 脚本先做常用子集 + 多结果集，不追求完整 T-SQL 语法。

**可以先忽略**

- EF Core 动态模型、Oracle/MySQL/PostgreSQL、完整 SQL 解析器、查询计划可视化。
- 连接分组/导入导出长尾、SSH 隧道。

**需要联动**

- 驱动契约会被 M6 插件直接实现，签名不能随手改。
- Schema 模型会被 M8 的“取 Schema”工具复用，字段命名要面向 AI 可读。
- 网格分页接口 `IGridSource` 与 M2 结果管线共用。

**提示词**

```text
实施 M3 数据与 SQL 阶段。

范围：
- LinqCode.Extensibility：DataContextDriver 最小契约、驱动元数据、Schema 模型。
- LinqCode.Drivers.EFCore：EF Core 静态驱动、SQL Server 与 SQLite Provider、Schema 读取、网格适配。
- LinqCode.Runtime.Settings：SettingsStore（损坏备份、原子保存、迁移）。
- LinqCode.Runtime.NuGet：NuGetRestorer、缓存、#r "nuget:" 解析。
- LinqCode.Runtime：SQL 脚本执行与多结果集（SqlQueryRunner 等价物）。
- LinqCode.UI：Grid、Schema 树、连接对话框、密码输入。
- 测试：AC-EXT-01~03、AC-DRV-01~05、AC-RT-SET-01/02、AC-RT-NUG-01/02、AC-UI-GRID-01/02、AC-UI-SCH-01/02、AC-SEC-01~03/05。

不要做：动态驱动、第三方数据库、完整 SQL 语法、调试、插件加载、AI。
SQL 只做文档声明的子集，未支持语法明确报错。

完成标准：SQLite（无服务器）与 SQL Server 均可连接；浏览表并懒加载列；LINQ 查询结果进网格且分页正常；密码密文存储、日志无明文；缺依赖不崩。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test
dotnet run --project LinqCode.App
# 手工：新建 SQLite 连接 → 浏览表 → LINQ 查询 → 网格分页 → 重启后连接仍在
```

---

## 7. M4 生产力

**目标**：编辑器达到“日常可用”，并提供 CLI 与完整中文界面。

**重点**

- Roslyn 语言服务与编辑器解耦：补全/诊断/QuickInfo 通过接口调用，避免 UI 直接依赖 Workspaces 内部类型。
- 诊断刷新要防抖，避免每次按键全量重编译。
- CLI 退出码稳定（0 成功 / 非 0 分类失败），输出同时支持文本与 JSON。
- 本地化 key 在 M0 资源体系内补齐，不新增第二套方案。

**可以先忽略**

- Vi 模式、多光标、代码片段市场、书签、大纲高级排序。
- 内联 diff（M8 才用，只留装饰层接口）。
- 远程/容器内运行。

**需要联动**

- `DiagnosticMapper`（M1）与编辑器坐标系必须一致。
- CLI 复用 M2 执行与 M3 数据；CLI 行为变化会影响 M7 全流程验收脚本。
- 编辑器文档变更事件是 M8 内联 diff 的输入，接口先留。

**提示词**

```text
实施 M4 生产力阶段。

范围：
- LinqCode.UI.Editor：AvalonEdit 集成、语法高亮、行号、折叠、查找替换、文档模型与变更通知。
- LinqCode.UI.Semantic：补全、诊断下划线、QuickInfo、Rename、格式化（经接口调用 Roslyn）。
- LinqCode.UI.Commands：命令注册表、菜单、快捷键。
- LinqCode.Runtime.QueryFiles：保存/另存/最近文件/自动保存恢复全量。
- LinqCode.Cli：参数解析、执行、文本/JSON 输出、退出码。
- LinqCode.Localization：补齐界面与错误消息资源，验证回退链。
- 测试：AC-UI-ED-01~03、AC-UI-SEM-01~03、AC-UI-CMD-01/02、AC-RT-QF-01/02、AC-CLI-01~04、AC-LOC-03/04。

不要做：调试、插件管理、Vi/多光标、AI 内联 diff（只保留装饰层接口）、跨平台。
不要新增第二套本地化机制。

完成标准：补全与诊断可用且不卡输入；崩溃后能恢复未保存内容；lprun 在 CI 跑通示例脚本并返回正确退出码；切换语言无需改代码。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test
dotnet run --project LinqCode.Cli -- --help
dotnet run --project LinqCode.Cli -- samples\00-hello.linq
```

---

## 8. M5 调试

**目标**：断点、单步、调用栈、局部变量可用。

**重点**

- 用 DAP + `netcoredbg`，不自研调试引擎。
- 调试进程与执行宿主分离，避免调试器崩溃影响 GUI。
- 断点行号与编辑器坐标系一致；源文件变化后断点要能校正或明确失效。
- 调试会话必须可强制终止，不能留下孤儿进程。

**可以先忽略**

- 附加到进程、远程调试、热重载、条件断点高级表达式、多线程可视化。
- 内存/CPU 诊断。

**需要联动**

- 启动调试复用 M2 的会话与取消语义（暂停 ≠ 取消）。
- 变量展示复用 M1 对象图与 M2 结果格式化，避免两套渲染。
- 源文件映射依赖 M1 `TextFile` 与 `DiagnosticMapper`。

**提示词**

```text
实施 M5 调试阶段。

范围：
- LinqCode.Debugger：DAP 客户端、DebugSession、断点管理、调用栈、作用域与变量、进程清理。
- LinqCode.UI.DebugPanel：断点列表、调用栈、变量树、继续/暂停/单步/停止。
- 测试：AC-DBG-01~04、AC-UI-DBG-01/02。

不要做：附加进程、远程调试、热重载、性能诊断、AI。
不要自研调试引擎，严格走 DAP。

完成标准：断点命中并高亮；单步行号符合预期；局部变量与集合元素正确；停止调试后无残留 netcoredbg 进程。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test
dotnet run --project LinqCode.App
# 手工：设断点 → F5 → 命中 → 单步 → 查看变量 → 停止 → 检查进程列表
```

---

## 9. M6 插件

**目标**：四类插件可被发现、加载、权限确认、禁用与卸载。

**重点**

- 每插件独立可卸载 ALC；契约程序集回落默认 ALC，避免类型身份不一致。
- `InitializeAsync` 超时 10s，超时置 Faulted，不阻塞启动。
- 未声明能力的注册调用直接拒绝；权限首次加载必须用户确认。
- 卸载后弱引用检测泄漏，记录警告但不崩。

**可以先忽略**

- 插件市场、签名校验（v2）、进程外插件宿主、自动更新插件、依赖自动安装。
- 插件 UI 的高级管理（分组、评分、截图）。

**需要联动**

- 驱动插件依赖 M3 契约；渲染插件依赖 M2 结果管线；命令插件依赖 M4 命令注册表。
- 权限里的文件/网络/进程能力走 M0 平台服务。
- 插件错误码 PLG001–PLG017 与《插件规范》一致，不另起编号。

**提示词**

```text
实施 M6 插件阶段。

范围：
- LinqCode.PluginHost：发现、manifest 校验、独立 ALC 加载、权限确认、状态机、健康检查、卸载与泄漏检测。
- LinqCode.Extensibility：插件契约补齐（IPlugin/IPluginContext/PluginMetadata/PluginCapabilities）。
- LinqCode.UI：插件管理界面（列表、状态、权限、启用/禁用、错误原因）。
- 示例插件 1 个（最小驱动或命令插件）+ 冒烟测试。
- 测试：AC-PLG-01~05、AC-EXT-01~03、UI 插件管理验收。

不要做：市场、签名、进程外宿主、自动更新、AI 工具插件。
不要修改 M3 已冻结的驱动契约签名；如需扩展，先提变更。

完成标准：示例插件可加载并注册；未声明能力被拒绝；权限拒绝则不 Active；连续失败 3 次自动 Disabled；禁用/卸载后无残留事件订阅。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test
dotnet run --project LinqCode.App
# 手工：放入示例插件 → 启动 → 确认权限 → 使用 → 禁用 → 卸载 → 重启无残留
```

---

## 10. M7 发布基线（本地全流程验收）

**目标**：在干净环境按文档跑通全流程，形成可交付基线。**此阶段不接 AI。**

**重点**

- 跨平台只做“能构建 + 核心路径可跑”，不追求 UI 完全一致；平台差异全部收敛在 `LinqCode.Platform.*`。
- 便携模式必须重定向所有可写路径（设置、缓存、插件、恢复、日志），不能写到用户目录。
- 更新器校验版本、哈希与清单签名，失败回滚，不破坏现有安装。
- 打包、安装、更新、回滚、便携、支持包按[发布与运维手册](LINQCode-发布与运维手册.md)执行；清单签名校验必须实现（CI 可用测试密钥），安装包代码签名可后置。
- 全流程脚本化：新建 → 编辑 → 运行 → 连库 → 调试 → 插件 → 导出，一条命令可回归。

**可以先忽略**

- 安装包代码签名/公证（清单签名校验仍必须做）、商店发布、增量更新长尾、安装包美化。
- AI 相关一切。

**需要联动**

- 更新器依赖 M0 `Protocol` 版本协商。
- 单实例参数转发依赖 M4 CLI 参数解析。
- 全流程回归脚本会成为 M8 的回归基线。

**提示词**

```text
实施 M7 发布基线阶段，不接 AI。

范围：
- 跨平台 GUI（Linux/macOS）：由 Avalonia 前端 `LinqCode.Arc` 承担，按其 RID 编译并出框架依赖包；平台能力走 `Arc.Services/Platform/ArcPlatformServices.cs`（BCL 实现，不建 `LinqCode.Platform.Mac/Linux`）。
- LinqCode.App：单实例、更新器、便携模式、启动参数转发。
- CI：Windows 全量；Linux/macOS 编译 Core/Runtime/CLI 并构建 Arc 包（跨平台包只做静态门禁，不跑 GUI 冒烟）。
- 全流程回归脚本与验收清单（新建→编辑→运行→数据→调试→插件→导出）。
- 测试：AC-PLT-UNIX-01/02、AC-APP-01~05、AC-OPS-01~06、AC-ARCH-01~03、全量回归。

不要做：安装包代码签名/公证（更新清单签名校验除外）、商店发布、AI、UI 大改。
平台差异只允许出现在 LinqCode.Platform.*，业务代码禁止 if(Windows)。

完成标准：干净机器按 README 步骤跑通全流程；便携模式不写用户目录；更新失败可回滚；三平台 CI 绿；输出“本地全流程验收报告”。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -c Release -warnaserror
dotnet test -c Release
# 按 docs 中的全流程清单逐项执行并记录结果
```

---

## 11. M8 AI（最后接入）

**目标**：在已跑通的本地能力之上接入 AI，不新增执行/编辑/Schema 通道。

**重点**

- 工具只做 5 个：读脚本、写脚本、取编译错误、取 Schema、运行脚本；每个工具都是对既有服务的薄封装。
- 写操作必须过审批门；拒绝时把原因回传模型，不静默失败。
- 内联 diff 只应用用户确认的变更，拒绝时逐字不变。
- SSRF 防护：私网、回环、链路本地、云元数据地址全部拒绝；重定向后重新校验。
- 密钥只存密文，日志与错误消息脱敏。

**可以先忽略**

- Claude Code / Copilot LSP / MCP 等外部集成、语音、向量库、自动代理、多模型路由。
- AI 生成插件、AI 自动改多文件、团队共享会话。

**需要联动**

- 工具执行复用 M2 会话与 M3 Schema，不新建执行路径。
- 内联 diff 复用 M4 编辑器文档模型与装饰层。
- 审批 UI 挂在 M2 Shell，密钥走 M0 `IPasswordStore`。
- 全量回归以 M7 基线为准，AI 只能“加能力”，不能改变既有行为。

**提示词**

```text
实施 M8 AI 阶段。前置：确认 M0–M7 已全部通过，且本地全流程回归绿。

范围：
- LinqCode.AI.Providers：OpenAI 兼容 Provider、配置模型、密钥密文存取。
- LinqCode.AI.Chat：流式对话、取消、错误分类。
- LinqCode.AI.Context：当前脚本、编译错误、Schema 摘要组装，带上限截断。
- LinqCode.AI.Tools：5 个工具（读脚本/写脚本/取错误/取 Schema/运行脚本），全部复用既有服务。
- LinqCode.AI.Approval：审批门与拒绝原因回传。
- LinqCode.AI.InlineEdit：提案、diff、接受/拒绝。
- LinqCode.AI.Safety：SSRF 校验、脱敏、请求上限；按[安全与隐私规范](LINQCode-安全与隐私规范.md)第 3、5 节实现。
- LinqCode.UI.AIPanel：聊天面板、工具调用展示、审批交互、内联 diff 接受/拒绝。
- 测试：AC-AI-01~06、AC-UI-AI-01/02、AC-SEC-04/06 + M7 全量回归。

不要做：外部 IDE 集成、MCP、语音、向量库、自动多文件改写。
不要为 AI 新增第二条执行/编辑/Schema 通道。

完成标准：流式首字 3s 内可取消；5 个工具各 1 条通过；拒绝审批不执行且模型收到原因；diff 接受精确应用、拒绝逐字不变；SSRF 用例全拒绝；密钥为密文；回归无退化。
```

**验收命令**

```powershell
dotnet build LinqCode.sln -warnaserror
dotnet test
# 手工：配置 Provider → 让 AI 修改当前脚本 → 审批 → 接受 diff → 运行验证
# 回归：执行 M7 全流程清单，确认无退化
```

---

## 12. 跨阶段联动矩阵

| 联动点 | 产生阶段 | 消费阶段 | 约束 |
|---|---|---|---|
| `QueryDocument` / `CompileOptions` / `Diagnostic` | M1 | M2、M4、M8 | 字段一次定稳；改字段需同步 AC |
| `ObjectNode` | M1 | M2、M3、M5、M8 | 唯一结果中间表示，不允许旁路 |
| `ResultChunk` / `QueryStatus` | M2 | M3、M5、M8 | 带序号；只含可序列化 DTO |
| 取消语义（软/硬） | M2 | M5、M7、M8 | 暂停不等于取消 |
| 驱动契约 | M3 | M6 | 插件直接实现，签名冻结 |
| Schema 模型 | M3 | M6、M8 | 字段命名面向可读性 |
| 编辑器文档模型与变更事件 | M4 | M8 | M8 只订阅，不改契约 |
| 命令注册表 | M4 | M6 | 插件命令走同一注册表 |
| 密码存储 | M0/M3 | M8 | 只用 `IPasswordStore`，禁止自定义加密 |
| 平台抽象 | M0 | M3、M6、M7 | 业务代码禁止平台分支 |
| 全流程回归清单 | M7 | M8 | AI 不得改变基线行为 |

---

## 13. 常见跑偏与纠正

| 跑偏 | 表现 | 纠正 |
|---|---|---|
| 提前接 AI | M2 就写工具执行器、审批门 | 删掉业务代码，只留空接口；AI 排 M8 |
| 提前做插件 UI | M3 就做插件市场 | M3 只做驱动；插件管理 M6 |
| 编辑器过度打磨 | 追 Vi/多光标导致 M4 拖长 | Vi/多光标放 P3，M4 只求日常可用 |
| 跨平台提前 | M2 就抽平台分支 | 只在 `LinqCode.Platform.*` 内实现，M7 才铺开 |
| 抽象先行 | 为“以后可能”加中间层 | 无第二个实现就不抽象 |
| 契约反复改 | 每个阶段改 DTO 字段 | 契约改动需同步 AC 并通知下游阶段 |
| 吞异常 | catch 后只打日志继续 | 按四类异常处理，Expected 用 Result |
| 假验收 | 只贴“已完成”不贴输出 | 必须贴 build/test 真实输出与 AC 逐条结果 |

---

## 14. 阶段切换检查单

进入下一阶段前逐项确认：

- [ ] 本阶段门禁 AC 全部通过，未覆盖项有明确理由。
- [ ] `dotnet build -warnaserror` 零警告。
- [ ] 全量测试通过，无跳过/无忽略。
- [ ] 本阶段契约变更已记录，已通知下游阶段。
- [ ] 新增依赖全部登记在《依赖与许可证台账》，锁文件已更新，无禁止许可证。
- [ ] 涉及密钥/日志/导出/出网的改动已按《安全与隐私规范》自检，对应 `AC-SEC-*` 通过。
- [ ] 没有提前实现后续阶段的业务代码（尤其 AI）。
- [ ] 演示路径可复现（按文档步骤，不依赖本机特殊状态）。
- [ ] 遗留问题清单已写入下一阶段提示词的“上一阶段遗留问题”。
- [ ] M7 通过后才允许开启 M8。
