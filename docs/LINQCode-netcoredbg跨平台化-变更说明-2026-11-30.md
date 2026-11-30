# 变更说明：netcoredbg 跨平台化与 Arc 分平台分发（2026-11-30）

> 面向对象：团队成员 / CI 维护者 / 发布负责人
> 变更性质：能力扩展（原仅 Windows → Windows + Linux + macOS），含脚本接口与产物格式变更
> 兼容性：源码兼容；**构建机需重跑一次获取脚本**；Unix 发布产物由 `.zip` 改为 `.tar.gz`

## 1. 一句话总结

调试器适配器 `netcoredbg` 从「只有 Windows 二进制」扩展为按 RID 分包（win-x64 / linux-x64 / linux-arm64 / osx-arm64），
Arc 的构建、打包、发布三条链路全部按目标平台分流；Linux/macOS 包内现在自带可直接执行的适配器，
调试功能在这两个平台上从「如实不可用」变为「开箱可用」（osx-x64 例外，上游无该构建）。

## 2. 背景与问题

改动前存在三个互相牵连的问题：

| 问题 | 现象 |
|---|---|
| 获取侧写死 Windows | `fetch-netcoredbg.ps1` 只认 `netcoredbg-win64.zip`，非 Windows 构建机拿不到适配器 |
| 构建侧写死 `*.dll` | `Directory.Build.targets` 只复制 `*.exe;*.dll`，Unix 的 `libdbgshim.so/.dylib` 会被漏掉，且不会补执行位 |
| 分发侧写死 `.exe` 与 zip | `package-arc.ps1` 把主程序名写死为 `LinqCode.Arc.exe`，且 zip 无法表达 Unix 执行位 |
| 文案侧写死平台 | 缺失提示固定说 `netcoredbg-win64.zip` + `dbgshim.dll`，Linux 用户照着做必然失败 |

## 3. 上游事实（先核对再实现）

`netcoredbg 3.2.0-1092` 官方只发布 4 个压缩包，**没有 Intel Mac 构建**：

| RID | 官方包 | 适配器 | shim | 执行位 |
|---|---|---|---|---|
| win-x64 | `netcoredbg-win64.zip` | `netcoredbg.exe` | `dbgshim.dll` | — |
| linux-x64 | `netcoredbg-linux-amd64.tar.gz` | `netcoredbg` | `libdbgshim.so` | 0755 |
| linux-arm64 | `netcoredbg-linux-arm64.tar.gz` | `netcoredbg` | `libdbgshim.so` | 0755 |
| osx-arm64 | `netcoredbg-osx-arm64.zip` | `netcoredbg` | `libdbgshim.dylib` | 0755 |
| osx-x64 | **无** | — | — | 如实报「该平台无官方构建」，不拿 arm64 顶替 |

四个包（含 Windows）的 SHA-256 已 pin 进 `scripts/fetch-netcoredbg.ps1` 的版本表，逐包校验后再解压。
osx zip 内的 `__MACOSX/._*` 资源叉在解压阶段过滤。

## 4. 改动清单

### 4.1 目录布局与获取

- `third-party/netcoredbg/<rid>/` 新布局；**旧扁平布局继续可用**（仅 Windows，兼容未重跑脚本的机器）。
- `scripts/fetch-netcoredbg.ps1` 新增 `-Runtime auto|all|<rid>`：
  - `auto`（默认）= 当前宿主 RID，`all` = 四个平台全下，也可指定单个 RID；
  - zip 走 `Expand-Archive`，tar.gz 走 `System.Formats.Tar`（不依赖外部 `tar`）；
  - 校验 SHA-256 + 适配器与 shim 是否存在，Unix 补 `chmod 755`；
  - 明确区分「上游不支持该平台」与「RID 拼错」两种失败。

### 4.2 构建期复制

- `Directory.Build.targets`：目标 RID 由 `_HostRuntimeIdentifier` 决定（显式 `-r` 优先，否则 `NETCoreSdkRuntimeIdentifier`），据此选适配器目录。
- 复制集合按平台取：Windows 为 `*.exe;*.dll;LICENSE`，Unix 为适配器 + `*.so` / `*.dylib`；Unix 构建后补执行位。
- 缺包时的警告带当前平台与正确包名，不再是「去下 win64.zip」。
- **原生库平铺（`FlattenNativeAssets`）与 runtimes 裁剪（`PruneForeignRuntimes`）同步参数化**：族目录 Windows 用 `win`、Unix 用 `unix`。此前只留 `win`，Linux 上 `Microsoft.Data.SqlClient` 会缺托管实现。

### 4.3 定位器与文案

- 新增 `src/LinqCode.Abstractions/Debugging/NetCoreDbgArtifact.cs`：C# 侧**唯一**平台表（RID → 适配器名 / shim 名 / 包名 / 是否受支持）。
- `NetCoreDbgLocator`：
  - **ASCII 镜像只在 Windows 生效**（窄字符解析是 Windows API 行为，Unix 上属白复制 ~9 MB）；
  - Unix 自动补执行位，失败抛 `AdapterNotExecutable` 与可操作提示；
  - 新增候选：`debugger/netcoredbg` 扩展路径、`/opt/homebrew/bin`、`~/.dotnet/tools`。
- `DebugMessages`：缺失文案与握手失败提示改为**按平台属性**，Unix 的排查方向是「执行位 / 架构 / shim 版本」。

### 4.4 打包与发布

- `scripts/package-arc.ps1`：
  - 所有 RID 都要求包内带适配器（`osx-x64` 除外）；
  - Unix 产物改为 **`.tar.gz`**，`New-PortableTarGz` 按白名单写入 0755，`Test-UnixArchiveModes` **读回归档**校验执行位（zip 无法表达权限，交叉打包时源文件也没有模式）；
  - 体积上限按平台：框架依赖 Windows 100 MB/170 文件、Unix 110 MB/180 文件；自包含 Windows 210/400、Unix 225/420；
  - 只有 `$canRunHere`（宿主 RID == 目标 RID）才跑功能冒烟，交叉构建如实标 `static-only`。
- `scripts/release.ps1`：
  - 非 win RID 自动跳过 WPF（显式 `-App wpf` 直接报错）；
  - `smokeChecked=false` 判为**不可发布**，失败文案点明「请在目标平台发布」；
  - 摘要页新增平台与门禁说明。

### 4.5 文档

`README.md`、`docs/LINQCode-调试器部署与故障排查.md`、`docs/LINQCode-发布与运维手册.md`、
`docs/LINQCode-四个子系统深挖.md`、`docs/LINQCode开发架构文档.md`、`docs/LINQCode-依赖与许可证台账.md`、
`third-party/netcoredbg/README.md` 已同步；台账登记四平台产物的 MIT 许可与版本锁定。

## 5. 兼容性与破坏性变更（需要团队知悉）

| 项 | 影响 | 处理 |
|---|---|---|
| `third-party/netcoredbg` 布局变为 `<rid>/` | 未重跑脚本的机器仍是扁平布局，Windows 构建不受影响；**非 Windows 构建机会因找不到适配器而告警** | 每台构建机执行一次 `pwsh scripts/fetch-netcoredbg.ps1 -Runtime all` |
| Unix 便携包格式 `.zip` → `.tar.gz` | 下载链接与解压脚本需要改；`tar` 才能保留执行位 | 发布页/脚本中涉及 `-linux-x64.zip`、`-osx-*.zip` 的引用统一改为 `.tar.gz` |
| 交叉发布不再判「通过」 | 在 Windows 上打 Linux 包时 `release.ps1` 整体失败（静态门禁全绿也失败） | 这是**设计行为**：冒烟必须在目标平台跑。CI 需按平台分配 job |
| 体积上限按平台分化 | Unix 包上限比 Windows 宽 10 MB / 10 文件（含适配器与原生库差异） | 若 CI 曾显式传 `-MaxMegabytes 90`，需按平台传值 |

## 6. 验证结果（win-x64 宿主实测）

| 项 | 结果 |
|---|---|
| 构建 | Debug 0 警告 0 错误 |
| 测试 | **1688 通过 / 0 失败 / 14 工程**（新增 5 条平台相关 + 同日追加 11 条，见第 11 节） |
| Arc 离屏门禁 `--shot` | exit 0、末行 `done`、**51 产物**（50 PNG + 1 SVG） |
| 真机调试集成 | `LINQCODE_DEBUGGER_INTEGRATION=1` → **3/3 通过** |
| 打包 win-x64 | 96.79 MB / 163 文件，冒烟 `原生 > 0` + 更新清单验签通过 |
| 打包 linux-x64 | **90.7 MB / 160 文件**，`tar.gz` 执行位门禁绿 |
| 打包 osx-arm64 | **96.49 MB / 161 文件**，同口径 |
| WPF 打包 | 51.64 MB / 120 文件，与改动前基线一致（仅 Windows 链路，未被波及） |
| 交叉 release linux-x64 | 按设计失败：`functional smoke never ran (built on win-x64 for linux-x64)` |

## 7. 过程中修复的三个真实缺陷（值得记住）

1. **MSBuild `Remove` 是字符串匹配**：`$(OutDir)` 自带结尾 `\`，而 Unix 的 `Directory.GetDirectories` 返回 `/` → 拼接路径的 `Remove` 静默失效，紧接着 `RemoveDir` 把本该保留的 `runtimes/win` 一起删掉（界面能起，SqlClient 缺实现）。改为按 `%(Filename)` 逐项删除，并按 Build / Publish 拆成两个 target。
2. **`[PSTypeName]'System.Formats.Tar.TarWriter'.Type` 在 pwsh 7.6 恒返回 null**（只查已加载程序集），而 `$null = [System.Formats.Tar.TarWriter]` 才会按需加载 → 探测只能用类型字面量 + try/catch。连带发现 .NET 10 的 `TarReader` 只剩 `(Stream, bool)` 两参重载。
3. **旧扁平布局用 `**/*` 会把四个平台的子目录一起塞进包** → 兼容分支改为只取根级文件（实测 8 文件、无子目录）。

## 8. 已知限制 / 后续

- **linux-arm64 二进制已下载但未在 ARM 机器上实测**；正式发布前需在目标机跑一次 `pwsh scripts/release.ps1 -App arc -Runtime linux-arm64`。
- **osx-x64（Intel Mac）没有上游构建**，调试功能在该平台如实不可用，其余功能正常。
- **WPF 前端仍仅 Windows**；跨平台由 Arc 承担。
- Linux/macOS 的「正式发布」必须在对应平台执行，否则冒烟不会跑、`release.ps1` 会判不可发布。
- 平台表有三份副本（`fetch-netcoredbg.ps1` 的下载表含哈希、`NetCoreDbgArtifact.cs`、`README` 表格），新增平台需三处同改。

## 9. 团队待办

| 角色 | 动作 |
|---|---|
| 每位开发者 | 拉代码后跑一次 `pwsh scripts/fetch-netcoredbg.ps1 -Runtime all`（至少 `auto`） |
| CI 维护者 | 按 RID 拆分 job：win-x64 跑完整体检；linux/osx 在各自 runner 上执行 `release.ps1`，否则会「静态全绿但整体失败」 |
| 发布负责人 | 更新下载页链接（Unix 为 `.tar.gz`）；发布说明注明 osx-x64 无调试器 |
| 文档维护 | 引用 `LinqCode.Arc-<ver>-linux-x64.zip` 的旧链接全部替换 |

## 10. 回滚方式

源码级回滚：`git checkout -- Directory.Build.targets scripts/ README.md docs/ src/ tests/ third-party/netcoredbg/`
并删除新增的 `src/LinqCode.Abstractions/Debugging/NetCoreDbgArtifact.cs`；
本地二进制侧把 `third-party/netcoredbg/<rid>/*` 移回 `third-party/netcoredbg/` 根目录即可恢复旧扁平布局。
回滚后 Linux/macOS 调试功能回到「不可用」，其余功能不受影响。

## 11. 追加优化（同日，第二轮）

第一轮解决的是「能不能拿到正确二进制」，这一轮解决「拿到错的二进制时能不能说清」。

### 11.1 启动前读文件头核对平台与架构

新增 `src/LinqCode.Debugger/Dap/AdapterBinaryProbe.cs`，`ResolveRunnable` 在返回路径前调用：

| 判定 | 行为 |
|---|---|
| PE / ELF / Mach-O 与本机系统不符 | 抛 `AdapterWrongPlatform`，点名「文件是哪个平台、当前是哪个平台、该下哪个包」 |
| 同平台但架构不符（arm64 ↔ x64） | 抛 `AdapterArchitectureMismatch`，给出两边架构与包名 |
| macOS arm64 上的 x64、Windows x64 上的 x86 | 放行（Rosetta 2 / WOW64 可翻译，反向不行） |
| 认不出（空文件、shell 包装脚本、自建适配器） | 放行——只做「能确定是错的」判定，误判代价更大 |

改动前这类错误只表现为 `Exec format error` / `%1 不是有效的 Win32 应用程序`，再被包成一句
「无法启动 netcoredbg 调试适配器」，用户无法区分「包下错了」和「环境有问题」。

### 11.2 未知 RID 的文件名按 RID 前缀推断

`NetCoreDbgArtifact.For()` 的兜底分支原先按**宿主 OS** 猜文件名：在 Windows 构建机上问
`linux-musl-x64` 会回答 `netcoredbg.exe` / `dbgshim.dll`，等于用 Windows 的文件名去指导 Alpine 用户。
改为按 RID 前缀（`win*` → PE，`osx*`/`maccatalyst*` → dylib，其余 → `.so`）——
判定依据必须来自被描述的对象，而不是描述者所在的环境。

### 11.3 平台表漂移门禁

新增 `NetCoreDbgPlatformTableTests`：直接解析 `scripts/fetch-netcoredbg.ps1` 的下载表，
逐 RID 断言 `Asset / Kind / Adapter / Shim` 与 `NetCoreDbgArtifact` 完全一致，并断言 `osx-x64`
两张表里都没有。此前这张表有三份副本（脚本含哈希、C# 表、README 表格），漂移只能等到用户
启动调试才暴露。

### 11.4 顺带修正

`SearchPaths()` 去重改用与文件系统一致的口径（Windows 忽略大小写，Unix 区分），
避免 Linux 上 `/opt/X` 与 `/opt/x` 被误合并。

### 11.5 第二轮门禁

| 项 | 结果 |
|---|---|
| 构建 | 0 警告 0 错误 |
| 测试 | **1688 通过 / 0 失败**（+11：文件头识别 5 条、错平台/错架构/认不出 4 条（含解析链 1 条）、平台表漂移 2 条） |
| `--shot` | exit 0、末行 `done`、51 产物 |
| 真机调试集成 | `LINQCODE_DEBUGGER_INTEGRATION=1` → **3/3 通过**（证实探测不误杀真实 PE x64 适配器） |

## 12. 第三轮：把「只能在本地验」变成每次提交都验

新增 `.github/workflows/ci.yml`：

| 任务 | 平台 | 覆盖 |
|---|---|---|
| 构建 + 全量测试 | `windows-latest` | 整套解决方案（含 WPF / Arc 界面测试），1694 例 |
| 构建 + 测试 + 打包 | `ubuntu-latest`（linux-x64） / `macos-15`（osx-arm64） | 8 个跨平台测试工程（1130 例）+ Arc 打包静态门禁 |

设计取舍：

- **只跑跨平台子集**：WPF 工程（`LinqCode.App` / `LinqCode.UI` 及其测试）与非 Windows 的界面测试跑不起来，
  逐个工程跑 Core / Runtime / Debugger / AI / PluginHost / Modularity / Extensibility / Diagnostics，
  这八个的依赖闭包全是 `net10.0`，不触 WPF。
- **不跑 `--smoke` / `--shot`**：都要图形会话。非 Windows 打包用 `-SkipSmoke`，静态门禁（体积、文件数、
  必需文件、包内适配器、`tar.gz` 的 0755）仍然全跑；发布侧 `smokeChecked=false` 判不可发布，底线没被绕过。
- **`--ignore-failed-sources`**：`NuGet.config` 里 `nuget.azure.cn` 排在前面，托管 runner 访问可能超时，
  让还原退回 nuget.org，而不是整条流水线红。
- **SDK 固定 10.0.404**：`global.json` 是 `10.0.403` + `latestPatch`，只认 10.0.4xx 特征带。
- **`-SkipSmoke` 的报告不再冒认门禁**：此前静态包的报告照样打印 `smoke native > 0`、结尾照样说
  「size and function gates are green」，等于一条没执行的门禁在报告里声称自己过了。现在分别输出
  `static-only (smoke skipped)` 与 `PASSED: static gates are green (... not a release-ready package)`。

本地已验证的部分：Release 全量构建 0 警告 0 错误、`dotnet restore --ignore-failed-sources` 可接受、
逐工程 `dotnet test` 的 trx 参数形态可用。**首次 Linux/macOS 运行预计会暴露真实的平台假设**
（路径分隔符、临时目录、进程启动），这正是这个流水线存在的意义，出现红灯属于预期内的第一轮结果。

## 13. 首次实跑：跑到全绿为止，抓出 9 个真实问题

预期「第一轮会红」是保守了——实际红了六轮才全绿。问题分三层，其中**一半是产品缺陷，不是测试问题**。

| # | 现象 | 根因 | 层 |
|---|---|---|---|
| 1 | macOS job 0 秒 `cancelled`，无任何 step | `macos-14` 镜像已于 2026-11-02 退役；annotation 是 `configuration 'macos-14-arm64-us-default' is not supported` | CI 平台 |
| 2 | Windows `PluginHost.Tests` 55/122 红 | 测试写死 `artifacts/bin/**debug**`，CI 用 Release | 测试 |
| 3 | Linux `Diagnostics` 1/29 红 | 测试用 `TrimEnd('\\')` 去尾分隔符，Linux 是 `/` | 测试 |
| 4 | Windows `AtomicFile` 并发替换抛 `UnauthorizedAccessException`（624 ms = 10 次退避跑满） | `WriteAllTextAsync` 没取同步版已有的桶锁；8 个写者同进程抢同一个 `Move` | **产品** |
| 5 | Linux `ComposeExpandsGacFullNameToProbedFile` 红 | 测试写死 `C:\...`，`Path.GetFileNameWithoutExtension` 在 Linux 不认反斜杠 | 测试 |
| 6 | macOS `PluginHost.Tests` 10 例在 0.8 s 内全红 | 管道名 47 字符 → `$TMPDIR/CoreFxPipe_<name>` 超 `sun_path` 的 104 字节；Linux 的 `/tmp` 只 64、macOS 的 `/var/folders/...` 到 106 | **产品** |
| 7 | Linux `SqliteTakesFileNameWithoutExtension` 红 | `ConnectionNaming` 依赖 `Path.GetFileNameWithoutExtension`，连接串里的外来分隔符切不出文件名 | **产品** |
| 8 | Linux `RecentFilesDeduplicateByPath` 返回空集合 | `AddRecentFile` 把「不在盘上但大小写等价」的写法插到最前，`Prune` 的 `File.Exists` 随后把它丢掉 | **产品** |
| 9 | macOS `McpStdioEndToEnd` 5 例，工具列表为空（0.04 s，不是超时） | stdio 子进程不继承环境变量，SDK 白名单里没有 `DOTNET_ROOT`；macOS 的 apphost 只找 `/usr/local/share/dotnet` → `exit 131 / missing_runtime` | **产品** |

另有 3 例 `NetCoreDbgLocatorTests` 在 Linux 首跑红，属「镜像只在 Windows 做」这个前提没写进测试——
把平台决定抽成 `RequiresRelocation` 后按平台断言，三个用例在两边各自都有意义（不靠跳过）。

调试方法上最值得留下的两条：

- **`steps[].conclusion` 看不出原因时读 check-run annotations**。平台级拒绝（镜像退役、配额）
  只写在那里，日志里一个字都没有。
- **让断言自带诊断**。第 9 条前半程只知道「工具列表为空」，把 `GetStatusAsync` 的状态与 error
  打进断言后，一次就拿到了 `exit code: 131` 和 stderr 尾巴——否则只能继续猜。

最终结果（run `46426830114`，commit `90780e4fba`）：

| 平台 | 工程 | 用例 | 结果 |
|---|---|---|---|
| `windows-latest` | 14 | 1694 | 全绿（含 WPF / Arc 界面测试） |
| `ubuntu-latest`（linux-x64） | 8 | 1130 | 全绿 + 打包静态门禁 |
| `macos-15`（osx-arm64） | 8 | 1130 | 全绿 + 打包静态门禁 |
