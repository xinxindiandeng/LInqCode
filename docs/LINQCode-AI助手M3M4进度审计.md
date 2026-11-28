# 参考LinqPad：AI 助手 M3/M4 进度审计

> 日期：2026-11-14（初版）／2026-11-14 更新（补测试 + 修 §6.1/§6.2 + 打通会话链路 + MCP 管理 UI）／2026-11-14 更新（AI 面板双栏重排）／2026-11-14 更新（MCP 端到端 + ADR）
> 范围：AI 助手面板改版、M3（会话持久化/工作区）、M4（MCP）三条工作线
> 结论：**MCP 已跑通真实 stdio 端到端**（启动审批 → 握手 → tools/list → 工具审批 → 结果回传），
> 并在过程中发现并修掉一个结果回传缺陷（工具结果被 SDK 序列化成带 `$type` 的 JSON 直接喂给模型）；
> **ADR-0008/0009 已落地**，M4 视为收尾。整体约 **95%**。
> 验证基线：全解决方案 Debug/Release 构建 0 警告 / 0 错误；全量测试 **797 通过 / 0 失败**（其中 `LinqCode.AI.Tests` 112、`LinqCode.UI.Tests` 192）。

---

## 0. 本轮变更摘要（2026-11-14）

| 项 | 状态 | 证据 |
|---|---|---|
| 会话存储行为测试 | ✅ 新增 12 条 | `tests/LinqCode.AI.Tests/AiChatSessionStoreTests.cs` |
| MCP 组件与审批测试 | ✅ 新增 26 条 | `tests/LinqCode.AI.Tests/McpTests.cs` |
| §6.1 状态查询带副作用 | ✅ 已修 | `GetEnabledToolsAsync` 改为纯读快照；`EnabledToolsQueryDoesNotStartServers` |
| §6.2 全局锁覆盖审批/连接 | ✅ 已修 | 锁只护字典增删；`ConnectGate` 串行化单服务器；`StatusQueryIsNotBlockedByPendingApproval` |
| M3 会话链路 | ✅ 已打通 | `AiChatSessionController` + 对话框自动恢复/保存；`AiChatSessionControllerTests` 11 条 |
| 文档标题传入快照 | ✅ 已接 | `ShellAiContextProvider.TitleProvider` |
| 文档冲突（§6.5） | ✅ 已修 | 验收标准 12.1/12.2、安全规范 §5.1、依赖台账 |
| MCP 管理 UI | ✅ 新增 | `AiMcpDialog.xaml(.cs)` + `AiMcpServerDraft`（27 条测试） |
| MCP Shell 接线 | ✅ 新增 | `ShellServices.AiMcp/AiMcpSettings` → `ShellServicesFactory` → AI 面板「MCP」按钮 |
| 会话侧栏（列表/切换/重命名/删除） | ✅ 新增 | `AiChatSessionController.List/Open/Rename/Delete` + `AiSessionListItem`；测试 12 条（含 3 条先红后绿的指针/排序回归） |
| AI 面板双栏重排 | ✅ 已完成 | `AiAssistantDialog.xaml`：左会话栏（224 px）+ 右对话区；图标化工具栏；输入卡片；侧栏在无会话端口时整列收起 |
| 文案 EN / zh-Hans | ✅ 同步 | 新增 17 个 `Dialog.AI.Session*` / `InputFooter` 键，`LocalizationTests.RequiredKeys` 同步 |
| 验收标准 | ✅ 补 AC-AI-SES-06/07/08 | `docs/LINQCode-阶段功能与验收标准.md` §12.1 |
| 离屏渲染证据 | ✅ 两套主题 | `artifacts/screens/ai-panel-sessions.png`、`ai-panel-sessions-dark.png` |
| MCP 真实 stdio 端到端 | ✅ 已完成 | `tests/FakeMcpServer`（手写 JSON-RPC，不引 SDK）+ `McpStdioEndToEndTests` 5 条 |
| 结果回传方言缺陷 | ✅ 已修 | SDK 把内容块序列化成 `{"$type":"text","Text":"..."}` 后以**字符串**返回，模型看到的是协议 JSON；`McpResultFormatter` 现同时认两种方言（3 条新用例） |
| ADR（MCP 传输与审批、DNS 重绑定限制） | ✅ 已写 | `docs/adr/ADR-0008-mcp-transport-and-approval.md`、`ADR-0009-mcp-endpoint-guard.md`；规范 §23 决策表已补两行 |

---

## 1. 完成度总览

| 工作线 | 完成度 | 状态 |
|---|---:|---|
| M3 会话持久化/工作区 | ~85% | ✅ 存储 + 自动保存/恢复 + 标题 + 文档关联 + 侧栏（列表/切换/重命名/删除）；⚠️ 会话不随工作区批量管理 |
| M4 MCP | ~97% | ✅ 配置/守卫/连接/双审批/工具注入/缺陷修复/管理 UI/Shell 接线/真机落盘/**真实 stdio 端到端**/结果回传方言修复/ADR；⚠️ 真实第三方服务器仅手写假服务器验证、工具调用过程未做专门可视化 |
| AI 面板布局与样式 | ~55% | ✅ 双栏（会话栏 + 对话区）、标题与副标题、图标工具栏、输入卡片；⚠️ 搬运/工作区导航、服务器状态内联未做 |
| 门禁与文档 | ~95% | ✅ 新增 8 条 AI 测试（5 端到端 + 3 格式化）；✅ 验收 AC-AI-MCP-10..12 / AC-SEC-10；✅ ADR-0008/0009 |

---

## 2. 验证基线

```text
dotnet build LinqCode.sln                          → 0 警告 / 0 错误（Debug 与 Release）
dotnet test LinqCode.sln --no-build                → 797 通过 / 0 失败
  LinqCode.Runtime.Tests                           → 224 通过
  LinqCode.UI.Tests                                → 192 通过
  LinqCode.AI.Tests                                → 112 通过（+8）
  LinqCode.PluginHost.Tests                        → 78 通过
  LinqCode.Core.Tests                              → 55 通过
  LinqCode.Cli.Tests                               → 44 通过
  LinqCode.Modularity.Tests                        → 33 通过
  LinqCode.Diagnostics.Tests                       → 15 通过
  LinqCode.Architecture.Tests                      → 14 通过
  LinqCode.Debugger.Tests                          → 12 通过
  LinqCode.Drivers.EFCore.Tests                    → 11 通过
  LinqCode.Extensibility.Tests                     → 5 通过
  LinqCode.App.Tests                               → 2 通过
```

说明：M3/M4 的关键约束现在都有行为级断言。本轮三组用例做过**先红后绿**验证：
去掉 `OpenAsync` 里的活动指针写入或 `ListAsync` 的倒序（3 条红）；
把工具返回的 `$type` 内容块直接透传（格式化器 3 条红，即真实缺陷）；
在拒绝分支里偷偷调用一次 `_inner.InvokeAsync`（`DeniedToolCallNeverReachesServer` 的 trace 断言单独变红）。

---

## 3. M3 会话持久化/工作区（~40%）

### 3.1 已完成

| 项 | 证据 |
|---|---|
| 会话/摘要/存储端口/活动指针契约 | [`src/LinqCode.Abstractions/Ai/AiContracts.cs`](../src/LinqCode.Abstractions/Ai/AiContracts.cs)（`IAiChatSessionStore`，约 328 行） |
| 文件存储：GUID 会话、原子替换、目录沙箱、活动指针 | [`src/LinqCode.AI/Sessions/FileAiChatSessionStore.cs`](../src/LinqCode.AI/Sessions/FileAiChatSessionStore.cs) |
| 规模约束：200 会话 / 400 轮 / 单轮 64K / 单会话 512K / 单文件 4MB | 同上，文件头常量与 `NormalizeSession` |
| 只持久化 `user`/`assistant` 文本，推理与工具数据不落盘 | 同上，`NormalizeSession` 角色白名单 |
| DI 注册 | [`src/LinqCode.AI/AiServiceCollectionExtensions.cs`](../src/LinqCode.AI/AiServiceCollectionExtensions.cs)（约 33 行） |

### 3.2 未完成

| 项 | 现状 |
|---|---|
| 聊天自动保存 / 恢复会话 / 按首条消息生成标题 | ✅ 已做。`AiChatSessionController` 负责恢复/追加/重置；对话框发送成功后自动落盘，标题取首条用户消息前 40 字 |
| 会话侧栏、新建、重命名、删除、切换 | ✅ 已做。左栏列表（标题 + 本地时间 + 轮数）+ 新建/重命名/删除三个图标按钮；切换会重画正文并同步活动指针；改标题走 `RenameAsync`（空白拒绝、超 60 字截断）；删除当前会话会清空活动指针并回到欢迎态 |
| 文档标题关联 | ✅ 已接。`ShellAiContextProvider.TitleProvider` → `AiContextSnapshot.DocumentTitle`，写入会话 |
| 会话与脚本工作区联动（打开文档恢复会话） | ✅ 已做。会话绑定 `DocumentId`，与当前文档不一致时不恢复（防串台） |
| 单元测试 | ✅ 新增 12 条存储测试 + 11 条编排测试 |

---

## 4. M4 MCP（~97%）

### 4.1 已完成

| 项 | 证据 |
|---|---|
| 配置模型与持久化：无密钥/环境变量，32 台上限，ID 校验，原子写 | [`src/LinqCode.AI/Mcp/FileAiMcpSettingsService.cs`](../src/LinqCode.AI/Mcp/FileAiMcpSettingsService.cs) |
| 端点守卫：拒绝 userinfo、元数据主机、链路本地/组播地址，远程明文 HTTP 拒绝（回环除外） | [`src/LinqCode.AI/Mcp/McpEndpointGuard.cs`](../src/LinqCode.AI/Mcp/McpEndpointGuard.cs) |
| 工具名映射：`mcp_{server}_{tool}`，安全字符，超长追加哈希 | [`src/LinqCode.AI/Mcp/McpToolName.cs`](../src/LinqCode.AI/Mcp/McpToolName.cs) |
| 结果格式化：提取 text content、图片/音频省略、structuredContent、错误前缀、截断 | [`src/LinqCode.AI/Mcp/McpResultFormatter.cs`](../src/LinqCode.AI/Mcp/McpResultFormatter.cs) |
| 官方 SDK 连接：stdio 净化环境（不继承父进程变量）、HTTP AutoDetect、初始化超时 | [`src/LinqCode.AI/Mcp/McpConnection.cs`](../src/LinqCode.AI/Mcp/McpConnection.cs) |
| 双审批：服务器启动 + 每次工具调用；审批键含配置指纹，配置变更强制重新授权 | [`src/LinqCode.AI/Mcp/AiMcpService.cs`](../src/LinqCode.AI/Mcp/AiMcpService.cs)、[`ApprovedMcpFunction.cs`](../src/LinqCode.AI/Mcp/ApprovedMcpFunction.cs) |
| 工具注入聊天：`allowTools` 时加载 MCP 工具，失败仅降级不影响内置工具 | [`src/LinqCode.AI/Chat/AiChatService.cs`](../src/LinqCode.AI/Chat/AiChatService.cs)（约 192 行） |
| DI 注册（配置服务 / 连接工厂 / 运行时服务） | [`src/LinqCode.AI/AiServiceCollectionExtensions.cs`](../src/LinqCode.AI/AiServiceCollectionExtensions.cs)（约 33–49 行） |
| 依赖：`ModelContextProtocol.Core 2.4.0`，MEAI 升至 10.11.0 | [`src/LinqCode.AI/LinqCode.AI.csproj`](../src/LinqCode.AI/LinqCode.AI.csproj)、[`Directory.Packages.props`](../Directory.Packages.props) |

### 4.2 未完成

| 项 | 现状 |
|---|---|
| MCP 管理 UI：服务器增删改、启用开关、测试连接、状态/工具列表 | ✅ 已做。`AiMcpDialog`（列表 + 表单 + 测试/刷新/保存），`AiMcpServerDraft` 承担校验与转换 |
| 状态刷新与审批交互接线（Shell 端口/Func 注入） | ✅ 已接。`ShellServices.AiMcp/AiMcpSettings` → AI 面板「MCP」按钮；`WpfAiApprovalPrompt` 覆盖 `DenyAllApprovalPrompt` |
| 单元测试：配置校验、端点守卫、工具名、结果格式化、审批拒绝 | ✅ 新增 26 条（含 2 条结构性回归）+ 27 条草稿/校验测试 |
| 本地假 stdio 服务器端到端验证 | ✅ 已做。`tests/FakeMcpServer` 是**手写 JSON-RPC、不引用 MCP SDK** 的假服务器（逐行 JSON-RPC 2.0、版本协商回显、三个工具覆盖文本/数值/`isError`、`--trace` 记录调用）；`McpStdioEndToEndTests` 用真实 `StdioClientTransport` 拉起子进程，跑完启动审批 → 握手 → `tools/list` → 工具审批 → 结果回传 |
| 工具结果回传方言 | ✅ 已修。实测 SDK 成功路径返回的是**字符串** `{"$type":"text","Text":"echo:hello",...}`（反射序列化的内容块），错误路径才是协议字段名（`isError`/`content`）。旧实现直接把第一种原样交给模型；`McpResultFormatter` 现在两种都拆 |
| 文档：安全规范 MCP 边界、验收标准、ADR、许可证台账 | ✅ 安全规范 §5.1（+ AC-SEC-10 拒绝即不触达）/ 验收标准 12.2（+ AC-AI-MCP-10..12）/ 台账 / **ADR-0008、ADR-0009** 均已补 |

---

### 4.3 端到端实测记录

**做了什么**：新建 `tests/FakeMcpServer`（`LinqCode.FakeMcpServer`，已加入解决方案），手写 JSON-RPC over stdio，
**刻意不引用 `ModelContextProtocol`**——若服务端也用同一个 SDK，"握手成功"只证明它跟自己一致。
它实现 `initialize`（回显客户端请求的协议版本）、`tools/list`、`tools/call`、`ping`，
提供 `echo`（文本 + 自称 `readOnlyHint`）、`add`（数值参数）、`fail`（`isError`）三个工具，
并用 `--trace <path>` 在启动时清空、每次 `tools/call` 追加一行。

**结论一：握手本身没问题。** SDK 的 stdio 传输是**逐行 JSON-RPC 2.0**（不是 LSP 的 `Content-Length` 头），
`initialize` 只要把客户端请求的版本回显就能继续，不需要服务端猜协议世代。

**结论二：结果回传有真缺陷（已修）。** 成功路径下 SDK 交给调用方的是**字符串**
`{"$type":"text","Text":"echo:hello","Annotations":null,...}`（反射序列化的内容块），
而错误路径是协议字段名的 `{"isError":true,"content":[...]}`。旧 `McpResultFormatter` 只认后者，
于是模型看到的第一种形态是**一整段协议 JSON**——既费 token 也读不出内容。
现在 `McpResultFormatter` 两条路径都拆（含 `content`/`Content`、`text`/`Text`、`type`/`$type` 回退与块数组），
并新增 3 条用例钉住这两种方言。若 SDK 升级改了形态，端到端用例会先红。

**结论三：拒绝要能证伪。** `DeniedToolCallNeverReachesServer` 不只看返回值，还断言 `--trace` 文件
**存在但为空**：存在 = 子进程确实起来了，空 = 那次被拒绝的调用根本没走管道。
把拒绝分支改成"先偷偷调一次再返回拒绝文案"，这条断言立刻变红——返回值断言则抓不到。

---

## 5. AI 面板布局与样式（~55%）

本轮已重排为双栏：

```text
┌───────────────┬──────────────────────────────────────────────┐
│ 会话  ＋ ✎ 🗑 │ 会话标题                      ⚙  💡  🕘  🌐  │
│ ───────────── │ 未关联文档 · 8 轮                             │
│ ▸ 会话 A      │ ┌──────────────────────────────────────────┐ │
│   11-14 23:42 │ │ 你                                        │ │
│   会话 B      │ │ 帮我按客户汇总订单金额…                    │ │
│   会话 C      │ │ 助手  ```代码块```                        │ │
│               │ └──────────────────────────────────────────┘ │
│               │ ┌ 输入卡片 ────────────────────────────────┐ │
│               │ │ [输入框]                                  │ │
│               │ │ ☑选区 ☑上次运行  Enter 发送…  [发送][取消]│ │
│               │ └──────────────────────────────────────────┘ │
└───────────────┴──────────────────────────────────────────────┘
```

要点：

- 侧栏条目 = 标题（半粗、超长省略）+ `MM-dd HH:mm · N 轮`（本地时区，`AiSessionText.Summarize` 负责换算）；
- 列表按 `UpdatedAt` 倒序，`IsCurrent` 决定刷新后重新选中谁（不靠"记住索引"，避免列表变动后串行）；
- 刷新列表时用 `_suppressSessionSelection` 压住 `SelectionChanged`，否则重建 ItemsSource 会触发一次假切换；
- 没有 `IAiChatSessionStore` 时侧栏整列收起（`SessionsColumn.Width = 0`），而不是留一块永远为空的列表；
- 图标按钮统一用 `IconButtonStyle`（Segoe MDL2），显式 28×28，不依赖隐式样式给的尺寸；
- 输入框 `BorderThickness=0` + 卡片 `CornerRadius=6`，输入焦点下沿仍是 Fluent 的强调线（刻意保留，作为"正在输入"的提示）。

仍缺：工作区/文件夹维度的导航、MCP 服务器状态内联到标题栏、消息级操作（复制/重发/引用选区）。

---

## 6. 风险与待决策项

### 6.1 `GetEnabledToolsAsync` 带副作用（✅ 已修复）

原实现内部先调 `GetFunctionsAsync`，会弹出服务器启动审批。现改为**纯读快照**：只报告已连上（Ready）的服务器工具，不建连接、不弹审批。
回归用例：`McpServiceTests.EnabledToolsQueryDoesNotStartServers`（断言审批 0 次、连接 0 次）。

### 6.2 全局信号量覆盖审批与网络连接（✅ 已修复）

`_gate` 现在只保护字典项的增删（短临界区）；等待用户审批与建立连接（最长 15 s）全部在锁外，同一服务器由 `RuntimeEntry.ConnectGate` 串行化。
`GetStatusAsync` / `GetEnabledToolsAsync` 完全不取锁，只读不可变快照。
回归用例：`McpServiceTests.StatusQueryIsNotBlockedByPendingApproval`（审批挂起时状态查询 2 s 内返回；旧实现会一直阻塞）。

### 6.3 端点守卫不含 DNS 解析（⚠️ 已知限制，v1 接受）

守卫只校验字面 IP/主机名，无法阻止 DNS 重绑定到元数据或私网地址。已登记到[安全规范 §5.1](LINQCode-安全与隐私规范.md)的「已知限制」，
并在 [ADR-0009](adr/ADR-0009-mcp-endpoint-guard.md) 里写清了三件事：为什么现在不接管 DNS 解析、
私有网段**有意**放行、以及重定向未做逐跳校验。复审条件：端点一旦可由模型写入或从市场一键安装，必须升级为连接层 IP 钉扎。

### 6.4 会话链路（✅ 已打通）

关闭 AI 面板不再丢历史：发送成功后自动写回会话文件，重开时按活动指针恢复；会话绑定 `DocumentId`，与当前脚本不一致时不会串台。
存储层的规模与隐私约束均有行为断言（12 条）。

### 6.5 文档与实现冲突（✅ 已修复）

- 验收标准的「不做 MCP 外部集成」已改为「已纳入 M4」，并新增 12.1（会话）/12.2（MCP）两节与 10 条验收；
- 依赖台账已登记 `ModelContextProtocol.Core 2.4.0`，并注明 MEAI 10.8.3 → 10.11.0 的升级原因；
- 安全规范新增 §5.1 MCP 专项（出网、子进程、双审批、日志、已知限制）与 AC-SEC-07/08/09。

### 6.6 版本与锁文件（✅ 已处理）

MEAI 版本变更原因已写入台账备注；锁文件保持同步。

---

## 7. 剩余工作顺序

1. ~~**补测试**~~ ✅ 完成：会话存储 12 条、MCP 26 条、会话编排 11 条、MCP 草稿/校验 27 条。
2. ~~**打通会话**~~ ✅ 完成：自动保存/恢复、标题生成、文档标题传入；§6.1/§6.2 已修。
3. ~~**MCP 管理对话框**~~ ✅ 完成：`AiMcpDialog` 增删改 / 启用 / 测试连接 / 状态与工具列表；Shell 端口与 AI 面板入口已接；真机验证「新增 → 保存 → 落盘」。
4. ~~**重做 AI 面板其余部分**~~ ✅ 完成：左侧会话栏（列表/切换/重命名/删除）、标题与副标题、图标工具栏、输入卡片化；EN / zh-Hans 文案同步（17 个新键）。
5. ~~**文档收尾**~~ ✅ 完成：ADR-0008（MCP 传输与双审批）、ADR-0009（端点守卫与 DNS 重绑定限制）；规范 §23 决策表已补两行；其余文档同步。
6. ~~**端到端验证**~~ ✅ 完成：`tests/FakeMcpServer` + `McpStdioEndToEndTests` 跑通「启动审批 → 握手 → tools/list → 工具审批 → 结果回传」，并修掉结果回传方言缺陷。
7. **收尾（下一步）**：本地假服务器**不支持环境变量**，需要密钥的第三方服务器仍接不上；工具调用过程没有专门可视化（只在 transcript 里以文本出现）；`artifacts/publish` 需重新发布才带上本轮 UI 与 MCP 修复。

---

## 8. 审计方法与局限

- 依据源码、项目文件、资源文件与文档的静态检查，以及构建/测试命令的实际输出；
- M3/M4 的关键约束已改为**行为级验证**（112 条 AI 测试 + 192 条 UI 测试）；本轮三组新用例都做过先红后绿（会话指针/排序、结果回传方言、拒绝不触达）；
- 面板外观用**离屏渲染**取证（`artifacts/screens/ai-panel-sessions{,-dark}.png`）：先铺窗口底色再叠 `VisualBrush(content)`，否则透明底会被看图工具各补各的底，看起来像"深色下标题变暗"的假缺陷；
- MCP 管理 UI 做过一次真机冒烟：AI 面板可达 → MCP 对话框显示 → UIA 填表保存 → `mcp.json` 落盘（`id` 由名称 slug 生成）；冒烟用的自检代码已删除；
- **MCP 已跑真实 stdio 端到端**（`McpStdioEndToEndTests`，真实子进程 + 真实 SDK 客户端 + 手写服务端）：
  握手、双审批、工具注入、结果回传、拒绝不触达都有行为断言；
- 仍未验证的：真实第三方 MCP 服务器（`npx`/`uvx` 那一类，需要网络与 Node/Python 环境）、HTTP 传输、
  WPF 审批弹窗的交互路径（单测覆盖了 `ApprovalGate`，但"弹窗本身长什么样、点了取消会怎样"只做过一次冒烟）；
- 假服务器**不支持环境变量注入**，因此"需要 API Key 的服务器"这条路径无法端到端验证——这是配置模型（不存密钥）的已知后果；
- 完成度为按工作项粗略加权，用于排期参考，不作为验收结论。