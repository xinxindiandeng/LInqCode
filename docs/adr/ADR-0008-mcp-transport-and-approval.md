# ADR-0008 MCP 传输与审批：按需启动 + 每次调用单独审批

> 状态：已接受 · 影响阶段：M8 / M4（AI 助手） · 日期：2026-11-14
> 相关代码：`src/LinqCode.AI/Mcp/`、`src/LinqCode.Abstractions/Ai/AiContracts.cs`
> 相关文档：`LINQCode-安全与隐私规范.md` §5.1、`LINQCode-阶段功能与验收标准.md` §12.2

## 背景

AI 助手要接外部工具生态（MCP）。但本产品的威胁模型是「除用户脚本外，一切外部能力默认不可信」：
MCP 服务器可以是一个本地进程（读写文件、连数据库），也可以是一个远程端点（外发数据）。
安全规范 §5.1 要求：外部进程执行必须逐次可见、可拒；配置里不保存任何密钥正文。

同时有两个现实约束：

1. 桌面侧的主流 MCP 服务器走 **stdio**（`npx`/`uvx`/本地 exe），靠管道通信，不开端口；
2. 一部分团队已经在跑**远程** MCP（HTTP/SSE），不能只支持本地。

## 决策

1. **传输实现**：用 `ModelContextProtocol.Core` 2.4.0 的 `McpClient`，stdio 走 `StdioClientTransport`，
   HTTP 走 `HttpClientTransport`（`AutoDetect`）。stdio 子进程 **不继承**父进程环境变量，
   只给 SDK 的默认集合（PATH/HOME/临时目录等）——避免把宿主的令牌、代理密码顺手带出去。
2. **双闸门**：`Enabled = true` 只代表「候选」，不等于「已启动」。
   - 启动审批：真正需要工具时才请求，审批键 `mcp.start.<serverId>.<配置指纹前 8 位>`，
     摘要里写明传输方式、完整命令行或端点、工作目录。
   - 调用审批：**每次**工具调用再请求一次，审批键 `<限定工具名>.<配置指纹前 8 位>`。
   - 配置指纹 = `id/transport/command/arguments/workingDirectory/endpoint` 的 SHA-256 前若干位；
     改任何一个字段，旧授权自动失效并重新审批。
3. **自称只读不作数**：服务器在 `annotations.readOnlyHint` 里说自己只读，`ApprovedMcpFunction`
   仍然按 `IsWrite = true` 走审批。该标记只用于 UI 展示（`AiMcpToolInfo.ReadOnly`）。
4. **工具名限定**：外部工具统一改名为 `mcp_<serverId>_<tool>`，避免与内置工具撞名；
   撞名或超过 `MaxMcpTools` 的条目跳过并记警告，不影响内置工具。
5. **状态查询无副作用**：`GetStatusAsync` / `GetEnabledToolsAsync` 只读内存快照，
   既不连接也不弹审批；全局锁只保护字典增删，等待审批与建立连接都在锁外；
   同一服务器的并发连接由 `ConnectGate` 串行化。
6. **结果裁剪**：工具结果统一转纯文本（`McpResultFormatter`），图片/音频降级为占位符，
   超过 `MaxToolResultChars` 截断。

## 备选方案

| 方案 | 否决理由 |
|---|---|
| 只做 HTTP | 桌面生态的 MCP 服务器以 stdio 为主，且本地进程不需要开端口 |
| 只做 stdio | 远程 MCP 无法接入 |
| 复用宿主自身的工具注册表 | 无法对接第三方 MCP 服务器，等于不做 MCP |
| 一次审批、全会话放行 | 一次误批等于后续全部放行；保留 `AllowedForSession` 作为用户显式选择，不作为默认 |
| 自己实现 MCP 协议 | 协议仍在演进，维护成本高于收益（但**测试**里手写服务端，见下） |

## 后果

**正面**

- 默认拒绝：没有审批端口时（`DenyAllApprovalPrompt`）任何 MCP 都不会启动；WPF 宿主注入 `WpfAiApprovalPrompt`。
- 双闸门 + 指纹绑定，配置一改就要重新点头，不会出现「改了命令还沿用旧授权」。
- 单服务器失败隔离：连接失败只把自己标成 `Failed`，内置工具与聊天继续可用。
- 可验证：`tests/FakeMcpServer` 是一个手写 JSON-RPC 的假服务器（**不引用 MCP SDK**），
  `McpStdioEndToEndTests` 用真实子进程跑完「启动审批 → 握手 → tools/list → 工具审批 → 结果回传」。

**负面**

- 每次改配置都要再审批一次，体验偏重；`AllowedForSession` 会削弱单次审批的颗粒度。
- stdio 不支持配置环境变量，部分服务器（需要 `API_KEY` 的那类）现在接不上；
  这是有意的取舍——配置里不允许出现密钥正文。
- HTTP 传输仍有 DNS 重绑定残余风险，见 ADR-0009。
- 结果统一降级为文本，模型拿不到结构化对象（`structuredContent` 以文本片段透传）。

## 复审条件

- MCP SDK 主版本升级（返回结构已实测会因路径不同而变，见 `McpResultFormatter` 注释）；
- 引入 OAuth 或服务器级授权；
- 需要为 stdio 服务器配置环境变量；
- 启用服务器数或工具数超过 `MaxMcpTools`，需要分组或延迟加载。
