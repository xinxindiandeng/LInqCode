# 参考LinqPad — 调试器（netcoredbg）部署与故障排查

> 适用范围：Arc 与 WPF 两个前端共用的调试链路（`LinqCode.Debugger` → netcoredbg → `LinqCode.Host`）。
> 结论均在本机复现过；凡是「已验证排除」的项，请不要重复尝试。
> 平台覆盖：Windows / Linux / macOS 各带自己那份适配器，**Intel Mac（osx-x64）上游无构建**。

## 0. 平台矩阵

| RID | 随包路径 | 适配器 | shim | 说明 |
|---|---|---|---|---|
| `win-x64` | `netcoredbg\netcoredbg.exe` | `netcoredbg.exe` | `dbgshim.dll` | 主发布平台，有真机集成测试 |
| `linux-x64` | `netcoredbg/netcoredbg` | `netcoredbg` | `libdbgshim.so` | 随包 0755；交叉打包时归档里也写 0755 |
| `linux-arm64` | 同上 | `netcoredbg` | `libdbgshim.so` | 同上 |
| `osx-arm64` | 同上 | `netcoredbg` | `libdbgshim.dylib` | Apple Silicon |
| `osx-x64` | — | — | — | 上游 3.2.0-1092 不发布 Intel Mac 构建，调试页会说「该平台没有官方构建」 |

「随包哪一份」由 `Directory.Build.targets` 按**本次构建/发布的目标 RID**（显式 `-r` 优先，
否则 `NETCoreSdkRuntimeIdentifier`）从 `third-party/netcoredbg/<rid>/` 选择，
所以交叉发布（Windows 上打 Linux 包）拿到的仍是 Linux 二进制。

## 1. 适配器从哪来

| 方式 | 命令 / 位置 | 说明 |
|---|---|---|
| 随包分发 | `<程序目录>/netcoredbg/netcoredbg(.exe)` | `Directory.Build.targets` 的 `CopyNetCoreDbg` 从 `third-party/netcoredbg/<rid>` 复制全部文件 + `LICENSE` 到输出目录 |
| 构建前获取 | `pwsh scripts/fetch-netcoredbg.ps1 [-Runtime all]` | 固定版本 `3.2.0-1092` + 四个压缩包各自的 SHA-256；按 RID 解压到 `third-party/netcoredbg/<rid>` |
| 环境变量 | `LINQCODE_NETCOREDBG_PATH` | 指向可执行文件或其目录，优先级最高 |
| 编辑器扩展 | `~/.vscode` / `.trae` / `.cursor` 等宿主目录的 `extensions/<扩展名>/.debugger/netcoredbg`（也探不带点的 `debugger/netcoredbg`） | 兜底：用户装过 C# 扩展就直接用它自带的 |
| 约定目录（Unix） | `/usr/local/bin`、`/opt/homebrew/bin`、`/usr/bin`、`~/.dotnet/tools` | GUI 进程不读登录 shell 的 PATH，光靠 PATH 会出现「终端能找到、双击找不到」 |
| PATH | 最后一项 | — |

查找顺序的**完整候选列表**可通过 `NetCoreDbgLocator.SearchPaths()` 打印；只报「没找到」而不给路径，用户无法自查。

## 2. 硬约束一：Windows 上适配器所在目录必须是纯 ASCII

**这是本机实测出来的硬约束，不是风格要求，且只对 Windows 成立。**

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

> **Linux / macOS 不做镜像**：窄字符路径是 Windows API 的产物，Unix 的路径本身就是 UTF-8 字节，
> `~/学习demo/netcoredbg` 能正常启动。无条件镜像只会白复制 9 MB，并让同一个适配器在磁盘上出现两份。
> `ResolveRunnable` 因此用 `OperatingSystem.IsWindows()` 把这段逻辑限定住（有测试钉住两个平台的行为）。

## 2.1 硬约束二：Unix 上适配器必须有执行位

`Process.Start` 对没有 `x` 位的文件只会抛一句「无法启动适配器」，看不出是权限问题。三处都做了处理：

| 环节 | 处理 |
|---|---|
| 获取二进制 | `fetch-netcoredbg.ps1` 在 Linux/macOS 上 `chmod 755` |
| 构建/发布 | `CopyNetCoreDbg` 在非 Windows 主机上对 `netcoredbg/netcoredbg` 执行 `chmod 755`（MSBuild 的 Copy 不保留执行位） |
| 运行前 | `ResolveRunnable` 读 `File.GetUnixFileMode`，缺 `x` 位就补；补不上（noexec 挂载点、只读目录）抛 `AdapterNotExecutable`，文案直接给 `chmod +x` |

打包门禁另外查**归档里的**模式：Linux/macOS 出 `.tar.gz` 而不是 zip，`Test-UnixArchiveModes`
读回归档断言 apphost、检查宿主、适配器都是 `0755`——zip 不携带可信的 Unix 权限，从 Windows 交叉
打包时源文件根本没有模式可言，只有归档才是用户真正拿到的东西。

## 2.2 启动前核对：适配器是不是本平台的二进制

`ResolveRunnable` 拿到路径后读 4 KB 文件头，判 PE / ELF / Mach-O 与 CPU 架构，**在 `Process.Start` 之前**
就把「放错包」拦下来。理由是定位、执行位都对的二进制照样可能跑不起来，而错误只剩
`Exec format error` / `%1 不是有效的 Win32 应用程序`，用户无法判断是该重下还是该排查环境。

| 判定 | 结果 |
|---|---|
| 格式与当前系统不符（Linux 上放 `.exe`、Windows 上解压 `linux-amd64.tar.gz`） | 抛 `AdapterWrongPlatform`，文案点名「文件是哪个平台、当前是哪个平台、该下哪个包」 |
| 同平台、架构不符（arm64 机器放 x64 包，或反之） | 抛 `AdapterArchitectureMismatch`，给出两边架构与正确包名 |
| macOS arm64 上的 x64、Windows x64 上的 x86 | **放行**（Rosetta 2 / WOW64 能翻译，反向不行） |
| 认不出（自建适配器、shell 包装脚本、加壳产物、文件为空） | **放行**。误判的代价远大于漏判，这里只做「能确定是错的」判定 |

探测是纯读操作，不进缓存、不改文件；每会话一次，4 KB。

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
| `未找到 netcoredbg 调试适配器` | 查找顺序全部落空 | 跑 `scripts/fetch-netcoredbg.ps1`（Unix 加 `-Runtime <rid>`），或设 `LINQCODE_NETCOREDBG_PATH` |
| `当前平台（osx-x64）没有官方 netcoredbg 构建` | Intel Mac 没有上游产物 | 无法用官方二进制；自行编译后用 `LINQCODE_NETCOREDBG_PATH` 指定 |
| `netcoredbg 缺少执行位` | Unix 上没有 `x` 位或目录 noexec | 按文案 `chmod +x`，或把目录换到非 noexec 分区 |
| `netcoredbg 是 Linux 平台的可执行文件，当前系统是 Windows` | 适配器的文件头（ELF/PE/Mach-O）与当前系统不符：放错包了 | 按文案重新获取本平台产物；不需要再猜 `Exec format error` 是哪来的 |
| `netcoredbg 的架构与本机不符：文件是 x64，本机是 arm64` | 同平台、错架构（常见于 Apple Silicon 拿了 x64 包，或反过来） | 换对应架构的包；macOS arm64 跑 x64 走 Rosetta、Windows x64 跑 x86 走 WOW64，这两种已放行不会报错 |
| `0x80004005` + 5 秒 | 握手未完成 | 先确认目录是否含非 ASCII（Windows 已自动镜像）；Unix 先查架构是否与目标进程一致；仍失败再抓 trace |
| `0x80004005` 出现在 `--attach` | 同上，attach 走同一个 shim | 同上 |
| 断点未命中但程序跑完 | 断点解析失败，见 trace 里 `ResolveLineBreakpoint` | 检查 PDB 是否随查询产出（`EmitPdb`） |
| Linux 包解压后 `Permission denied` | 归档里丢了执行位 | 用 tar 解压（不要用只认 zip 的工具）；门禁 `Test-UnixArchiveModes` 会拦住这种包 |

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
