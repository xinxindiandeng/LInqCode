# LinqPadDemo 长记忆（2026-11-16）

## 构建
- `dotnet build/test Lp.sln`；先 `tasklist | grep -i "^Lp"`（未退出锁 DLL）。
- 基线 **1033 测试 / 14 项目**（Arc 139 / Runtime 225 / UI 198 / PluginHost 122 / App 2 / Architecture 20）；
  `NuGetTests` 偶发失败；`CompletionAndDiagnosticsStayResponsive` 是耗时断言，并行跑发布时会被负载顶红（单跑 ~1 s 通过）。
- Bash：`export PATH="/usr/bin:/bin:$PATH"`，`TEMP`/`TMP` 指仓库内 `.tmp`。
- **别把 `/c/Windows/System32` 加进 PATH**：Windows 的 `find.exe` 会顶掉 Git 的 `find`（`-name` 报"参数格式不正确"）。
  要 `where`/`cmd` 时用绝对路径（`/c/Windows/System32/cmd.exe`），或只给 `dotnet publish` 那一条命令加。

## 分层
- 内核 `Abstractions`/`Modularity`/`Runtime`/`PluginHost`/`Host` + 双前端 `Lp.UI`+`Lp.App`（WPF）、
  `Lp.Arc`+`Lp.Arc.Services`（Avalonia），两前端互不引用。
- Arc 四层（`AC-ARCH-07/08/09`）：`Lp.Arc`（只画）→ `Lp.Arc.Services`（文档/结果/输出/插件/资源管理器/
  便携平台 + 唯一组合根 `ArcComposition`）→ 内核+插件。装配只改组合根；新建前端补三条架构测试。
- `ArcDocument` 跨线程回写靠注入 `Action<Action>? post`。
- 共享原语在 `Lp.Abstractions.Modules`；PluginHost 禁引 Modularity（ADR-0010）；UI 不引 Roslyn；
  语义与编译共用同一套引用解析。

## Avalonia 硬约束
- 两 Arc 工程 TFM 必须 `net10.0`；平台能力走 `IPlatformServices`。
- 图标用 `Assets/Icons.cs` 的 `Geometry.Parse`（XAML 写 `<StreamGeometry>` 必报 AVLN2000）。
- `Button.Width="Auto"`→AVLN1000；`Watermark`→`PlaceholderText`；av12 无 `ExtendClientAreaChromeHints`。
- 剪贴板 `TryGetTextAsync()` + `DataTransferItem.CreateText`；必须留 `<FluentTheme/>` 兜底
  （AvaloniaEdit 要 `FontSizeNormal` 等键），缺了报 `No precompiled XAML`。
- `TextEditor.Text` 绑不上（AVLN3000）→ code-behind + `_syncingText`；换主题后重设编辑器前景色。
- XML 注释不能含连续 `--`（AVLN1001）；`DataGrid` 无 `CanUserResizeRows`；架构测试只扫非注释行。

## 输出面板（`Services/Output` + `Shell/OutputPane`）
- 7 页签；判断全在服务层，界面只建列、接管 `Sorting`、写剪贴板。
- **集合一律整体替换**：逐条 Clear+Add 会撞 `Collection was modified`（391 行必崩）→ `IReadOnlyList<T>`
  + 一次 `PropertyChanged`。
- **列宽照 WPF**：≤200 行 `Auto`，否则 140（Min 56/Max 520）；`GridColumn.Width` 会把「序号」截成「序」。
- **选中行别用 Accent 实心底**（只换底色不改前景色）→ `ThemeDictionaries` 配 `#FFCCE8FF`/`#FF264F78`；
  列表换源后 `SelectedIndex` 回写 -1：模型忽略 `index<0`，界面 `Post(ApplySelection)` 补一次。
- 结果集选中记「偏好位+标题」；缩进用 `<Border Width="{Binding Indent}"/>`（`double`→`Thickness` 绑不上）；
  页签命令 fire-and-forget，截图脚本要循环 `RunJobs()`+`Sleep(15)` 泵续体。
- 检查页按 IL 偏移同步（精确→不大于它的最后一个）；默认方法用户类型优先。
- 语法页：折叠跳过子树、搜索忽略折叠并带祖先链、三开关；表格用 `ListBox`（自带选中与 `ScrollIntoView`），
  三视图靠改 `ColumnDefinition.Width`。
- **语法树解析放后台、装表回 UI 线程**：在 `Task.Run` 里 Load 会让 `Rows`/`GraphNodes` 于工作线程发通知 →
  `The calling thread cannot access this object`（被兜底 catch 吞掉）→ `BuildSyntaxTree` 后台算 +
  `Apply(snapshot)` 回 UI。
- 关系图（`Controls/SyntaxGraphView` 自绘，几何在 `SyntaxGraphLayout`/`Viewport`）：取色带
  `ActualThemeVariant` 并订阅变体变化（否则深色下白底）；`FormattedText` 要同时给 `MaxTextWidth`+
  `MaxTextHeight`+`PushClip`（只给宽度会折行溢出方框）；整树大于视口时锚根节点。

## 其它 Arc
- 视图模型在 `Services/*`，界面在 `Shell/*` + `Styles/ShellStyles.axaml`；`Dump` → `HtmlDumpParser`
  （套伪根、跳过 `lp-title`），列宽唯一实现 `Results/GridLayout`；每文档一份常驻 `DocumentPane` 只切 `IsVisible`。
- 离屏 `UseHeadless(new(){UseHeadlessDrawing=false}).UseSkia()`，先跑数据再 `SetupWithoutStarting()`。

## 发布与体积（`docs/LINQPad复刻-Arc发布体积预研.md`）
- **发布三条脚本，一条入口**：`release.ps1`（统一入口，`-App all|wpf|arc`）→ 调
  `package-release.ps1`（WPF）/`package-arc.ps1`（Arc）→ 共用 `release-common.ps1`
  （版本、体积度量、便携 zip、符号、NOTICE、SBOM、描述符）。**口径只此一份**，别再往两个
  package 脚本里各写一套。产物：`publish/`、`portable/*.zip`、`symbols/<ver>/<app>`、
  `compliance/`、`release/RELEASE-<ver>-<rid>.{json,md}`（含每个包 SHA-256）。
- **Arc 门禁**：发布 + 四项静态（无 pdb/xml、≤90MB、≤160 文件、Host 存在）
  + 功能（`--smoke` 退出码 0、含「原生 N 条」、不含「找不到检查宿主」）
  + 更新清单（`--update-check` 真清单 0、篡改副本必须 1）。当前 **85.93 MB / 154 文件**。
  先红后绿：注入 `.pdb`→红、删 `Lp.Host.exe`→红、`-MaxMegabytes 1`→红，三条各只触发一条门禁。
- **`release.ps1` 故意没有 `-SkipSmoke`**：描述符带 `smokeChecked`，为 false 的总清单判不可发布。
- **打包只在门禁全绿后发生**（失败构建不留 zip）；`package-*` 失败用 `throw` 不用 `exit 1`
  （同进程调用时 `exit` 会把整个流水线干掉；throw 出来的进程退出码同样是 1，已验证）。
- **符号包按托管负载反查**：对发布目录每个**托管** `*.dll` 去 `artifacts/bin` 找同名 pdb，优先 `\Release_` 转折
  再按写入时间 —— 单工程 bin 收不齐依赖符号（`Lp.App` bin 有 104 dll/1 pdb），扫全量又会混进测试 pdb、
  拿到 Debug 符号。**必须只收托管程序集**（`AssemblyName::GetAssemblyName` 抛 `BadImageFormat` 即原生）：
  否则原生 pdb（SkiaSharp 80 + HarfBuzz 20 MB）会因「测试工程有没有构建过」而在包里进进出出，
  符号包在 1.6 MB 与 101 MB 之间跳。现状：WPF 21 个、Arc 16 个，都是 1~2 MB。
- Arc 框架依赖净包 **85.93 MB / 154 文件**（Release/win-x64）；WPF 43 MB / 115 文件（上限 118）。差 43 MB 是 UI 栈
  （Skia 11.1 + Avalonia ~10 + TKCode.Arc 6.5 + TextMateSharp 6.4 + ANGLE 5.1），是架构价，不是缺陷。
- **100.8 MB 原生 pdb**（`libSkiaSharp.pdb` 80.1 + `libHarfBuzzSharp.pdb` 19.9）由包直接带出，
  `DebugType=None`/`CopyOutputSymbolsToPublishDirectory` 管不到 → 只能 target 删。
- Arc 三个 target：`TrimArcPublishPayload`（发布删 pdb/xml）、`TrimArcOutputNativeSymbols`
  （构建输出删两个原生 pdb，`-p:ArcKeepNativeSymbols=true` 可留）、`CopyInspectionHostToPublish`
  （**Build 后写 OutDir 的文件不进 publish 清单**，必须再来一遍，否则发布版原生反汇编栏空白）。
- `CopyInspectionHost*` 分两条路：框架依赖时 `RemoveProperties="RuntimeIdentifier;SelfContained;..."`，
  否则 Arc 带 `-r` 发布时 RID 传给宿主 → `NETSDK1047`；**自包含时反而必须带 `RuntimeIdentifier` +
  `SelfContained=true` 重建宿主**（见下条）。pivot 随之分成 `release` 与 `release_win-x64`。
- 不可行：**单文件**（`Assembly.Location` 空 → Roslyn 拿不到引用 → `CS0518 System.Object 未定义`）、
  **NativeAOT**（`LoadFromAssemblyPath` + `JsonRpc.Attach<T>()` + Roslyn 本身 Emit）、
  **Trim partial**（只减 60 MB 且 178 条 IL 警告）。
- **依赖裁剪两项都不能裁**（别重复试）：`TextMateSharp.Grammars` 经 `TKCode.Arc → StreamMark.Highlighting.TextMate`
  进来（markdown 高亮在用）；`av_libglesv2.dll` 是 `Avalonia.Win32.dll` 按名加载的 ANGLE 回退。
  只看自家代码 `grep TextMate` 零命中会误判成死依赖。
- **自包含已完全可用**（2026-11-17）：`Directory.Build.targets` 三处加 `'$(SelfContained)' != 'true'`
  才不生成/不删 deps.json；宿主按同 RID 重建（`SelfContained=true`）后自带 deps.json。
  实测 164.43 MB / 343 文件、冒烟**原生 479 条**。决定性对照：只把 `Lp.Host.deps.json` 移走，
  原生立刻回 0 条 + `检查宿主退出码 -2147450725`。发布前须 `dotnet restore src/Lp.Host -r <rid>
  -p:SelfContained=true`（否则 NETSDK1004），`package-arc.ps1 -SelfContained` 已代做。
  自包含产物用独立 pivot/zip/报告/符号目录，且**不产出更新清单**（离线兜底不进更新通道）。
- 框架依赖**不支持**单文件压缩（`NETSDK1176`），要压缩只能自包含。
- **更新清单**（2026-11-17）：`Lp.Core.Updates`（`UpdateManifest`/`Reader`/`Signature`/`Evaluator`/
  `PackageVerifier`）+ `Lp.Arc.Services.Updates.ArcUpdateService`（读取→验签→哈希→判定的唯一链）
  + `Lp.Arc --update-check`（消费者与门禁入口）。
  - 签名负载是**字节级契约**：`lp-update-manifest-v1\n` + 6 个 `<len>:<value>\n`，
    `len` 用 UTF-16 码元（C# `string.Length` == PS `.Length`），`\r` 两端剔除。
    **改格式必须同步三处**：C# 实现、`release-common.ps1`、`SignedPayloadHasStableLayout` 测试。
  - 未签成「脚本签、C# 验」会立刻暴露：`Test-UpdateManifestGate` 每次发布都验真清单，并篡改
    `notes` 一个字符再跑一次，**必须失败**；失败则删除 zip 与清单并 throw。
  - 密钥：`artifacts/update/keys/update-private.pem`（不入库）、公钥 `update-public-key.pem` 随包；
    私钥丢失只能重新发一对并让旧版客户端拒绝新清单。
  - 两前端各一份：`manifest-wpf-<ch>.json` / `manifest-arc-<ch>.json`（同名字会互相覆盖）。
    WPF 无命令行入口，用 `Assert-UpdateManifestSignature`（PowerShell 独立实现）验 → 两份实现互证。
  - `--update-check` 退出码只表达**清单可信**；通道不匹配 / 降级 仍是 0（报告里写判定），
    别把它当「该不该升级」用。
  - 未做：下载、原子切换 `current`、失败回滚；`-UpdateBaseUrl` 默认 `https://updates.example.invalid/lp`（占位）。
- **`release.ps1` 会先删旧描述符**：否则前端在写描述符前失败时，摘要会读到上一次的 `passed`
  显示「✅ 通过」，而本次其实什么都没做。缺描述符记 `missingFrontends`，表格里给一行「❌ 未产出」。
- **锁文件抖动**：任何带 `-r win-x64` 的 restore/publish 都会往 `packages.lock.json` 写
  `"net10.0/win-x64": {}` 目标，不带 RID 的 restore 又把它删掉。提交前保持**无 RID 形态**
  （`dotnet restore Lp.sln --locked-mode` 以此为准），发布后 `git checkout -- .` 回退锁文件再提交。
- **工作区体积已规整**（2026-11-17）：仓库 5.9 GB → 431 MB。删了 `out/`（13 个实验发布目录，2.17 GB）、
  `artifacts/bin`+`obj`（3.5 GB 可重建）、`.tmp` 临时测试目录。留着的是发布产物
  （`publish` 129 MB、`symbols` 101 MB、`portable` 48 MB）与 `artifacts/baseline`。
  `demo/`（122 MB）是真实 LINQPad 的探测副本，架构文档引用它，**不是垃圾**，已加进 `.gitignore`。
  删完 `dotnet build` 正常（0 警告 0 错误），下次全量构建会重建 bin/obj。

## 测试与文档
- 测试别创建 `Application`；离屏对话框先加 `BaseTheme.xaml` 再 `ThemeManager.Apply`；`appRoot` 指
  `Path.GetTempPath()/lp-arc-*`。
- CA：CA1806/CA1001/CA1031；xunit 2.9.3 无 `TestContext.Current`；`Assert.Equal` 传数组二义 → `.ToArray()`。
- 验收见 docs/`LINQPad复刻-阶段功能与验收标准.md` §23。
