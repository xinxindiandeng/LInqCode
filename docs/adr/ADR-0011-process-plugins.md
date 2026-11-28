# ADR-0011 进程插件：独立进程 + 命名管道，只贡献命令

- 状态：已采纳（2026-11-15）
- 关联：[插件规范](../LINQCode-插件规范.md) §4.5、[内核组合插件优化方案](../LINQCode-内核组合插件优化方案.md) §6、P4
- 关联 ADR：[ADR-0010 共享内核原语](ADR-0010-shared-kernel-primitives.md)

## 背景

在 P4 之前，`PluginManifest.Validate` 对 `kind != "assembly"` 直接抛 `PLG002`，
`ProcessPluginSession` / `IPluginRpc` / `tests/TestProcessPlugin` 这条链路虽然存在，
但**没有任何宿主入口**：既没有清单放行，也没有把进程会话接进 `PluginHost` 的命令注册表。
后果是 P4 计划里的"进程插件"这一半完全没兑现，`LinqCode.PluginHost` 只有进程内 ALC 一条路径。

进程插件要解决的问题很具体：需要强隔离或依赖冲突无法调和时（自带另一套 Newtonsoft、
自带原生库、作者希望崩溃不波及宿主），进程内 ALC 帮不上忙，只有独立进程能兜。

## 决策

1. **`kind` 增加 `process`**，与 `assembly` 并列；`process` 必须 `manifestVersion: 2`。
2. **入口用 `entryExecutable` 而非 `entryAssembly`**。两套入口字段互斥：
   `process` 声明 `entryAssembly`/`entryType` 直接 `PLG002`（不静默忽略，避免作者误以为会被加载）。
3. **v1 只允许 `commands` 贡献**。驱动/渲染器/语言需要把宿主对象（`DataContextDriver`、
   `IResultRenderer` 回调）跨进程序列化，成本远超收益；声明其它能力按 `PLG008` 拒绝。
4. **必须声明 `process` 权限**，按 `PLG009` 拒绝缺声明者；权限征询走既有 `PluginPermissionBroker`
   （与进程内插件同一入口，用户只被问一次）。
5. **信任边界按"插件目录"划**：插件目录内的入口可执行文件自动加入启动白名单，
   因为宿主本来就从这个目录加载程序集并在进程内执行其代码，跑该目录里的 exe 不构成新的信任扩张。
   插件**额外**调起的进程（`cmd.exe`、外部工具）仍必须显式登记在 `PluginHostOptions.ProcessWhitelist`。
6. **命令集必须与清单一致**（顺序无关），不一致按 `PLG019` 拒绝整插件——菜单由清单投影，
   多一条会点到不存在的命令，少一条会让已声明的菜单项永远失败。
7. **崩溃隔离语义**：进程崩溃时命令抛 `PLG023` 并附 `exitCode` + stderr 摘要；会话标记为不可用，
   插件状态由命令失败计数驱动（与进程内插件共用同一熔断器）。超时抛 `PLG022` 且**不杀进程**，
   下一次命令仍复用同一会话（`tests/LinqCode.PluginHost.Tests/ProcessPluginTests.CommandTimeoutIsPlg022AndProcessStaysUsable`）。
8. **懒激活复用同一套状态机**：`process` 插件同样以 `Registered` 出现在菜单里，
   首次点命令才启动子进程（`LazyProcessPluginStaysRegisteredUntilFirstClick`）。

## 备选方案

| 方案 | 否决理由 |
|---|---|
| 用 `kind: "wasi"` / 沙箱字节码 | 无成熟的 .NET WASI 工具链；作者要重写代码，收益不明 |
| 让进程插件也支持驱动 | 需要跨进程序列化委托与 `DataContext`，等于自造一套 OOP-over-RPC |
| 不区分 `kind`，看扩展名自动判断入口 | 清单是唯一契约；按扩展名猜测会让"该用哪种隔离"变成隐式行为 |
| 目录内 exe 也要求显式白名单 | 让插件安装必须改宿主配置；而目录内代码本来就在同信任域 |

## 后果

- 正面：P4 的"进程插件"从 0 到可用；插件作者有一条明确的强隔离路径；
  崩溃/超时/协议不符各有独立错误码（`PLG020`–`PLG024`），诊断面板能直接分流。
- 负面：宿主多了一个需要管的子进程生命周期（停止时机、僵尸进程、stderr 缓冲）；
  进程插件无法使用 `IPluginContext`（文件/HTTP/剪贴板端口），只能自己做。
- 未覆盖：进程插件的**卸载后弱引用探针**无意义（没有 ALC）；
  进程插件不参与 `SharedContractPolicy` 的共享契约校验（不共享程序集）。

## 证据

- 实现：`src/LinqCode.PluginHost/Loading/ProcessPluginLoader.cs`（清单 → 会话 → 注册表 → 命令委托）、
  `PluginManifest.ValidateProcessEntry`、`PluginDiscovery.Inspect` 的入口解析分支、
  `PluginHost.LoadHandleAsync` 按 `Kind` 分派。
- 测试：`ProcessPluginTests` 8 条（握手/懒激活/`PLG019`/权限拒绝/命令失败/超时/崩溃双来源报告/卸载停进程）、
  `ManifestProcessKindTests` 14 条（含样例清单必须通过校验）。
- 样例：`samples/plugins/Sample.ProcessCommand`。
