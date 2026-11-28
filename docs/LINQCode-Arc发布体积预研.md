# Arc 发布体积预研：AOT / 裁剪 / 单文件 / 框架依赖

> 版本：v1.0（2026-11-16）
> 目标：在不影响功能的前提下把 Arc 的发布体积降到可接受范围。
> 所有数字均为本机实测（Release / win-x64 / .NET SDK 10.0.403），命令见 §7。
> 与既有决策的关系见 [发布与运维手册](LINQCode-发布与运维手册.md) §1（该手册 v1 明确「不用单文件」）。

---

## 1. 结论

**先说结论：体积问题不是「没开 AOT」，而是三条工程缺口叠加。**

| 序号 | 发现 | 单项体积 | 性质 |
|---|---|---|---|
| 1 | SkiaSharp / HarfBuzzSharp 自带原生 `.pdb` 全量进包 | **100.8 MB** | 零收益纯浪费，✅ 已修 |
| 2 | 检查宿主 `LinqCode.Host` 的 `runtimes\` 目录整份复制进 Arc 发布目录 | **39 MB** | 与 Arc 已平铺的原生库完全重复，✅ 已修 |
| 3 | 检查宿主只复制到 `OutDir`、从不进 `PublishDir` | 0（功能缺失） | 发布版原生反汇编栏**必然空白**，✅ 已修 |

修完 Arc 的框架依赖包从 **187 MB / 166 文件 → 87 MB / 153 文件**，功能反而从「原生栏空白」变成「原生 479 条可读」。
（后来又加了随包分发的更新公钥，当前基线是 **85.93 MB / 154 文件**。）

**关于「800 MB」**：它不是任何一个发布包的体积。单次发布实测 187～264 MB（取决于是否自包含、是否带 PDB）；
反复发布到同一 `out\` 目录会累积（本次预研 13 次发布留下 **1926 MB**）。审计时按「单次净包 + 目录累积」两个口径分开看。

**AOT 与裁剪的真实结论**：

- ❌ **NativeAOT 对本产品不可行**，不是工具链问题而是产品本质冲突：Arc 要运行期用 Roslyn 编译用户代码、
  用 `Reflection.Emit` 生成序列化器、用 `AssemblyLoadContext.LoadFromAssemblyPath` 加载刚编译出的程序集。
  这三件事在 AOT 下没有替代方案（详见 §5）。
- ⚠️ **裁剪（Trim）收益/风险不划算**：`TrimMode=partial` 只从 163 MB 降到约 104 MB，代价是 178 条 IL 警告，
  其中 136 条 `IL2026`（`RequiresUnreferencedCode`）落在 Roslyn、EF Core、Avalonia 与自家 JSON 序列化上。
- ❌ **单文件会直接打断核心功能**：实测单文件包能启动，但查询**编译失败**（`CS8021 找不到 RuntimeMetadataVersion`、
  `CS0518 预定义类型 System.Object 未定义`），因为 Roslyn 拿不到引用程序集的物理路径。
- ✅ **自包含散装形态已可用**（曾经起不来）：缺 `deps.json` 与宿主未跟随 RID 两个原因都已修，
  实测 164.43 MB / 343 文件、冒烟原生 479 条。见 §5.3。

**推荐路线（按投入产出排序）**：

| 路线 | 体积 | 功能风险 | 状态 |
|---|---|---|---|
| ① 框架依赖 + 发布净化（§3） | **85.93 MB / 154 文件** | 无（冒烟逐项通过） | ✅ 已落地 |
| ② 发布门禁脚本（§6.2） | 防回归 | 无 | ✅ 已落地（`scripts/package-arc.ps1`） |
| ③ 依赖裁剪：TextMateSharp / av_libglesv2（§6.1） | −11 MB | **会掉功能** | ❌ 已验证不可裁 |
| ④ 自包含离线包（§5.3） | **164.43 MB / 343 文件** | 无（原生 479 条） | ✅ 已落地（`-SelfContained`） |
| ④ 裁剪 Trim | −60 MB | 高（178 警告） | ❌ 不建议 |
| ⑤ 单文件 | 66.5 MB 单 exe | **致命**（编译失效） | ❌ 不可行 |
| ⑥ NativeAOT | 未测得 | **致命**（架构冲突） | ❌ 不可行 |

> **结论**：体积这条线到此收敛 —— 85.93 MB 已是「框架依赖 + 不损功能」的稳态值。
> 再往下压只能动架构（AOT 要求把查询执行搬出进程）或动功能（裁 UI 栈），两者都不划算。

---

## 2. 体积真相：钱花在哪

### 2.1 单次发布实测矩阵

| 形态 | 体积 | 文件数 | 可启动 | 核心功能 |
|---|---|---|---|---|
| 框架依赖 · 散装 · 含 PDB（修复前） | 187 MB | 166 | ✅ | ⚠️ 原生反汇编栏空白 |
| 框架依赖 · 散装 · 净化（**当前基线**） | **85.93 MB** | 154 | ✅ | ✅ 原生 479 条 |
| 自包含 · 散装 · 含 PDB | 264 MB | 353 | ❌ 缺 deps.json | — |
| 自包含 · 散装（补 deps.json + 宿主跟随 RID，**当前可用**） | 164.43 MB | 343 | ✅ | ✅ 原生 479 条（§5.3） |
| 自包含 · 单文件 · 压缩 | 66.5 MB exe + 81 dll = 102 MB | 94 | ✅ | ❌ 查询编译失败 |
| 自包含 · Trim partial | 204 MB（含 100 MB PDB） | 248 | 未验证 | 178 条 IL 警告 |
| 自包含 · NativeAOT | 未产出 | — | ❌ 链接失败 | — |

### 2.2 PDB：最大的单项浪费

| 文件 | 体积 |
|---|---|
| `libSkiaSharp.pdb` | 80.1 MB |
| `libHarfBuzzSharp.pdb` | 19.9 MB |
| 其余 15 个 | 0.8 MB |
| **合计** | **100.8 MB** |

它们由 SkiaSharp / HarfBuzzSharp 的 NuGet 原生资产直接带出，`DebugType=None` 与
`CopyOutputSymbolsToPublishDirectory=false` **都管不到**（这两项只管托管符号）。
`LinqCode.App` 早就有 `TrimPublishPayload` 兜底，Arc 一直没有，于是这 100 MB 原样进了用户包。

### 2.3 修复后 87 MB 的构成（前 10）

| 程序集 | 体积 | 能否去掉 |
|---|---|---|
| `libSkiaSharp.dll` | 11.1 MB | ❌ Avalonia 渲染底座 |
| `TKCode.Arc.dll` | 6.5 MB | ❌ 控件库 |
| `TextMateSharp.Grammars.dll` | 6.4 MB | ⏳ 待验证（代码里未直接引用，可能是 TKCode.Arc 传递依赖） |
| `Microsoft.CodeAnalysis.CSharp.dll` | 6.4 MB | ❌ 运行期编译 |
| `av_libglesv2.dll` | 5.1 MB | ⏳ 待验证（ANGLE，可试 `UseSkia` 软件路径） |
| `Microsoft.CodeAnalysis.Workspaces.dll` | 4.0 MB | ⚠️ 可评估（文档/项目模型，未被执行管线直接需要） |
| `Microsoft.CodeAnalysis.dll` | 2.9 MB | ❌ |
| `Microsoft.EntityFrameworkCore.dll` + `.Relational` | 4.8 MB | ⏳ 可做「驱动即插件」（架构已支持，工作量大） |
| `ICSharpCode.Decompiler.dll` | 2.4 MB | ❌ 检查页 |
| `Avalonia.Base.dll` | 2.3 MB | ❌ |

**与 WPF 版（44 MB）差 43 MB 的结构性原因**：Arc 的 UI 栈是 Skia(11.1) + Avalonia(≈10) + TKCode.Arc(6.5)
\+ TextMateSharp(6.4) + ANGLE(5.1) + HarfBuzz(1.7) ≈ 41 MB，而 WPF 用的是系统自带的 WPF 与 DirectWrite。
**这个差额是架构选择的价格，不是缺陷**，除非改用系统渲染栈（不可行）。

---

## 3. 已落地的修复（`src/LinqCode.Arc/LinqCode.Arc.csproj`）

### 3.1 发布净化 `TrimArcPublishPayload`

```xml
<Target Name="TrimArcPublishPayload" AfterTargets="Publish">
  <ItemGroup>
    <_ArcPublishSymbols Include="$(PublishDir)**\*.pdb" />
    <_ArcPublishDocs Include="$(PublishDir)**\*.xml" />
  </ItemGroup>
  <Delete Files="@(_ArcPublishSymbols);@(_ArcPublishDocs)" />
</Target>
```

口径与 `LinqCode.App` 的 `TrimPublishPayload` 对齐：用户包不带符号，符号单独产出。

### 3.2 构建输出也清原生符号 `TrimArcOutputNativeSymbols`

`bin\` 里同样躺着 100 MB 原生 PDB（Debug + Release 各一份）。默认删除，
`-p:ArcKeepNativeSymbols=true` 可保留用于排查原生栈；托管 `*.pdb` 不动（调试要用）。

### 3.3 检查宿主：修 restore 失败 + 补发布 + 去重复

原 `CopyInspectionHost` 有两个问题：

1. 没写 `RemoveProperties`，Arc 的 `-r win-x64` 会传给宿主 → 一次性 publish 报
   `NETSDK1047 资产文件没有 net10.0/win-x64 目标`（必须先单独 restore 宿主）。
2. 只挂在 `AfterTargets="Build"` 且目标是 `$(OutDir)`。文件落在磁盘上但不进 publish 文件清单 →
   **发布版永远缺 `LinqCode.Host.exe`**，原生反汇编栏报「找不到检查宿主」并整栏空白（发布态冒烟实测）。

修复：加 `RemoveProperties="RuntimeIdentifier;SelfContained;PublishDir;PublishReadyToRun;PublishSingleFile"`，
新增 `CopyInspectionHostToPublish`（`AfterTargets="Publish"`），并排除宿主自己的 `runtimes\`（39 MB 重复）。

**验证对比**（`out\fd` → `out\fd3`）：

| 指标 | 修复前 | 修复后 |
|---|---|---|
| 体积 / 文件数 | 187 MB / 166 | **87 MB / 153** |
| PDB 文件数 | 17（100.8 MB） | 0 |
| `LinqCode.Host.exe` | 缺失 | 存在 |
| 冒烟 · 原生反汇编 | 「找不到检查宿主」0 条 | **479 条** |

### 3.4 自包含形态补回 `deps.json`（`Directory.Build.targets`）

```xml
<PropertyGroup Condition="'$(IsTestProject)' != 'true' and '$(SelfContained)' != 'true'">
  <GenerateDependencyFile>false</GenerateDependencyFile>
  <GeneratePublishDependencyFile>false</GeneratePublishDependencyFile>
</PropertyGroup>

<Target Name="RemoveDependencyManifests" AfterTargets="Build;Publish"
        Condition="'$(IsTestProject)' != 'true' and '$(SelfContained)' != 'true'">
```

框架依赖要继续「不带 deps.json」（靠平铺原生库 + 程序根目录探测跑通），
自包含则必须有 —— 否则 apphost 不知道运行时随包自带，整包起不来（见 §5.3）。
两边的诉求正好相反，所以条件必须写在这里，而不是各自项目里。

---

## 4. 方案评估：裁剪（Trim）

`dotnet publish -p:PublishTrimmed=true -p:TrimMode=partial` 实测：204 MB / 248 文件 / **178 条 IL 警告**。

| 警告 | 条数 | 来源 |
|---|---|---|
| `IL2026` | 136 | Roslyn、EF Core、Avalonia、StreamJsonRpc、`System.Text.Json` 反射序列化 |
| `IL2104` | 22 | 程序集级汇总 |
| `IL2075` | 14 | `QueryExecutor` 的 `GetMethod`/`GetProperty` 按名反射 |
| 其余 | 6 | `IL2067/2070/2072` 参数标注缺失 |

`TrimMode=partial` 只裁「明确声明可裁」的程序集，所以收益只有 60 MB，而 Roslyn / EF Core / Avalonia
仍在包内，且它们的反射路径在裁剪后**不保证可达**。

**判定：不做。** 若坚持要做，前置条件是：Roslyn 全家 `TrimmerRootAssembly`、EF Core 预编译模型、
`System.Text.Json` 全部改 source generator（8 处）、Avalonia 去掉 `Binding(string)` 反射绑定
（`Dialogs/TableDataWindow.axaml.cs:124`）。做完这些，收益仍是「少 60 MB」——

`<TrimmerRootAssembly>` 保住的程序集不会被裁，所以真正能裁的是 .NET 运行时自身的部分。

---

## 5. 不可行项的技术根因

### 5.1 NativeAOT：与「运行期编译」本质冲突

`-p:PublishAot=true` 实测：**编译期通过**（日志出现 `Generating native code`），
链接期 `LNK1181 无法打开输入文件 advapi32.lib`（本机缺 Windows SDK，非项目问题）。
但功能层面已经能从编译期警告读到结论：

| 位置 | 依赖 | AOT 下的后果 |
|---|---|---|
| `LinqCode.Runtime/Execution/QueryExecutor.cs:80,224` | `AssemblyLoadContext.LoadFromAssemblyPath` | 无法加载运行期生成的程序集 → **查询无法执行** |
| `LinqCode.Runtime/Execution/QueryExecutor.cs:154-174` | `Assembly.GetType` / `GetMethod` / `GetProperty`（按名） | 裁剪+AOT 下类型不可见 |
| `LinqCode.Runtime/Execution/ProcessQuerySession.cs:81` | `StreamJsonRpc.JsonRpc.Attach<T>()` | `RequiresDynamicCode`，AOT 直接不支持 |
| `LinqCode.Runtime/QueryFiles/*.cs`、`Arc.Services/Settings`、`Arc.Services/Documents` | `JsonSerializer` 反射重载 | 需改 source generator（8 处） |
| `LinqCode.Arc/Dialogs/TableDataWindow.axaml.cs:124` | `new Binding(string)` | Avalonia 反射绑定需要动态代码 |

**最根本的一条**：Roslyn 自己就是用 `Reflection.Emit` 产出 IL 的编译器。
本产品的核心场景是「用户写查询 → 当场编译 → 当场执行」，这要求进程内 JIT。
AOT 之后要么把查询执行搬到 JIT 进程（`LinqCode.Host` 已存在，但那是**另一个** JIT 进程 ——
AOT 前端 + JIT 后端的混合形态在技术上成立），要么放弃核心功能。

若将来真要做混合形态，前置改造是：`LinqCode.Arc.Services` 不能再直接引用 `LinqCode.Runtime`/`LinqCode.Core`（Roslyn），
必须全部经 `LinqCode.Host` 的 JSON-RPC 走。那是**服务层重写**，不是发布配置问题；
且执行每步都要跨进程，语法树/结果集/调试器全部要重新设计。**投入与收益完全不成比例，判定不做。**

### 5.2 单文件：能启动，但查询编译不了

`-p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true` 实测：`LinqCode.Arc.exe` 66.5 MB，可启动。
但冒烟直接暴露核心功能失效：

```
[Query1.linq] 状态：编译失败
  诊断 CS8021：找不到 RuntimeMetadataVersion 的值。找不到包含 System.Object 的程序集
  诊断 CS0518：预定义类型"System.Object"未定义或导入
```

根因是 `IL3000`：单文件下 `Assembly.Location` 恒为空，Roslyn 拿不到引用程序集的物理路径
（`LinqCode.Drivers.EFCore/EfCoreDriverBase.cs:69` 已先被 `TreatWarningsAsErrors` 挡下）。
修法只能是把引用程序集（ref pack，数十 MB）单独随包分发 —— 体积立刻反弹，单文件的意义消失。

另：单文件用 `IncludeNativeLibrariesForSelfExtract` 会在首次启动时解压到临时目录，
与手册 §1「启动慢、原生依赖解压不可控、崩溃转储定位差」的判断一致。**判定不做。**

### 5.3 自包含散装：已修好，检查宿主跟随发布形态

原问题：`GenerateDependencyFile=false` + `RemoveDependencyManifests` 主动删 `*.deps.json`，
自包含 apphost 靠 deps.json 才知道运行时随包自带，没有它就在 `hostfxr` → `dotnet` → 找 SDK 的路径上失败。

**已修（两处）**：

1. `Directory.Build.targets` 对 `SelfContained=true` 例外（不关生成、不清清单）；
2. `src/LinqCode.Arc/LinqCode.Arc.csproj` 的 `CopyInspectionHost*` 在自包含时**按同 RID 重建宿主**，
   于是宿主也有自己的 `deps.json`，不再与自包含目录里的 coreclr 矛盾。

决定性的对照实验（同一目录，只换宿主）：

| 宿主形态 | 冒烟结果 |
|---|---|
| 框架依赖宿主（无 `deps.json`） | 原生 **0 条**；`检查宿主退出码 -2147450725：The command could not be loaded…` |
| 同 RID 自包含宿主 | 原生 **479 条**，退出码 0 |

再单独把 `LinqCode.Host.deps.json` 移走复现一次：原生立刻回 0 条、同样的 `-2147450725` ——
证明根因就是这个文件，而不是别的偶发问题。

实测（`pwsh scripts/package-arc.ps1 -SelfContained`）：
**164.43 MB / 343 文件**，`deps.json` 存在，`--smoke` 退出码 0、原生 479 条。

代价与限制（都已落在脚本里）：

- 自包含发布前必须按 RID 还原宿主（`dotnet restore src\LinqCode.Host -r win-x64 -p:SelfContained=true`），
  否则子构建报 `NETSDK1004`；脚本已代做。
- 自包含产物用独立 pivot（`release_win-x64_selfcontained`）、独立 zip 名、独立报告与符号目录，
  不与框架依赖包互相覆盖。
- 自包含**不产出更新清单**：它是离线兜底，不该让用户按清单下到两倍体积的包。

**当前口径**：v1 默认走框架依赖；自包含作为离线兜底，随时可用（`-SelfContained`），
但它体积翻倍，所以不进默认发布门禁（门禁上限按形态自动切换：164 MB 对 200 MB）。

---

## 6. 后续可选项

### 6.1 依赖裁剪：已验证，两项都**不能**裁

| 候选 | 体积 | 结论 | 证据 |
|---|---|---|---|
| `TextMateSharp.Grammars.dll` | 6.4 MB | ❌ 不裁 | 依赖链：`TKCode.Arc` → `TKCode.StreamMark.Highlighting.TextMate 0.1.2` → `TextMateSharp[.Grammars] 2.0.4`；`TKCode.Arc.dll` 内含 `StreamMark.Avalonia.MarkdownView`，是 markdown/代码块高亮，属**在用的功能** |
| `av_libglesv2.dll` | 5.1 MB | ❌ 不裁 | `Avalonia.Win32.dll` 里有 `libGLESv2.dll` 字符串，是运行时按名加载的 ANGLE 回退路径；删了在 GPU/D3D 不可用的机器上会 `DllNotFound`。`--smoke` / `--shot` 走离屏 Skia，**验证不到**这条路径，属不可控风险 |
| `Microsoft.CodeAnalysis.Workspaces.dll` | 4.0 MB | ❌ 不建议 | 语义诊断链在用，裁了影响语义高亮 |
| 示例库外置 | 1 MB / 347 文件 | ✅ 已生效 | `-p:IncludeSampleLibrary` 默认 `false` |

第一条曾经看起来「代码里 `grep TextMate` 零命中所以大概没用」——**那是误判**：
真正用它在第三方库内部（`TKCode.Arc` 的 markdown 渲染），只看自家代码看不到。
这也是「先查依赖链、再查字符串、最后才谈删」的原因。

### 6.2 Arc 侧发布门禁（✅ 已落地：`scripts/package-arc.ps1`）

`scripts/package-release.ps1` 只覆盖 `LinqCode.App`，Arc 一直没有门禁 —— 本次两个缺陷
（100 MB PDB 进包、发布缺 Host）**没有任何检查会拦住**。现在补上了：

| 门禁 | 实现 | 能挡住什么 |
|---|---|---|
| 静态 | `*.pdb` / `*.xml` 计数必须为 0 | 本次的 100 MB PDB |
| 静态 | 体积 ≤ 90 MB、文件数 ≤ 160 | 悄悄塞进大依赖 |
| 静态 | `LinqCode.Arc.exe`、`LinqCode.Host.exe` 必须存在 | 发布缺宿主 |
| **功能** | `LinqCode.Arc.exe --smoke` 退出码 0，且报告含「原生 N 条」（N>0）、不含「找不到检查宿主」 | **体积缩小靠丢功能** |

第 4 条是关键：只卡体积的话，删掉 Host 也能「减重」通过；卡功能才逼着两者同时成立。

**先证明它会红，再相信它是绿的**（三个用例实测，互不依赖、可随时重跑）：

| 用例 | 期望 | 实测 |
|---|---|---|
| 正常发布（默认路径） | 绿 | `85.91 MB / 153 文件`，`PASSED`，退出码 0 |
| 把发布目录复制一份、塞进一个 `injected.pdb` | 红 | `Unexpected symbol/doc file: …\injected.pdb`，退出码 1 |
| 复制目录里删掉 `LinqCode.Host.exe` | 红 | `Runtime payload missing: LinqCode.Host.exe`，退出码 1 |
| 对正常包收紧 `-MaxMegabytes 1` | 红 | `Payload is 85.91 MB (limit 1 MB)`，退出码 1 |

三个用例各只触发一条门禁，说明四条门禁彼此独立 —— 不是「一条红了顺带把别的也判红」。

用法：

```powershell
pwsh scripts/release.ps1                            # 两个前端 + 发布清单（推荐）
pwsh scripts/package-arc.ps1                        # 只发 Arc：发布 + 门禁 + 打包
pwsh scripts/package-arc.ps1 -SkipPublish -PublishDir <dir>   # 只校验已有目录
```

产物：`artifacts\publish\LinqCode.Arc\release_win-x64`（目录）、`artifacts\portable\LinqCode.Arc-<ver>-win-x64.zip`、
`artifacts\symbols\<ver>\LinqCode.Arc`、`NOTICE.arc.txt` 与 `sbom.arc.spdx.json`；
报告 `artifacts\compliance\arc-size-report.txt`，冒烟报告 `artifacts\smoke\arc-win-x64-smoke.txt`。
体积门禁只决定「能不能打包」，打包发生在全绿之后 —— 失败构建不留 zip。

**符号包口径**：按负载里的每个**托管** `*.dll` 反查 pdb，所以只含实际发出去的程序集，
且不受「测试工程有没有构建过」影响。两个前端的符号包都在 1~2 MB（各十几个文件）。
早先「拷某个 bin 目录下全部 pdb」的写法两头都不对：单工程的 bin 收不齐依赖符号
（`LinqCode.App` 的 bin 有 104 个 dll、只有 1 个 pdb），扫全 `artifacts/bin` 又会把测试工程的 pdb、
以及 SkiaSharp/HarfBuzzSharp 的原生符号（100 MB）一起装进去 —— 后者正是符号包大小在
1.6 MB 与 101 MB 之间跳的原因（`GetAssemblyName` 抛 `BadImageFormat` 即可识别原生 DLL）。

### 6.3 目录累积（治理「看起来 800 MB」）

`out\` 与 `artifacts\bin\` 会按配置/次数累积（本次实验 13 次发布 = 1926 MB）。
**已处理**：`out\` 整体删除（实验数据都在本报告里），`README` 与运维手册已写明发布物只认
`artifacts\portable\*.zip`；CI 上每次从干净工作区构建，不做增量堆积。
`artifacts\bin\`、`artifacts\obj\` 是可重建的构建输出，随 `dotnet clean` / 重构建再生。

---

## 7. 复现命令

> 这些是**实验**命令，产物落在 `out\`（已被清理，跑一次会重新生成）。日常发布不要用它们，
> 用 `pwsh scripts/release.ps1`，见 §6.2。

```bash
# 基线（框架依赖，含 PDB）
dotnet restore src/LinqCode.Host/LinqCode.Host.csproj -r win-x64      # 宿主的 RID 资产（修复后不再需要）
dotnet publish src/LinqCode.Arc/LinqCode.Arc.csproj -c Release -r win-x64 --self-contained false -o out/fd

# 修复后（净化）
dotnet publish src/LinqCode.Arc/LinqCode.Arc.csproj -c Release -r win-x64 --self-contained false -o out/fd3
out/fd3/LinqCode.Arc.exe --smoke --out .tmp/smoke.txt          # 期望退出码 0，且「原生 479 条」

# 裁剪实验
dotnet publish src/LinqCode.Arc/LinqCode.Arc.csproj -c Release -r win-x64 --self-contained true \
  -p:TreatWarningsAsErrors=false -p:PublishTrimmed=true -p:TrimMode=partial -o out/sc-trim

# 单文件实验
dotnet publish src/LinqCode.Arc/LinqCode.Arc.csproj -c Release -r win-x64 --self-contained true \
  -p:TreatWarningsAsErrors=false -p:PublishSingleFile=true \
  -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o out/single

# AOT 实验（需 Windows SDK：advapi32.lib）
dotnet publish src/LinqCode.Arc/LinqCode.Arc.csproj -c Release -r win-x64 --self-contained true \
  -p:TreatWarningsAsErrors=false -p:PublishAot=true -p:StripSymbols=true -o out/aot
```

---

## 8. 未验证 / 未做（如实标注）

| 项 | 状态 | 原因 |
|---|---|---|
| NativeAOT 最终体积 | ❌ 未测得 | 本机缺 Windows SDK（`advapi32.lib`），链接失败；沙箱还拦了 ILCompiler 探测用的 `reg.exe` |
| Trim 包的运行验证 | ⏳ 未做 | 178 条警告已足以判定不做；未再花时间验证其运行时行为 |
| 自包含包内检查宿主的修复 | ⏳ 未做 | 需给 `CopyInspectionHost` 引入 RID 分支；自包含不进 v1 门禁，见 §5.3 |
| WPF 版（`LinqCode.App`）的体积 | ✅ 未动 | 44 MB 已在门禁（≤45 MB / 115 文件）内，本次不含 |
| 冷启动是否受净化影响 | ⏳ 未重测 | 删除 PDB 不影响 JIT 与加载路径；单文件/裁剪若上线需按 `measure-cold-start.ps1` 重采基线 |
| TextMateSharp / ANGLE 移除验证 | ✅ 已做 | 两项都会掉功能（依赖链 + 运行时按名加载），见 §6.1 |

---

## 9. 一句话给决策者

**体积问题的 90% 是两条工程缺口（PDB + 宿主重复），已经修完：85.93 MB / 154 文件，功能比修复前更完整；
剩下 10% 动不了 —— 依赖裁剪会掉功能（已验证），AOT 要求把查询执行搬出进程，Trim 只减 60 MB 却要冒 178 条警告的风险。
现在有 `scripts/package-arc.ps1` 把「体积」和「功能」一起卡住，这两个缺陷不会再悄悄回来。**
