# ADR-0010 共享内核原语下沉 LinqCode.Abstractions

> 状态：已接受 · 影响阶段：P2 / P3 / P4（内核与插件宿主） · 日期：2026-11-15
> 相关代码：`src/LinqCode.Abstractions/Modules/{ModuleGraph,ModuleHealth,ModuleStateStore,ContributionRegistry}.cs`、
> `src/LinqCode.PluginHost/PluginHost.cs`、`src/LinqCode.Modularity/ModuleServiceCollectionExtensions.cs`
> 相关文档：`LINQCode-内核组合插件优化方案.md` §9.2、`LINQCode-内核组合插件优化-进度审计.md` §5.4

## 背景

方案 §9.2 要求"插件侧的通用能力泛化进内核后删除原实现"，涉及三对重复：

| 插件侧（原） | 内核侧（原） | 重复内容 |
|---|---|---|
| `PluginDependencyGraph` | `ModuleGraph` | 拓扑排序 + 循环检测 |
| `PluginHealthMonitor` | `ModuleHealth` | 滑动窗口失败计数 |
| `PluginStateStore` | `ModuleStateStore` | 禁用集合的 JSON 持久化 |

但直接让插件宿主改用内核实现是不行的：

```
tests/LinqCode.Architecture.Tests/ArchitectureTests.cs
  PluginHostDoesNotReferenceUiRuntimeOrHost()
    Assert.DoesNotContain("LinqCode.Modularity", references);
```

这条护栏是有意设的（插件宿主不该耦合内核的生命周期编排）。于是要收编，必须先回答：
**这些原语应该放在哪一层？**

## 决策

把**与具体宿主无关、只依赖 BCL** 的原语下沉到 `LinqCode.Abstractions.Modules`，内核与插件宿主各持一份引用：

| 类型 | 依赖 | 放置理由 |
|---|---|---|
| `ModuleGraph` | 纯算法 | 无 IO、无状态 |
| `ModuleHealth`（`IModuleHealth` 的默认实现） | 纯计数 + 注入时钟 | 无 IO、可注入时钟做确定性测试 |
| `ModuleStateStore` | `System.Text.Json` + 文件 | 只有一个 JSON 文件读写；两层的状态文件格式本来就同源（`plugin-state.json` / `modules-state.json`），构造参数保留文件名以便继续读旧格式 |
| `ContributionRegistry`（`IContributionRegistry` 的默认实现） | 纯内存 | 契约本来就在 Abstractions，默认实现跟着契约走，避免"有契约没人用" |

配套取舍：

1. **插件版本范围校验留在插件层**。内核不理解插件版本语义，`ModuleGraph` 只做排序与循环检测；
   版本失败的下游传播由插件宿主补（见 `PluginHost.BuildDependencyPlan`），错误码仍映射回 `PLG012`。
2. **不为这四份代码新建工程**。`LinqCode.Kernel` 之类的新项目会牵动解决方案、锁文件与全部架构测试，
   收益不抵成本；`LinqCode.Abstractions` 已经含有 IO 代码（`RuntimeInventory` 目录探测），不是纯接口程序集。

## 备选方案

| 方案 | 否决理由 |
|---|---|
| 让 `LinqCode.PluginHost` 引用 `LinqCode.Modularity` | 违反现有架构护栏；插件宿主会被内核的编排/租约耦合 |
| 新建 `LinqCode.Kernel` 工程 | 牵动 sln、锁文件、全部架构测试路径，只为放四个文件 |
| 保留两份实现，靠代码评审防漂移 | 正是本次审计发现的问题（两份拓扑算法已经开始分叉） |
| 把实现留在 `LinqCode.Modularity`，插件侧只留接口 | 插件宿主拿不到实现，等于没收敛 |

## 后果

**正面**

- 三对重复消失，拓扑排序/熔断/状态持久化只有一处实现。
- `IContributionRegistry` 从"零消费者"变成内核与插件共用的唯一命令来源。
- 插件宿主的依赖面没有扩大（仍是 `Abstractions` + `Extensibility` + `Protocol`），架构测试保持绿。

**负面**

- `LinqCode.Abstractions` 不再是"纯契约"程序集：多了一份文件状态存储实现。已在类型注释里写明理由。
- 内核的 `ModuleHealth` 构造签名从 `(ModuleOptions)` 改成 `(TimeSpan, int)`，DI 注册改为工厂；
  这是对内核内部 API 的破坏性改动，测试同步更新。

## 验证

- `PluginHostTests` 78 条（含 `MissingDependencyIsPlg012`、`DependencyOrderLoadsBaseFirst`、
  `CommandFailuresCarryPluginIdAndCircuitBreak`、`DisablePersistsUntilExplicitlyEnabled`）在删除三份实现后全绿。
- `LinqCode.Architecture.Tests` 14 条全绿（含 `PluginHostDoesNotReferenceUiRuntimeOrHost`）。
- `ContributionRegistryTests` 6 条覆盖原子替换与冲突拒绝。
