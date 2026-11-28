# 参考LinqPad — 架构审计报告

> 审计日期：2026-11-18（同日完成第 2 轮落实，见 §5.1）　范围：`src/`（23 个工程目录，`.sln` 内 21 个有代码工程）+ `tests/`（14 个工程）
> 口径：静态量化（文件/行数/接口/调用点）+ 抽样精读 20+ 关键文件 + 全量构建与测试实测；
> 未做运行时 profiler（性能结论均标注为「结构性推断」）。

## 0. 项目画像（落实后实测值）

| 指标 | 数值 |
|---|---|
| 源码 | 479 个 `.cs` / **69,026 行**（含本轮新增的 3 个共享原语） |
| 测试 | 129 个 `.cs` / **20,115 行**（14 个工程，测试:源码 ≈ 0.29） |
| 构建 / 测试 | `dotnet build LinqCode.sln` **0 警告 0 错误**，25 s；`dotnet test` **1155 通过 / 0 失败 / 14 工程**，并行约 20 s（串行 `MaxCpuCount=1` 约 80 s） |
| 接口 | **87 个**（1 个接口 / 791 行） |
| 第三方包 | **25 个**（去重后），按用途 8 类：Roslyn / Avalonia / Iced / EF + 三个 ADO.NET 驱动 / StreamJsonRpc / M.E.AI + MCP / DPAPI·Pkcs；**无** MediatR、AutoMapper、Newtonsoft、CommunityToolkit |
| 依赖图 | 21 个有代码工程 **零环**，分层严格单向（Abstractions → Core → Runtime/Debugger/AI → 前端） |

**两前端体量**：`LinqCode.UI`（WPF）19,789 行 vs `LinqCode.Arc` + `LinqCode.Arc.Services` 15,524 行。
这是「互不引用」架构的固定代价（1.27×），不是冗余。

---

## 1. 是否过度设计 —— **7/10（偏重，但不是「堆模式」）**

### 1.1 支撑「不过度」的证据

- 依赖清单克制到近乎吝啬：没有为分层而引入消息总线、CQRS、规约、AutoMapper；MVVM 基础设施**手写 157 行**（`LinqCode.Arc.Services/Mvvm`）替代 CommunityToolkit，是有意的零依赖取舍。
- 代码内部几乎没有「为未来预留」的空壳：全仓仅 1 处 `PlatformNotSupportedException`（`DpapiPasswordStore.cs:79`，macOS/Linux 的真实分支），0 处 `NotImplementedException`（唯一的预留是工程级的两个空壳，见 A1）。
- 抽象基本都被用上了：87 个接口里 **51 个**有多实现或有测试替身；36 个「单实现 + 无替身」中，**15 个是插件/模块对外契约**（`IModule*` 7 个、`IPlugin*` 8 个，实现者在第三方插件里，宿主侧单实现是正常的）。
- 结论：**不是过度设计的典型病**（没有为抽象而抽象），而是**接口税偏高**。

### 1.2 确实偏重的三处

| # | 证据 | 量化 | 判断 |
|---|---|---|---|
| **A1** | **两个零代码工程**：`LinqCode.Platform.Linux`、`LinqCode.Platform.Mac` 各只有 csproj + `packages.lock.json`，注释写「M7 交付：当前仅保留项目边界，不写跨平台实现」 | 0 行代码 / 2 个工程目录 | **复核更正（2026-11-18 落实轮）**：这两个工程**并不在** `LinqCode.sln` 里（`grep "LinqCode.Platform" LinqCode.sln` 只命中 `Abstractions` 与 `Windows`），也不被任何脚本遍历构建，`--locked-mode` 不会碰它们。审计初稿按「`src/` 下的 23 个工程目录」统计，把「磁盘存在」误当成「在解决方案里」。**本条无需动作**（后续处置：两个空壳目录已随跨平台方案调整删除，Linux/macOS 由 Arc 便携平台层承担） |
| A2 | **5 个工程 < 300 行**：`LinqCode.Platform.Abstractions` 66、`LinqCode.Protocol` 153、`LinqCode.Localization` 155、`LinqCode.Extensibility` 193、`LinqCode.InstructionAssistant` 272 | 5/21 个有代码工程，合计 839 行（只计 `.cs`） | `LinqCode.Protocol`/`Extensibility` 是**插件契约边界，应保留**；`Platform.Abstractions` 66 行是真平台边界，可留；`Localization` 保留（被 7 个 src 工程引用）。`LinqCode.InstructionAssistant` 见下方更正 |
| B | **12 个 Coordinator + 11 个 `*Host` 端口接口**（`src/LinqCode.UI/Shell/*Coordinator.cs`，**2,122 行**胶水） | 其中 `IReferenceHost` 只有 **1 个属性** `string StatusText`；`IConnectionHost`/`IDatabaseHost`/`IQueryRunHost`/`IDebugHost` 都重复声明 `SelectedTab` 与 `SelectedConnection` | 拆 `MainViewModel`（735 行）的动机正确，但代价是「每个关注点配一个接口」。若重来，`partial class MainViewModel` + `internal` 方法能省掉 11 个接口、约 300 行端口声明 |
| C | **接口比实现宽**：`IQuerySession` 要求 `StartAsync`/`CancelAsync`/`DisposeAsync`；`LocalQuerySession` 前两个是 `=> Task.CompletedTask`（`:38,103`），第三个是 `await Task.CompletedTask`（`:108`） | 2 个空方法 + 1 处空转 await | 只有进程会话需要 Start/Cancel。建议拆成 `IQuerySession` + `IProcessQuerySession`，或给三方法加默认实现（C# 8 DIM） |

**不改的理由**：B/C 的收益是「少几十行声明」，成本是动 20 多个文件 + 149 个 Arc 测试，性价比低。

**A2 的复核更正**：`LinqCode.InstructionAssistant` 不是「272 行的类库」，而是 **`OutputType=WinExe` + `UseWPF=true` 的独立桌面工具**（自带 `App.xaml`、`InstructionAssistantWindow.xaml`、`Themes/`），`LinqCode.App` 引用它是为了把那个窗口当子功能打开。并入 `LinqCode.Core` 会把 WPF 依赖压进无界面内核，破坏分层——**本条撤销，不合并**。原始判断的错误来自「只统计 `.cs` 行数、不看 csproj 的 OutputType/UseWPF」。

---

## 2. 功能是否直接、有没有绕圈 —— **7.5/10**

### 2.1 主要绕路（按影响排序）

| # | 绕法 | 证据 | 代价 |
|---|---|---|---|
| **R1** | **对象 Dump：结构化 → HTML 字符串 → 再解析回表格** | `ResultsWriter.WriteObject` 每次同时格式化**文本 + HTML 两份**（`ResultsWriter.cs:57,68,69`）；传输后 Arc 端 `HtmlDumpParser.Parse(chunk.Html, …)` 再把 HTML 解析回 `DocumentResult`（`ArcDocument.cs:1319`） | 每个 `Dump` **双份格式化 CPU** + 一份 HTML 字符串的内存/管道流量；HTML→表格的保真靠解析器兜（`HtmlDumpParser.cs` 127 行）。注意：结构化 `GridPayload` 已存在，但目前**只给 SQL 结果用**（`SqlQueryRunner.cs:87`） |
| **R2** | **CSV 导出三份独立实现** | `GridText.ToCsv`（Arc，`GridText.cs:63`）、`GridDataSource.ToCsv`（WPF，`GridDataSource.cs:168`）、`OutputWriter.EscapeCsv`（CLI，`OutputWriter.cs:177`） | 转义细节三处各写一遍，改 RFC 4180 边界要改三处 |
| **R3** | **符号链接判定六份拷贝，且两种语义** | `FileAiMcpSettingsService.cs:309`、`FileAiChatSessionStore.cs:409`、`AiSettingsService.cs:311` 带 `File.Exists` 保护；`FileAiMemoryStore.cs:252`、`FileAiSkillCatalog.cs:272`、`ShellAiPorts.cs:287` **不带** —— 对不存在的路径 `File.GetAttributes` 会抛 `FileNotFoundException` | 6 份重复 + 语义两分（靠调用点短路才不炸）。这是**安全判定**，最不该复制 |
| **R4** | **原子写工具放错层，导致 4 处重造** | `AtomicFile`（88 行，含 GUID 后缀防并发）在 `LinqCode.Runtime/Storage/` 且 `internal`；`LinqCode.AI` 只依赖 `LinqCode.Abstractions`，够不到 → 4 个 Store 各自手写 `.tmp + File.Move`（`FileAiChatSessionStore.cs:172`、`FileAiMemoryStore.cs:112`、`FileAiMcpSettingsService.cs:64` 全用**固定** `.tmp`，并发写互踩；只有 `AiSettingsService.cs:296` 自己加了 GUID） | 同类隐患在 3 个文件里潜伏；根因是公共原语放错了工程 |
| **R5** | **代码重复解析** | `ArcDocument.ParseForEdit()` 每次调用 `QueryDocument.Parse(Code)` 全量扫描，8 处调用点（`ArcDocument.cs:624`） | 运行/保存路径每次多扫 1–2 遍源码。`Kind` 有 revision 缓存，说明作者知道这个模式，只是没套到这里 |

### 2.2 不算绕圈的（已核实，无需动）

- `Sanitize` 六份：**同名不同职**（工具名清洗 / 日志脱敏 / SQL 转义 / 路径段清洗），不是重复。
- `ShowError` 五份：各自绑定不同对话框的 `ErrorText`，3–5 行，界面局部封装。
- 60 处 `=> _x.Y()` 单行转发：绝大多数是 `Dispose`/`ILogger` 装饰器，属正当模式。
- `LinqCode.Runtime/Results` ↔ `LinqCode.Arc.Services/Results` 并存：前者生成、后者呈现，职责确实不同（不是三层做同一件事）。

---

## 3. 是否优先复用 / 用原生 API —— **9/10（全仓最强项）**

### 3.1 用对的（抽样核实）

| 场景 | 用的是 | 位置 |
|---|---|---|
| JSON 读写 | `System.Text.Json` + `Utf8JsonWriter` | `OpenAiCompatibleChatClient.cs:440`、`PluginSignature.cs:18` |
| HTML 转义 | `WebUtility.HtmlEncode`（无手写 `&amp;` 替换） | `HtmlResultsFormatter.cs`、`SqlQueryRunner.cs:219` |
| 哈希/随机 | `SHA256.HashData`、`RandomNumberGenerator.GetBytes` | `AiContracts.cs:21`、`ProcessPluginSession.cs:105` |
| 流式队列 | `Channel<T>` + `ReadAllAsync` | `LocalQuerySession.cs:49,123` |
| 进程间通信 | 命名管道 + `StreamJsonRpc`（不手搓协议） | `ProcessQuerySession.cs:93`、`RpcConnection` |
| 字符串比较 | **0 处** `.ToLower()/.ToUpper()`；全部 `StringComparison.Ordinal*` 或 `ToLowerInvariant` | 全仓 |
| 时间 | 19 处全部 `DateTimeOffset`（带偏移）或纯文件名时间戳，**0 处时区陷阱** | 全仓 |
| 加密 | `ProtectedData` / `Pkcs`（不手写 DPAPI 调用） | `LinqCode.Platform.Windows` |

### 3.2 可再靠拢原生的 3 小处

| 位置 | 现状 | 更好的写法 |
|---|---|---|
| `NetCoreDbgLocator.cs:245`、`ErrorFingerprint.cs:29`、`DpapiPasswordStore.cs:71`、`ProcessPluginSession.cs:105` | `Convert.ToHexString(...).ToLowerInvariant()`（多一次字符串分配） | `Convert.ToHexStringLower(...)`（.NET 9+） |
| `ConsoleTextWriter.cs:44-54` | `Write(string)` **逐字符** `foreach` 判 `'\n'` | `value.AsSpan().IndexOf('\n')` 分段 `Append`（长输出快数倍；这是用户代码 stdout 的热路径） |
| `LineMap.cs:54` | `line.StartsWith("#line ")` 用当前文化比较 | 加 `StringComparison.Ordinal` 表明意图（当前结果正确，属可读性） |

---

## 4. 多线/多进程调度是否够简单稳定 —— **7.5/10**

### 4.1 做得好的（这几处不必动）

- `ProcessQuerySession`：`_startGate` 双检 + 进程存活判断 + 孤儿回收（`:64-94`），注释写明「双击运行会起两套宿主」。没有进程池是**正确的**——每文档一个常驻宿主，数量天然有界。
- `DapClient`：`seq ↔ TCS` 关联、`_activeRequests` 计数 + `_drained` TCS 优雅关闭、30 s 单请求兜底、`RunContinuationsAsynchronously` 防续体抢占（`:58-124`）。这是全仓并发写得最规范的一处。
- `PluginProcessHost`：权限位 + 白名单 + `Kill(entireProcessTree:true)`（`:27-61`）。
- `BulkObservableCollection` 整表替换，绕开了 Avalonia/WPF 的「集合已修改」类问题。

### 4.2 值得改的（P1 / P2）

| 级别 | 问题 | 位置 | 更简单稳定的做法 |
|---|---|---|---|
| **P1 ✅已修** | **手写单消费者队列**：`ConcurrentQueue` + `Interlocked.Exchange` 单飞标志 + 「释放后复查」窗口 + 自旋 `Drain`，共约 60 行协议、3 段竞态注释 | `ArcDocument.cs:1126-1197` | 同一仓库里 `LocalQuerySession.cs:49,123` **已用 `Channel<ResultChunk>` + 12 行 `PumpAsync`** 解决同一问题。改用 Channel：删掉单飞标志与复查窗口，`Drain` = `Writer.Complete()` + `await consumer`，顺带消灭「pump 为 null 且队列非空 → `while(true)` 空转烧 CPU」的理论隐患（`:1180-1196`） |
| **P1 ✅已修** | **UI 线程同步等剪贴板 500 ms**：`task.Wait(TimeSpan.FromMilliseconds(500))`。插件命令本就在 UI 线程跑，读一次剪贴板最多卡界面半秒 | `AvaloniaClipboardBackend.cs:36` | 缓存「上次读到的文本」，`GetText()` 直接返回缓存；真正的 `TryGetDataAsync` 在 `Post` 到 UI 队列后异步刷新。同步契约不动，卡顿消失（`SetText` 已经是这个思路，`:55`） |
| P2 | **关文档同步等 3 s**：`Task.Run(...).Wait(TimeSpan.FromSeconds(3))` | `ArcDebugController.cs:412-424` | **复核不改**：全仓 `grep` 显示 `ArcDebugController.Dispose` **没有任何调用点**（文档关闭走 `DisposeSessionAsync → Debug.StopAsync`），是死代码。改 `IAsyncDisposable` 无收益，留给死代码清理 |
| P2 | **构造函数内 `Task.Run(...).GetAwaiter().GetResult()`** 读盘/建库 | `ArcConnectionService.cs:132-137`、`ShellServicesFactory.cs:120` | **复核不改**：IO 本就在线程池上，只阻塞一次冷启动（实测 `--smoke` 全流程 99 ms）；改静态异步工厂要动组合根 + 十余处测试构造，收益不抵成本 |
| P2 | **插件进程无超时**：只有 `cancellationToken`，插件挂死且调用方不取消就永久等待 | `PluginProcessHost.cs:56` | `WaitForExitAsync` 配 `CancelAfter(默认 N 分钟)`，超时后 `Kill(entireProcessTree:true)` 并报 `PluginPermissionException` |
| P3 | **113 处 `async void`**（事件处理器）。有全局兜底（`App.xaml.cs:45`、`ArcExceptionLog.cs:43-53`、`CrashGuard`），不会崩进程，但失败会表现为「点了没反应」 | 各 Dialog；`NuGetManagerDialog` 5 个 `async void` 仅 3 处 `catch` | 统一包 `SafeCommand`/`RunGuarded` 一个入口；不必逐个改 |

**关于「多进程调度有没有更简单的办法」**：现状（命名管道 + StreamJsonRpc + 每文档常驻宿主）已是该问题域的标准解，没有更简单的替代。唯一可简化的是**结果回传的排队方式**（P1 那条）。

---

## 5. 优化清单（按性价比排序）

| 序 | 动作 | 收益 | 成本 | 风险 |
|---|---|---|---|---|
| 1 | `AtomicFile` 下沉到 `LinqCode.Abstractions`（或 `LinqCode.Core`），`LinqCode.AI` 4 个 Store 接入 | 修掉 3 处固定 `.tmp` 并发写隐患；少 4 份重试/备份逻辑 | 半天 | 低（纯搬运 + 补测试） |
| 2 | 提取 `PathSafety.IsReparsePoint`（统一为带 `File.Exists` 的语义） | 6 → 1，消灭「路径不存在就抛异常」的语义分叉 | 1 小时 | 低 |
| 3 | `ArcDocument` 结果泵改 `Channel<ResultChunk>` | 删 ~40 行并发协议 + 3 处竞态注释；消灭自旋隐患；与 Runtime 统一 | 半天 | 中（要重跑 `--shot` 全套时序断言） |
| 4 | 剪贴板 `GetText` 改「缓存 + 异步刷新」 | 消除 UI 线程最多 500 ms 卡顿 | 1 小时 | 低 |
| 5 | CSV 导出统一一份（下沉到 `LinqCode.Runtime/Results` 或 `Abstractions`） | 3 → 1，转义规则单点 | 半天 | 低 |
| 6 | `ConsoleTextWriter.Write(string)` 改 `IndexOf('\n')` 分段 | stdout 热路径不再逐字符 | 1 小时 | 低 |
| 7 | 4 处 `ToHexString(...).ToLowerInvariant()` → `ToHexStringLower` | 少 4 次字符串分配 | 10 分钟 | 极低 |
| 8 | `PluginProcessHost` 加超时 | 插件挂死不再拖死调用方 | 1 小时 | 低 |
| 9 | ~~把 `LinqCode.Platform.Linux` / `LinqCode.Platform.Mac` 移出 `.sln`；`LinqCode.InstructionAssistant` 并入 `LinqCode.Core`~~ | **复核后撤销**：空壳不在 `.sln` 里；`InstructionAssistant` 是 WPF 独立工具（详见 §1.2 更正） | — | — |
| 10 | 对象 Dump 走结构化载荷（仅顶层表格，富文本仍走 HTML） | 省一次 HTML 生成 + 一次解析；大对象内存/流量减半 | **2–3 天**（改协议 + 两前端渲染 + 保真测试） | **高** |

> 第 10 条是**唯一的结构性绕路**，但它换来的是「自定义 HTML / `DumpContainer` / 富文本」的完整支持，是 LINQPad 语义的必要代价。建议**先不做**，等有大结果集的真实抱怨再动。

### 5.1 落实台账（2026-11-18 第 2 轮）

第 1–8 条已全部落地，第 9 条复核撤销，第 10 条按建议不做。

| 序 | 落地内容 | 关键文件 | 行为变化 |
|---|---|---|---|
| 1 | `AtomicFile` 下沉到 `LinqCode.Abstractions/Storage`（`public`，新增 `WriteAllTextAsync`），4 个 AI Store 全部接入，删掉各自的固定 `.tmp` | `src/LinqCode.Abstractions/Storage/AtomicFile.cs`、`FileAiChatSessionStore`、`FileAiMemoryStore`、`FileAiMcpSettingsService`、`AiSettingsService`、`FileAiSkillCatalog` | 临时名一律带 GUID；`Move` 退避从 5 次提到 10 次（≈0.5 s），并发写不再互相覆盖 |
| 2 | `PathSafety.IsReparsePoint` 统一六份拷贝，语义统一为「不存在 → false」 | `src/LinqCode.Abstractions/Storage/PathSafety.cs` + 6 个调用方 | 不再有「对不存在路径抛 FileNotFoundException」的分支 |
| 3 | `ArcDocument` 结果泵改 `Channel<ResultChunk>` + `ReadAllAsync`，删掉单飞标志/复查窗口/自旋 | `src/LinqCode.Arc.Services/Documents/ArcDocument.cs` | 协议从约 60 行降到约 45 行（其中一半是注释）；`Drain` = `TryComplete` + `await pump`，消除「pump 为 null 且队列非空 → 空转」隐患 |
| 4 | 剪贴板 `GetText` 改「首次同步建快照、之后立刻返回 + 后台刷新（同时只排一个）」 | `src/LinqCode.Arc/Platform/AvaloniaClipboardBackend.cs` | 插件高频读剪贴板不再每次阻塞界面最多 500 ms；`SetText` 同步更新快照，不会读到回退值 |
| 5 | CSV 转义统一到 `LinqCode.Abstractions/Results/Csv`（`AppendField` / `Field` 两个入口同源） | `src/LinqCode.Abstractions/Results/Csv.cs`、`GridText.cs`（Arc）、`GridDataSource.cs`（WPF）、`OutputWriter.cs`（CLI） | 三份实现 → 一份；导出与复制共用同一转义规则 |
| 6 | `ConsoleTextWriter.Write(string)` 改 `IndexOf('\n')` 分段整段 `Append`，仅含 `\r` 时才逐字符过滤 | `src/LinqCode.Runtime/Results/ConsoleTextWriter.cs` | stdout 热路径不再逐字符；语义（`\r` 丢弃、`\n` 上屏）保持不变，由 5 个用例锁死 |
| 7 | 2 处 `ToHexString(...).ToLowerInvariant()` → `ToHexStringLower` | `NetCoreDbgLocator.cs`、`ErrorFingerprint.cs` | 少两次字符串分配。另 2 处（`DpapiPasswordStore`、`ProcessPluginSession`）本来就是大写 hex、无 `ToLowerInvariant`，改小写会破坏已存文件名/协议值，**不动** |
| 8 | `PluginProcessHost` 加 5 分钟兜底超时，超时杀进程树并抛可诊断错误 | `src/LinqCode.PluginHost/Loading/PluginProcessHost.cs` | 插件挂死不再永久拖住调用方；调用方主动取消仍原样抛 `OperationCanceledException` |
| — | 顺带（§3.2 第三条）：`LineMap` 的 `StartsWith("#line ")` 补 `StringComparison.Ordinal` | `src/LinqCode.Runtime/Semantic/LineMap.cs` | 表明意图，行为不变 |

**复核后不改的两条（P2）**：

- `ArcDebugController.Dispose` 的 3 秒同步等待：全仓 `grep` 显示 **没有任何调用点**（文档关闭走 `DisposeSessionAsync → Debug.StopAsync`），属死代码。改 `IAsyncDisposable` 没有实际收益；留给后续清理死代码时一并处理。
- `ArcConnectionService` / `ShellServicesFactory` 构造内的 `Task.Run(...).GetAwaiter().GetResult()`：IO 已经在线程池上跑，只阻塞一次冷启动（实测 `--smoke` 全流程 99 ms）。改成静态异步工厂要动组合根 + 十余处测试构造，收益是「界面线程少等一次」，本轮不做。

**新增测试 26 例**（全量实测 1151；初稿基线 1126 的口径差 1，以实测为准）：

| 文件 | 例数 | 覆盖 |
|---|---|---|
| `tests/LinqCode.Runtime.Tests/AtomicFileTests.cs` | 8 | 同步/异步写、目录自建、无临时残留、20 写者并发不产生半截文件、备份失败静默、不存在路径不抛 |
| `tests/LinqCode.Runtime.Tests/ConsoleTextWriterTests.cs` | 5 | `\r\n` / 单独 `\r` / `\n` 分段、无换行时留在缓冲、`WriteLine` 立即上屏、200 行顺序 |
| `tests/LinqCode.Runtime.Tests/CsvFieldTests.cs` | 12 | RFC 4180 七种输入 × 两个入口同源、AppendField 不写分隔符 |
| `tests/LinqCode.Arc.Tests/ArcDocumentTests.cs` | +1 | 60 块顺序保持 + 第二轮换新通道不残留 |

**验证**：`dotnet build LinqCode.sln` 0 警告 0 错误（25 s）；`dotnet test` **1151 通过 / 0 失败 / 14 项目**；`--smoke` 退出码 0（99 ms）；`--shot` 51 张全出、末行 `done`，`query 1 = 2 items`、`syntax boxes=391`、`graph boxes=5`、失败回执 4 行，与改动前逐项一致。

## 5.2 并发两坑：状态机 / 调度池能否接手（实测判定）

结论先说：**两个坑都不该用「状态机 + 调度池」处理，因为它们都不是资源争用问题**。为了不靠推断，做了对照实验（20 写者 × 8 轮，payload 4 KB，探针见 `G:\学习demo\CsharpDemo\.probe-write`，`dotnet run -c Release` 可复跑；写逻辑与 `AtomicFile.cs:57-153` 同构）。

| 场景 | 失败轮 | Move 重试 | 总耗时 |
|---|---|---|---|
| A 同目标 + `File.ReadAllText` 读者（预算 10） | 0/8 | 61 | 643 ms |
| B 同目标 + `FileShare.Delete` 共享读者（预算 10） | 0/8 | **21** | 389 ms |
| C 不同目标 + 无读者 | 0/8 | **0** | 210 ms |
| D 不同目标 + 全局限并发 4 | 0/8 | 0 | 203 ms |
| E 同目标 + 普通读者 + 抖动退避 | 0/8 | 59 | 572 ms |
| F 同目标 + 普通读者 + 限并发 4 | 0/8 | **70** | 949 ms |
| G 同目标 + 普通读者 + 预算 5 | **1/8 抛 `UnauthorizedAccessException`** | 61 | 602 ms |
| H 同目标 + `FileShare.Delete` 共享读者 + 预算 5 | 0/8 | 28 | 483 ms |

四条读数：

1. **坑二的根因是读者打开方式，不是并发度。** `File.ReadAllText` 以 `FileShare.Read` 打开，不含 `Delete` 共享；而 `File.Move(overwrite:true)` 走 `MoveFileEx(REPLACE_EXISTING)`，需要目标可被删除。G 与 H 是决定性对照——只把读者改成 `FileShare.ReadWrite | FileShare.Delete`，同样的 5 次预算从「1/8 抛异常」变成 0，重试还降了 66%（B 对 A 同理）。全仓 38 处 `File.ReadAllText` 都是这个模式。
2. **全局限并发（最朴素的调度池）是负收益。** F 的重试 70 次比 A 的 61 次更多、耗时 +48%——限并发只是把撞车摊到更长的时间窗里，而替换冲突的持续时长由握有句柄的一方决定，不受写者数量约束。
3. **抖动退避无效。** E 重试 59 对 A 61，两者在噪声内；耗时不稳定。造不成「同步唤醒」的放大效应，因为真正的等待是文件系统同步调用，不是唤醒风暴。
4. **不同目标并发写零冲突（C = 0 次重试）。** 所以「按路径串行化」这种调度池形态在本项目没有服务对象：设置 / 记忆 / 会话 / 连接各写各的文件，不存在同路径并发写。

坑一（通道轮换时泵读错 reader）与此正交：它是**身份错配**，不是资源争用。用状态机解的方向是对的，但形态必须是「状态即不可变轮次对象」——把 `Channel` + `Task` 收成一个 `Round` 引用整体替换，让「当前轮」只有单一真值；写成 `enum PumpState` 字段反而多一个需要与通道字段对齐的真值源，是同一个坑换件衣服。现状的「`StartRound()` 内把 reader 作为参数捕获」已经是这个模型的最小实现，`Channel` 的 `SingleReader` 保证也是它给的。调度池对坑一完全无关。

**处置建议**：

| 项 | 建议 | 成本 | 风险 |
|---|---|---|---|
| 坑一 → `Round` 记录合并两字段 | 可选。语义更直白、约 -10 行，但现状已正确且有测试锁死，不急 | 半小时 | 低 |
| 坑二 → `AtomicFile.ReadAllText`（Delete 共享）替换同路径读点（设置 / 连接 / 记忆 / 会话 / MCP / 模块状态 / 插件设置 ≈ 10 处） | 想根治就做这个，不引入任何并发组件 | 1~2 小时 | 低（读语义不变，仅放宽共享） |
| 坑二 → 加调度池 / 加抖动 | **不做**，实测负收益或无效 | — | — |
| 坑二 → 维持 10 次预算 | 可接受。A 场景 0/8 失败，5 次才 1/8 | 0 | 极低 |

## 5.3 开源对照：同类场景的成熟做法（含一条反例）

对 §5.2 的两个结论做了外部核验，读的是源码而非博客（`raw.githubusercontent.com` 原文 + grep.app 定位）。

| 开源实现 | 关键代码 | 与本项目的差异 |
|---|---|---|
| **NuGet.Client** `src/NuGet.Core/NuGet.Common/PathUtil/FileUtility.cs` | `MaxTries = 3`；`FileSharePermissions = FileShare.ReadWrite \| FileShare.Delete`；`SafeRead`/`SafeReadAsync` 一律以该共享模式打开；写侧 `Move`/`Delete` 各重试 3 次、每次 `Sleep(100)` | 与我们 §5.2 的 H 场景同向：**读者带 Delete 共享 + 短重试**。它 3 次就够，我们 10 次是冗余但无害 |
| **Lucene.Net** `src/Lucene.Net/Store/SimpleFSDirectory.cs:104-107` | 注释原文：加 `FileShare.Delete` 是「刻意偏离 Java 上游」，为的是让 Windows 获得 POSIX 已有的 delete-while-open 语义 | 直接印证「这不是 Windows 怪癖，是共享模式没对齐 POSIX」 |
| **microsoft/BuildXL** `Public/Src/Utilities/Native/IO/Windows/FileUtilities.Win.cs:220-225` | 注释说明：只有当**所有**残留句柄都带 `FileShare.Delete` 时才删得掉 | 说明共享模式是**双侧约定**，单改写侧无效 |
| **dotnet/sdk** `src/Cli/Microsoft.DotNet.Cli.Utils/FileAccessRetrier.cs:55+` | `catch (IOException e) when (e.HResult == 0x80070005)`，10 次**指数**退避；注释点名「Indexer 导致的瞬时拒绝」 | 比我们「按异常类型捕」更精确；但 3000×10 ms 那档是安装器语义，不适用 |
| **cassandra / couchbase / vs-streamjsonrpc** | `MaxDegreeOfParallelism = 1` + `EnsureOrdered = true`（Dataflow）；StreamJsonRpc 还用 `BufferBlock` 做 read-ahead | 与我们的 `Channel` + `SingleReader` 同语义，但 Dataflow 更重（额外包 + 调度层）。**没有理由换** |

三条可采纳、一条明确不学：

1. **读侧统一 `FileShare.ReadWrite | FileShare.Delete`**（NuGet / BuildXL / Lucene.Net / ILSpy / aspnetcore 五处一致）。这是 §5.2 里唯一能把重试次数砍掉三分之二的改动，且是行业共识而非本项目偏好。
2. **重试按 `HResult` 白名单过滤**（`0x80070005` 拒绝访问、`0x80070020` 共享冲突、`0x80070021` 锁冲突）。现实现 `catch (IOException)` 会把磁盘满、路径过长也重试 10 次，白等 0.5 s 才抛出真正原因。
3. **失败仍要抛出**（NuGet 与我们一致：最后一次不吞）。这条已经做对。
4. **不学 NuGet 的 `Replace = Delete(dest) + Move`**。它先删目标再移动，进程在两步之间崩溃会让目标消失，原子性反而倒退——它靠 `ConcurrencyUtilities.ExecuteWithFileLockedAsync` 的跨进程文件锁兜底。我们的 `File.Move(overwrite: true)` 是单次 rename，天然原子，**这一处本项目比 NuGet 更优**。

对结果泵没有找到比 `Channel` + `SingleReader` 更优的通用方案；Dataflow 那条路线（`MaxDOP=1` + `EnsureOrdered`）等价但更重。唯一可借鉴的是「批量 drain 再上屏」（Dataflow 生态与工业上位机的通行做法）——但它是吞吐优化，会改动 `--shot` 的时序断言，需先有指标（§7 第一条）证明每块一次 UI 往返真是瓶颈，**本轮不动**。

**落地情况（2026-11-18 已实施）**：

| 改动 | 位置 | 说明 |
|---|---|---|
| 新增 `AtomicFile.ReadAllText` / `ReadAllTextAsync` | `src/LinqCode.Abstractions/Storage/AtomicFile.cs` | 共享模式 `ReadWrite \| Delete`（与 NuGet.Client 的 `FileSharePermissions` 同口径）；保留 `File.ReadAllText` 的 BOM 检测与「不存在抛 `FileNotFoundException`」语义 |
| `MoveWithRetry` 加 HResult 白名单 | 同上 | 仅 `0x80070005` / `0x80070020` / `0x80070021` 重试；磁盘满、路径过长立即抛（探针实测 268 次瞬态失败全部是 `0x80070005`） |
| 16 处「读-改-写同路径」读点改走新辅助 | AI 4 个 Store、`SettingsStore`、`ConnectionRepository`、`ModuleStateStore`、`PluginSettingsStore`、`PluginPermissionBroker`、`RecoveryService`、`QueryFileService`、`ArcSettingsStore` | 剩余 19 处 `File.ReadAllText` 均为只读外部文件（插件清单、语言资源、更新清单、用户脚本与示例、签名公钥），不属于本问题 |
| 5 处自建「固定 `.tmp` + `Move`」收敛到 `AtomicFile` | `ArcSettingsStore`、`ModuleStateStore`、`QueryFileService`、`PluginSettingsStore`、`PluginPermissionBroker` | 原先固定临时名在同进程并发写时会互相覆盖、且替换被拒无重试；现在统一 GUID 临时名 + 10 次白名单退避 |
| 新增 3 例测试 | `tests/LinqCode.Runtime.Tests/AtomicFileTests.cs` | 并发替换下读不到半截内容且不抛异常、BOM 检测、缺失文件抛 `FileNotFoundException` |

**验证**：`dotnet build LinqCode.sln` 0 警告 0 错误；`dotnet test` **1154 通过 / 0 失败 / 14 项目**（+3）；`--smoke` 退出码 0；`--shot` 末行 `done`、22 张图，`query 1 = 2 items`、`syntax boxes=391`、`graph boxes=5`、`grid 5×40` 与基线逐项一致。

**收尾（2026-11-19）：释放路径的上下文捕获**

`ReadAllTextAsync` 最初写成 `await using var stream = new FileStream(...)`。这行编译能过，但**释放**（`DisposeAsync`）无处配置 `ConfigureAwait`——服务层常在 UI 线程调它，调用点一旦 `.Result`/`.Wait()` 就是死锁，与 `--shot` 那次卡死同类。想显式配置则会撞 CS1503：`stream.ConfigureAwait(false)` 的类型是 `ConfiguredAsyncDisposable`，不再是 `Stream`，后续 `ReadToEndAsync` 用不了。

改法是**去掉 `await using`**，回到同步 `using`：

| 判断依据 | 结论 |
|---|---|
| 只读句柄有无待刷缓冲 | 没有。写入流才需要 `FlushAsync`，读流 `DisposeAsync` 一律同步完成 |
| 流由谁最后关闭 | `using var reader`（声明在后、先释放）已经关了流，`await using` 只是在关一个已关闭的句柄 |
| 同步关闭会不会阻塞 | 不会。`FileOptions.Asynchronous` 的读已 `await` 完成，没有 pending I/O |

即那个 `await using` 从来没有真正走过异步路径，留在那里只有「捕获上下文」一项副作用。同步 `using` 关句柄既省一次续体调度，也把捕获面清零。

新增 1 例回归测试 `ReadAllTextAsyncDoesNotPostBackToCallerContext`：专用线程装一个只记投递的 `SynchronizationContext`（投递即计数，同时把回调转线程池，避免测试自己挂住），大文件强制走真正异步的读分支，要求投递数为 0；若方法真的把续体排回被阻塞的上下文，`Join` 会超时失败。**先红后绿**已验：临时去掉 `ReadToEndAsync` 上的 `ConfigureAwait(false)` → `Expected: 0, Actual: 1` 红；恢复 → 31 ms 绿。

**门禁加固（同一轮顺带）**

`SemanticServiceTests.CompletionAndDiagnosticsStayResponsive` 断言的是绝对墙钟（补全 <250 ms、诊断 <300 ms），单次采样。实测在 14 个测试程序集并行、12 核机器上连续 2 次红，而同一份产物：

| 跑法 | 结果 |
|---|---|
| 单跑该用例 | 31 ms 绿（总计 2 s，含 Roslyn 预热） |
| 全量并行（默认） | 连续 2 次红 |
| 全量串行 `RunConfiguration.MaxCpuCount=1` | 14 工程 / 1155 例全绿 |

结论是采样被调度抖动顶穿，不是回归。改为「预热后取 3 次最小值」：真实退化会让每一次都慢，只有负载抖动才是一次性的——阈值一个数字都没放宽，误报消失。加固后全量并行连跑 2 次全绿（1155 例）。

## 6. 不建议动的（避免为改而改）

- 12 个 Coordinator + `*Host` 端口：收益仅是少几十行声明，动它要改 148 个 Arc 测试。
- 两前端 1.27× 重复：这是「互不引用」的架构承诺，合并等于放弃独立演进。
- `ArcDocument` 1175 行的体量：是文档聚合根，拆分牵动 `_post` 注入与全部结果/调试测试。
- `QueryExecutor` 的 `ConsoleGate` 串行化：进程级 `Console.SetOut` 无并发解，注释已写清升级路径。
- `ArcExceptionLog` 锁内同步写盘：崩溃路径必须同步，异步会丢。
- `ShotRunner` 里 7 处 `Thread.Sleep` + `RunJobs()` 轮询：离线验收脚本是同步流程，轮询是最省事的写法，换 `await` 反而要重构整个脚本骨架。

## 7. 另外三处「还不是债务、但迟早要补」的空白

| 空白 | 现状 | 为什么值得补 |
|---|---|---|
| **运行时指标为零** | 全仓 `Meter`/`ActivitySource` **0 处**（唯一可观测性是日志 + 截图 + `--smoke` 文本） | 「查询耗时 / 结果块数 / 宿主重启次数 / 结果泵排队深度」这四个计数器接入成本约 1 小时，却能把「偶发卡顿」「宿主悄悄重启」从猜测变成曲线 |
| **传输预算只数字数不数字节** | `MaxChunks = 100_000` 条（`FormatOptions.cs:22`）是**条数**上限；单对象侧有 `MaxElements=1000` / `MaxStringLength=1MB`（`BuildOptions.cs:9,11`），但没有「本次运行总字节」预算 | 100 万个「刚好不超限」的中等对象仍能把管道和内存打满。在 `ProcessQuerySession` 已发送字节上做一次累计截断即可 |
| **启动耗时无基线** | `--smoke` 断言正确性，不断言耗时；而 `ArcConnectionService` 在**构造函数里**同步读盘/建库（R4 之外的 P2 项） | 冷启动是用户感知最强的指标，也是「同步读盘」这类改动的唯一验收依据。加一条 `--smoke` 耗时上限断言，顺带给 P2 那两条改造提供护栏 |

---

**总评**：这是一个**纪律性高于平均水准**的代码库——零警告、1151 测试、依赖零环、原生 API 用得住。主要债务不是「设计过度」，而是**公共原语放错层导致的重复**（AtomicFile / IsReparsePoint / CSV）和**一处该用 Channel 却手写了 CAS 队列**。前六条优化都是 1 小时到半天量级。

**第 2 轮落实后的变化**：三条「重复」债务已清（共享原语下沉到 `LinqCode.Abstractions`），结果泵改为 Channel，剪贴板改缓存 + 异步刷新，插件进程补超时。若重新打分：**冗余绕圈 7.5 → 9**、**并发调度 7.5 → 8.5**；过度设计与原生复用两维不变（它们本来就不是问题）。唯一未动的是第 10 条结构性绕路（Dump 走 HTML），这是富文本语义的必要代价。
