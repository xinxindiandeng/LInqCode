# 参考LinqPad：依赖与许可证台账

> 配套文档：
> [开发架构文档](LINQCode开发架构文档.md) ·
> [编程与架构规范](LINQCode-编程与架构规范.md) ·
> [阶段功能与验收标准](LINQCode-阶段功能与验收标准.md)
> 版本：v1.4（2026-12-30：补全实际引用包的**全称**——Avalonia 各包、Abstractions 包、Sqlite 驱动、WebView2、Pkcs/ProtectedData、xunit 运行器——并加架构测试逐包校验）
> 定位：每引入一个第三方依赖都必须登记；未登记不允许合入。**许可证以引入时的上游 LICENSE 原文为准，本表为决策记录，不替代法务意见。**

---

## 0. 合规底线

| # | 规则 |
|---|---|
| 1 | 只使用 **MIT / Apache-2.0 / BSD / MS-PL** 等宽松许可证；禁止 GPL / AGPL / SSPL / CC-BY-NC / 商业限制许可 |
| 2 | 不复用参考程序（LINQPad）的二进制、图标、帮助正文、示例文本、`.langdef`、`dict.json` |
| 3 | 不破解、不逆向其加密内嵌程序集（`ScriptHost`、`Debugger`、`Drivers.*` 等） |
| 4 | 不沿用其授权/订阅校验机制；如需商业化，授权方案单独立项 |
| 5 | 每个 NuGet 包固定精确版本；版本升级必须重新核对许可证 |
| 6 | 发布物附 `NOTICE` 与 SBOM；CI 执行许可证扫描 |
| 7 | 有疑问的依赖一律不用，先登记「待确认」 |

---

## 1. 运行时依赖（随产品分发）

| 依赖 | 用途 | 许可证 | 分发方式 | 义务/备注 | 状态 |
|---|---|---|---|---|---|
| AvalonEdit (`ICSharpCode.AvalonEdit`) | 代码编辑器控件 | MIT | 随包 DLL | 保留版权与许可声明 | 采用 |
| Roslyn (`Microsoft.CodeAnalysis.CSharp` / `Microsoft.CodeAnalysis.CSharp.Workspaces`) | 编译与语言服务 | MIT | 随包 DLL | 保留 NOTICE | 采用 |
| `Microsoft.Extensions.DependencyInjection`、`Microsoft.Extensions.DependencyInjection.Abstractions` | 组合根 | MIT | 随包 DLL | — | 采用 |
| `Microsoft.Extensions.Logging`、`Microsoft.Extensions.Logging.Abstractions` | 日志 | MIT | 随包 DLL | — | 采用 |
| `Microsoft.Extensions.AI` (+ `.Abstractions`) | AI 聊天/工具契约（`IChatClient`、`AIFunction`） | MIT | 随包 DLL | 保留 NOTICE；仅 `LinqCode.AI` 引用，Provider 走自有 OpenAI 兼容 HTTP 实现 | 采用（P5；M4 起由 10.8.3 升至 **10.11.0**，因 `ModelContextProtocol.Core` 依赖下界提高，锁文件已同步） |
| `ModelContextProtocol.Core` | MCP 客户端：stdio/HTTP 传输、初始化与工具枚举（M4） | MIT | 随包 DLL | 保留 NOTICE；仅 `LinqCode.AI` 引用；仅作为客户端，不随包分发任何 MCP 服务器 | 采用（M4，**2.4.0**） |
| `System.Text.Json` | 序列化 | MIT | BCL/随包 | — | 采用 |
| `StreamJsonRpc` | 跨进程 RPC | MIT | 随包 DLL | 保留 NOTICE | 采用（见 ADR-0002） |
| EF Core (`Microsoft.EntityFrameworkCore.Sqlite`) | 数据驱动 | MIT | 随包 DLL | 保留 NOTICE | 采用 |
| `Microsoft.Data.SqlClient` | SQL Server | MIT | 随包 DLL | 含原生依赖，需核对再分发条款 | 采用 |
| `Microsoft.Data.Sqlite` | SQLite | MIT | 随包 DLL | 含 SQLite 原生库（public domain） | 采用 |
| WebView2 SDK / Runtime（`Microsoft.Web.WebView2`） | 结果渲染 | Microsoft 专有（可再分发） | 依赖系统 Runtime | 需在安装包声明；不得修改 Runtime | 采用（待法务确认分发条款） |
| `Avalonia 12.1.6`（`Avalonia.Desktop` / `Avalonia.Themes.Fluent` / `Avalonia.Fonts.Inter` / `Avalonia.Headless` / `Avalonia.AvaloniaEdit` / `Avalonia.Controls.DataGrid`） | Arc 前端：窗口、主题、字体、无头渲染、代码编辑器与结果表格控件 | MIT | 随包 DLL（仅 `LinqCode.Arc`） | 保留版权与许可声明；与 WPF 前端并列，互不依赖 | 采用 |
| `System.Security.Cryptography.ProtectedData` | Windows 凭据保护（DPAPI，连接密码加密存储） | MIT | 随包 DLL（仅 `LinqCode.Platform.Windows`） | 保留 NOTICE；仅 Windows 目标引用，Arc 侧禁用 | 采用 |
| `System.Security.Cryptography.Pkcs` | 覆盖 SqlClient 传递引入的 9.0.18（已修复漏洞的固定版本） | MIT | 随包 DLL（`LinqCode.Drivers.EFCore`） | 保留 NOTICE；升级时须复核 CVE | 采用（安全固定） |
| `TKCode.Arc` / `TKCode.Arc.Fonts` | Arc 的控件库与图标字体（Dock 布局、编辑器壳、设计令牌） | MIT | 随包 DLL（仅 `LinqCode.Arc`） | 保留版权与许可声明；上游要求 Avalonia ≥ 12.1.5，统一钉 12.1.6 | 采用 |
| `Mono.Cecil` | 读取查询程序集的 IL 与元数据（IL+Native 面板的 IL 行与方法令牌） | MIT | 随包 DLL | 保留 NOTICE；只读编译产物，不做反编译工具分发 | 采用 |
| `ICSharpCode.Decompiler` (ILSpy) | 将查询程序集以 C# 1.0 语法反编译为 C# 栏（`LinqCode.Runtime`，只读） | MIT | 随包 DLL | 保留 NOTICE；仅反编译本机生成的查询产物 | 采用 |
| `Iced` | x64 反汇编（由 `LinqCode.Host --inspect` 单独进程使用） | MIT | 仅随 Host | 保留 LICENSE；不跨进程暴露指令缓冲 | 采用（仅 Host） |
| `netcoredbg` | 调试后端 | MIT | 独立目录随包（按 RID 分包：win-x64 / linux-x64 / linux-arm64 / osx-arm64） | 保留 LICENSE；版本锁定 3.2.0-1092；压缩包 SHA-256 锚定在 `scripts/fetch-netcoredbg.ps1` | 采用（M5） |
| `Microsoft.Win32.Registry` 等 BCL 包 | 平台能力 | MIT | 随包 | — | 采用 |

## 2. 开发/测试依赖（不随产品分发）

| 依赖 | 用途 | 许可证 | 备注 | 状态 |
|---|---|---|---|---|
| xUnit（`xunit` / `xunit.runner.visualstudio`） | 单元/集成测试与运行器 | Apache-2.0 | 保留 NOTICE；运行器仅测试工程引用 | 采用 |
| `Microsoft.NET.Test.Sdk` | 测试宿主 | MIT | — | 采用 |
| `coverlet.collector` | 覆盖率采集（collector 形态，仅显式 `--collect` 时插桩） | MIT | 经 `Directory.Build.targets` 注入全部 `IsTestProject=true` 工程，`PrivateAssets=all` 不随产品分发 | 采用 |
| `Verify` / 快照测试库 | 结果快照 | MIT | 可选 | 候选 |
| ILSpyCmd | 仅用于架构探测 | MIT | **不进入产品**，不反编译受保护程序集 | 已用于探测 |

> 已移除（2026-12-30 逐包核对：全仓 `.csproj` / `.props` / `.targets` 无任何引用）：`FlaUI`、`NuGet.Protocol`、`NuGet.Packaging`、`BenchmarkDotNet`。其中 NuGet 包还原已改为直读 `NuGet.config` 的源配置（见 `NuGetConfigSources.cs`），不再依赖 NuGet 客户端库。

## 3. 明确禁止

| 依赖/做法 | 原因 |
|---|---|
| Actipro SyntaxEditor / DataGrid | 商业授权，复刻不使用 |
| FluentAssertions v8+ | 改为商业许可，禁止引入（v7 及以下也不建议新用） |
| 任何 GPL/AGPL/SSPL 组件 | 与分发模式冲突 |
| 参考程序的 `.langdef`、`dict.json`、图标、示例正文 | 版权风险 |
| 破解/解密其内嵌 `.bin` | 违反合规底线 |

## 4. 版本与供应链规则

| 规则 | 落地 |
|---|---|
| 中央版本管理 | `Directory.Packages.props` + `ManagePackageVersionsCentrally=true` |
| 精确版本 | 禁止浮动版本（`*`、`1.*`）；允许 `[1.2.3]` 精确锁定 |
| 锁文件 | 提交 `packages.lock.json`，CI 用 `--locked-mode` |
| 传递依赖 | 每次新增包运行 `dotnet list package --include-transitive` 并登记 |
| 升级审批 | 升级 PR 必须附：变更点、许可证是否变化、回归结果 |
| SBOM | 发布流水线生成 SPDX/CycloneDX，随安装包提供 |
| NOTICE | 汇总所有 MIT/Apache 依赖的版权行，随发布物提供 |

## 5. CI 检查（M0 起生效）

```powershell
# 1) 中央版本 + 锁文件校验
dotnet restore --locked-mode

# 2) 列出全部依赖（含传递）
dotnet list LinqCode.sln package --include-transitive

# 3) 许可证扫描（工具在 M0 选定，候选：dotnet-project-licenses / CycloneDX）
#    要求：出现禁止许可证即失败
```

**门禁**：新增依赖未登记 → PR 拒绝；出现禁止许可证 → 构建失败；`NOTICE` 缺失 → 发布失败。

## 6. 待确认清单

| # | 事项 | 影响 | 建议 |
|---|---|---|---|
| 1 | WebView2 Runtime 随包/依赖系统的分发条款 | 安装包体积与合规 | 依赖系统 Runtime，安装时检测并引导安装 |
| 2 | `netcoredbg` 随包分发的许可证声明位置 | M5 发布 | 独立 `third-party/netcoredbg/LICENSE` |
| 3 | 安装包工具选型（Inno Setup / WiX / MSIX） | M7 | 优先 MSIX；Inno 备选，登记其许可；决策与检查单见[发布与运维手册](LINQCode-发布与运维手册.md#8-未定项实施前确认) |
| 4 | 是否商业化及授权模式 | 影响 M7 发布基线 | 产品决策，未定前 v1 不含授权校验 |

## 7. 验收

| ID | 验收项 | 判定 |
|---|---|---|
| LIC-01 | 依赖台账完整 | `dotnet list package --include-transitive` 结果与台账一一对应 |
| LIC-02 | 禁止许可证拦截 | 人为引入 GPL 包，CI 失败 |
| LIC-03 | 锁文件生效 | 篡改版本后 `--locked-mode` 还原失败 |
| LIC-04 | NOTICE/SBOM | 发布产物含两者且版权行完整 |
| LIC-05 | 参考程序合规 | 仓库无参考程序二进制/资源，扫描通过 |
