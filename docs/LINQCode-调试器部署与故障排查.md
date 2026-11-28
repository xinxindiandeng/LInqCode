# 参考LinqPad — 调试器（netcoredbg）部署与故障排查

> 适用范围：Arc 与 WPF 两个前端共用的调试链路（`LinqCode.Debugger` → netcoredbg → `LinqCode.Host`）。
> 结论均在本机复现过；凡是「已验证排除」的项，请不要重复尝试。

## 1. 适配器从哪来

| 方式 | 命令 / 位置 | 说明 |
|---|---|---|
| 随包分发 | `<程序目录>\netcoredbg\netcoredbg.exe` | `Directory.Build.targets` 的 `CopyNetCoreDbg` 从 `third-party\netcoredbg` 复制 `*.exe;*.dll;LICENSE` 到输出目录 |
| 构建前获取 | `scripts\fetch-netcoredbg.ps1` | 固定版本 `3.2.0-1092` + SHA-256 校验，先镜像后官方；解压到 `third-party\netcoredbg` |
| 环境变量 | `LINQCODE_NETCOREDBG_PATH` | 指向可执行文件或其目录，优先级最高 |
| 编辑器扩展 | `%USERPROFILE%` 下 `.vscode` / `.trae` / `.cursor` 等宿主目录的 `extensions\<扩展名>` | 兜底：用户装过 C# 扩展就直接用它自带的 |
| PATH | 最后一项 | — |

查找顺序的**完整候选列表**可通过 `NetCoreDbgLocator.SearchPaths()` 打印；只报「没找到」而不给路径，用户无法自查。

## 2. 硬约束：适配器所在目录必须是纯 ASCII

**这是本机实测出来的硬约束，不是风格要求。**

netcoredbg 内部按窄字符解析自身路径。只要它所在的目录含非 ASCII 字符（例如本仓库默认的
`G:\学习demo\CSharpDemo\LinqPadDemo\third-party\netcoredbg`），启动握手就会失败，表现是：

```
Failed command 'configurationDone' : 0x80004005
```

约 5 秒后返回，**适配器不打任何日志、stderr 为空、目标进程的 Main 从未执行**，
`--log=<文件>` 也只有 4 行 `main.cpp` 级别的记录。这类「一句话十六进制」的报错如果不去挖，
会让人误判成 .NET 10 不兼容。

### 对照实验（同一份二进制，唯一变量是路径）

| 适配器目录 | `--run` 一个普通 net10 控制台程序 | DAP 调试 `LinqCode.Host` |
|---|---|---|
| `C:\nctmp\ntc`（纯 ASCII） | 正常，打印 `thread created` / `System.Private.CoreLib.dll` | **1 秒内命中断点** |
| `G:\学习demo\...\ncprobe\ntc-cn`（含中文） | `Error: 0x80004005 E_FAIL` | `configurationDone : 0x80004005` |

### 处理方式：启动前自动镜像到 ASCII 目录

`NetCoreDbgLocator.ResolveRunnable()` 取代了直接 `Resolve()`：

1. 解析出适配器路径；
2. 路径含非 ASCII 字符 → 把**整个适配器目录**（含 `dbgshim.dll`、`ManagedPart.dll`、Roslyn 部件）复制到
   `%LOCALAPPDATA%\LinqCode\netcoredbg\<源目录哈希>`；
3. 目标目录已存在则直接复用，避免每次调试都复制 8.6 MB；
4. 若 `%LOCALAPPDATA%` 本身也含中文（中文用户名），依次退化到 `%ProgramData%\LinqCode\netcoredbg`、
   `%TEMP%\linqcode-netcoredbg`，并且**只接受本身是纯 ASCII 的候选**；全都不可用时抛
   `DebugMessages.AdapterRelocationFailed`（带上源目录与失败原因）。

镜像目录是缓存，可随时整目录删除；下次启动会重建。升级适配器后哈希不变（按源目录算），
如需强制刷新可直接删掉对应哈希目录。

## 3. 排障开关

| 变量 | 作用 |
|---|---|
| `LINQCODE_NETCOREDBG_PATH` | 指定适配器，绕过查找顺序 |
| `LINQCODE_DEBUG_ADAPTER_LOG=<文件路径>` | 适配器以 `--log=<路径>` 启动，把它自己的时序写下来 |

DAP 层失败时抛出的异常已经自动附带：失败的 DAP 命令与适配器错误码、适配器 stderr、
以及针对 `0x80004005` 的下一步提示。**再往下就只能靠 `LINQCODE_DEBUG_ADAPTER_LOG`** ——
netcoredbg 的 `LOGE` 行（例如 `breakpoints_line.cpp: ResolveBreakpoint ... 0x80004005`）
是判断「断点没解析」还是「握手没完成」的唯一依据。

## 4. 典型症状对照

| 症状 | 含义 | 处理 |
|---|---|---|
| `未找到 netcoredbg 调试适配器` | 查找顺序全部落空 | 跑 `scripts\fetch-netcoredbg.ps1`，或设 `LINQCODE_NETCOREDBG_PATH` |
| `0x80004005` + 5 秒 | 握手未完成 | 先确认目录是否含非 ASCII（本版已自动镜像）；仍失败再抓 trace |
| `0x80004005` 出现在 `--attach` | 同上，attach 走同一个 shim | 同上 |
| 断点未命中但程序跑完 | 断点解析失败，见 trace 里 `ResolveLineBreakpoint` | 检查 PDB 是否随查询产出（`EmitPdb`） |

## 5. 已验证排除的原因（别重复踩）

本机（Windows，.NET SDK 11.0.100，运行时 3.1/5/6/7/8/9/10/11 并存）逐项验证：

| 假设 | 结论 | 证据 |
|---|---|---|
| .NET 10 与 netcoredbg 3.2.0 不兼容 | **否** | 换成 ASCII 路径后，把 .NET 10 的 `LinqCode.Host` 调到 1 秒内命中断点 |
| 沙箱/权限阻止调试 | **否** | `OpenProcess(PROCESS_ALL_ACCESS)`、`DebugActiveProcess` 对活动 .NET 进程均成功 |
| 诊断 IPC 被挡 | **否** | `dotnet-counters collect` 能正常采集同一进程 |
| dbgshim 某导出缺失/损坏 | **否** | `EnumerateCLRs` / `CreateVersionStringFromModule` / `CreateDebuggingInterfaceFromVersionEx`（返回有效 ICorDebug）/ `CreateProcessForLaunch` / `ResumeProcess` / `RegisterForRuntimeStartup`（125ms 回调）全部正常 |
| 目标进程从未创建 | 曾误判 | 采样可见 `dotnet.exe` 子进程存在，但 Main 未执行——它停在调试器握手上 |
| 缺少 `env` 键 | 仅噪声 | `vscodeprotocol.cpp` 用 `arguments.at("env")` 读取，缺键抛 `out_of_range` 但被内部 catch 成一行 `LOGI`；我们仍显式发空对象以免日志里出现假线索 |
| CLI `--run` 也报 E_FAIL | 另有原因 | CLI 模式的 `ioredirect` 在 stdin 被重定向时报 `can't issue read request for real stdin` 并 `std::terminate`；与 DAP 路径无关 |

## 6. 真实链路集成测试

`NetCoreDbgIntegrationTests` 是**显式开启**的：

```powershell
$env:LINQCODE_DEBUGGER_INTEGRATION = "1"
dotnet test tests/LinqCode.Debugger.Tests
```

默认不跑。原因：它要求宿主能真正跑起探针 —— 适配器存在只是必要条件，
在受限机器或适配器版本不匹配时仍会失败，而这类失败与被测代码无关，
不该把默认门禁染红。协议层（initialize/launch/断点/暂停/继续/变量）由 `FakeDapAdapter` 覆盖，
默认门禁不依赖外部可执行文件。

开启后请顺手确认它**真的会红**：把 `LINQCODE_NETCOREDBG_PATH` 指向一个含中文
的适配器目录副本，应复现 `0x80004005`；指向 ASCII 目录应立即通过。
「先证明探针会红，再相信它是绿的」。
