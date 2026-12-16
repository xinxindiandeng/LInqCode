# 参考LinqPad：发布与运维手册

> 配套文档：
> [开发架构文档](LINQCode开发架构文档.md) ·
> [阶段功能与验收标准](LINQCode-阶段功能与验收标准.md) ·
> [文件格式与配置规范](LINQCode-文件格式与配置规范.md) ·
> [依赖与许可证台账](LINQCode-依赖与许可证台账.md) ·
> [安全与隐私规范](LINQCode-安全与隐私规范.md)
> 版本：v1.0
> 定位：M7 发布基线的操作口径。构建、打包、签名、更新、回滚、故障处置。
> 未定项集中在第 8 节，实施前需产品/法务确认，不得自行假设。

---

## 1. 产物形态

| 产物 | 路径 | 用途 |
|---|---|---|
| 安装包 | `artifacts/installer/LinqCodeSetup-<ver>-win-x64.msix`（备选 Inno） | 普通用户 |
| 便携包（WPF） | `artifacts/portable/LinqCode-<ver>-win-x64.zip` | 免安装、U 盘、受限环境 |
| 便携包（Arc） | `artifacts/portable/LinqCode.Arc-<ver>-win-x64.zip` | 同上（Avalonia 前端） |
| 便携包（Arc · Linux） | `artifacts/portable/LinqCode.Arc-<ver>-linux-x64.tar.gz` / `-linux-arm64` | Avalonia 前端框架依赖包；自带 `netcoredbg`（`libdbgshim.so`）；用 tar 解压以保留执行位 |
| 便携包（Arc · macOS） | `artifacts/portable/LinqCode.Arc-<ver>-osx-arm64.tar.gz` | 同上（Apple Silicon，`libdbgshim.dylib`）；`osx-x64` 上游无适配器，包内不含调试后端 |
| 示例库包 | `artifacts/portable/LinqCode-<ver>-sample-library.zip` | 精简包按需启用示例库（两个前端共用同一份） |
| 符号包 | `artifacts/symbols/<ver>/LinqCode.App`、`artifacts/symbols/<ver>/LinqCode.Arc` | 崩溃分析，不随用户包分发 |
| 更新清单 | `artifacts/update/manifest-wpf-<channel>.json`、`manifest-arc-<channel>.json` | 自动更新；发布后上传到托管位置（第 4 节） |
| 更新公钥 | 发布目录内的 `update-public-key.pem`（随包分发）；私钥 `artifacts/update/keys/update-private.pem`（**不入库**） | 客户端验签用；私钥只给发布机 |
| 合规包 | `artifacts/compliance/NOTICE.txt`、`sbom.spdx.json`（WPF）；`NOTICE.arc.txt`、`sbom.arc.spdx.json`（Arc） | 随发布物提供 |
| 发布清单 | `artifacts/release/RELEASE-<ver>-<rid>.json`、`.md` | 本次发布的机器可读清单与可读摘要：体积、文件数、门禁、每个产物的 SHA-256 |
| 门禁报告 | `artifacts/compliance/size-report.txt`、`arc-size-report.txt` | 每个前端的门禁明细（失败时把错误追加在末尾） |

**一条命令出全套**：

```powershell
pwsh scripts/release.ps1                                   # 两个前端 + 示例库包 + 发布清单 + 更新清单
pwsh scripts/release.ps1 -App arc                          # 只发 Avalonia
pwsh scripts/release.ps1 -App wpf -IncludeSampleLibrary     # WPF 完整包（内嵌示例库）
pwsh scripts/release.ps1 -UpdateBaseUrl https://dl.example.com/lp   # 指定清单里的下载地址
pwsh scripts/release.ps1 -Channel beta -MinVersion 0.1.0            # 预览通道 + 强制最低版本
```

`release.ps1` 只聚合、不重写规则：它调用 `package-release.ps1` / `package-arc.ps1`，读各自写出的
`artifacts/release/<app>-<rid>.json` 描述符，再写总清单。任一前端门禁失败即整体退出码 1。
**它没有 `-SkipSmoke`** —— 发布入口不允许跳过功能门禁；只想跑静态检查就单独调
`package-arc.ps1 -SkipSmoke`，那样的包会被总清单判为「不可发布」（描述符里 `smokeChecked=false`）。

**构建口径**：

- RID：Windows `win-x64`（WPF + Arc）；Arc 另支持 `linux-x64`、`linux-arm64`、`osx-arm64`（`pwsh scripts/package-arc.ps1 -Runtime <rid>`），`osx-x64` 可发布但不含调试后端（上游无构建）。`win-arm64` 仅在有余量时验证，不作为门禁。
- 调试适配器按目标 RID 分包：`Directory.Build.targets` 从 `third-party/netcoredbg/<rid>/` 取，交叉打包（Windows 上打 Linux 包）也拿正确平台的二进制。先跑 `pwsh scripts/fetch-netcoredbg.ps1 -Runtime <rid>` 或 `-Runtime all`。
- **正式发布必须在目标平台执行**：功能冒烟跑的就是包里的 apphost，跨平台交叉打包只能给静态门禁，
  `release.ps1` 会把 `smokeChecked=false` 直接判为不可发布（Linux/macOS 上跑同一条命令即可，平台匹配时会照跑冒烟）。
- Linux/macOS 出 `.tar.gz` 而非 zip：zip 不携带可信的 Unix 权限位。`package-arc.ps1` 用
  `System.Formats.Tar` 按白名单写 0755（apphost / 检查宿主 / netcoredbg），并用 `Test-UnixArchiveModes`
  读回归档验证——这是 Unix 包唯一「产物存在也证明不了」的项。
- 版本号：`Directory.Build.props` 的 `<Version>` 是唯一真相；打包脚本读它并显式传 `-p:Version=`，
  这样「标签 = 程序集版本 = 发布清单版本」三者一致（第 7 节检查单的要求）。
- 运行时：**framework-dependent**（与参考 LINQPad9-Beta 一致）。依赖 .NET 10 Desktop Runtime；apphost 在缺失运行时时给出官方下载引导，WebView2 Runtime 缺失时结果区降级为纯文本。
  self-contained 只作**离线兜底**、不进入默认门禁：Arc 侧已修好并可用（见下），WPF 侧未验证。
- 单文件发布：v1 **不用**（启动慢、原生依赖解压不可控、崩溃转储定位差）；如后续启用需重新做启动基准。
- 用户包不得包含：`*.pdb`、`*.xml`、上游示例归档/整理文档（`samples/示例库导出.zip`、`samples/示例整理.md`）、程序根目录的 `plugin.json`。
- 示例插件必须发布为 `plugins/<插件ID>/<入口程序集>.dll` 与 `plugins/<插件ID>/plugin.json`。
- 发布两种形态，共用一条流水线：
  - **精简包（默认）**：解压后（框架依赖）**≤ 55 MB、≤ 125 个文件**；不含转换示例库，但含随包分发的 `netcoredbg` 调试适配器（约 8.4 MB / 8 文件）。
  - **完整包**：`-IncludeSampleLibrary` 构建，**≤ 56 MB、≤ 480 个文件**；内嵌转换示例库。
  - 转换示例库同时单独产出 `artifacts/portable/LinqCode-<ver>-sample-library.zip`，精简包用户解压到安装根目录即可启用。
- 包内关键运行期文件必须存在：`LinqCode.Host.exe`、`WebView2Loader.dll`、Roslyn/EF Core/SqlClient/反编译程序集、`tools/LinqCode.InstructionAssistant/LinqCode.InstructionAssistant.exe`。
- 打包与门禁统一走 `scripts/release.ps1`（两个前端）或 `scripts/package-release.ps1`（仅 WPF）。
  两者共用 `scripts/release-common.ps1` 的版本、体积度量、便携 zip、符号、NOTICE、SBOM 实现，
  口径只有一份，避免两个前端的「发布」定义漂移。
- **打包发生在门禁全绿之后**：失败构建不会留下可被误当成发布包的 zip。
- 所有产物必须来自同一 commit 的 CI 构建，禁止本地手工打包发布。

**第二个前端（Arc / Avalonia）的发布口径**：

- 与 `LinqCode.App` 共用「框架依赖 + 无符号」口径，打包与门禁走 **`scripts/package-arc.ps1`**
  （或直接 `scripts/release.ps1 -App arc`）：

  ```powershell
  pwsh scripts/package-arc.ps1                                   # 发布 + 门禁 + 打包
  pwsh scripts/package-arc.ps1 -SkipPublish -PublishDir <dir>     # 只校验已有目录
  ```

  产物：发布目录 `artifacts\publish\LinqCode.Arc\release_win-x64`、
  便携包 `artifacts\portable\LinqCode.Arc-<ver>-win-x64.zip`、
  符号 `artifacts\symbols\<ver>\LinqCode.Arc`、合规 `NOTICE.arc.txt` 与 `sbom.arc.spdx.json`；
  报告 `artifacts\compliance\arc-size-report.txt`，冒烟报告 `artifacts\smoke\arc-win-x64-smoke.txt`。
- 净化由 `src/LinqCode.Arc/LinqCode.Arc.csproj` 的三个 target 负责：
  `TrimArcPublishPayload`（删发布目录的 `*.pdb`/`*.xml`）、
  `TrimArcOutputNativeSymbols`（构建输出删 SkiaSharp/HarfBuzzSharp 原生符号，`-p:ArcKeepNativeSymbols=true` 可保留）、
  `CopyInspectionHostToPublish`（发布态补 `LinqCode.Host.exe`，同时排除宿主自带的重复 `runtimes\`）。
- 门禁四项：无 `*.pdb`/`*.xml`；**≤ 90 MB、≤ 160 文件**（当前 85.93 MB / 154）；`LinqCode.Arc.exe` 与 `LinqCode.Host.exe` 都在；
  `--smoke` 退出码 0 且报告含「原生 N 条」（N>0）、不含「找不到检查宿主」。最后一项是功能门禁，
  **体积缩小不能靠丢功能换来**，别把它关掉（`-SkipSmoke` 仅供本地调试）。
- 符号包按「负载里的每个托管 `*.dll` 反查 pdb」收集，因此**只含实际发出去的程序集**，
  且与「测试工程有没有构建过」无关。原生库（SkiaSharp/HarfBuzzSharp/ANGLE）的符号不在包内，
  需要时从公共符号服务器取 —— 早期把它们的 pdb 顺手装进来，导致符号包在 1.6 MB 与 101 MB 之间跳。
- self-contained：**已可用**，`pwsh scripts/package-arc.ps1 -SelfContained`
  （实测 166 MB / 342 文件，冒烟原生 479 条）。修复点是宿主跟随发布形态：
  自包含时 `CopyInspectionHost*` 以同 RID 重建宿主并保留其 `deps.json`（框架依赖形态的
  `RemoveDependencyManifests` 会把它删掉，而自包含 apphost 没有它就报 0x80008083）。
  发布脚本在自包含前先 `dotnet restore src\LinqCode.Host -r <rid> -p:SelfContained=true`，
  否则子构建报 `NETSDK1004`。
  它仍**不进默认发布门禁**（体积翻倍，只作离线兜底），门禁上限按 `-SelfContained` 自动切到 200 MB / 400 文件。
  单文件（查询编译失效）与 NativeAOT（与 Roslyn 运行期编译冲突）已评估为不可行。
  依据与实测数字见 [Arc 发布体积预研](LINQCode-Arc发布体积预研.md)。
- 依赖裁剪结论：`TextMateSharp.Grammars`、`av_libglesv2` 都**不能**裁（前者是 `TKCode.Arc` 的
  markdown 高亮依赖，后者是 Avalonia 的 ANGLE 回退路径），不要再尝试。

**包内布局（框架依赖）**：

```
LinqCode.exe / LinqCode.dll / *.dll
LinqCode.Host.exe                      # 执行与检查工作进程
samples/*.linq                   # 仅自研示例
samples/<分类>/*.linq            # 转换示例库（仅完整包或解压示例库 zip 后）
plugins/Sample.InsertTemplate/   # 示例插件
tools/LinqCode.InstructionAssistant/   # 独立指令助手
zh-Hans/LinqCode.Localization.resources.dll
```

---

## 2. 版本与通道

| 项 | 规则 |
|---|---|
| 版本号 | SemVer，程序集版本 = 标签版本；开发期 `0.x.y` |
| 通道 | `stable` / `beta`，由 `updates.channel` 配置 |
| 更新清单 | `{ "version", "channel", "url", "sha256", "signature", "notes", "minVersion", "publishedAt", "expiresAt" }`，每个前端一份（`manifest-wpf-<channel>.json` / `manifest-arc-<channel>.json`） |
| 清单签名 | ECDSA P-256 / SHA-256，签名覆盖规范化负载（不含 `signature` 本身），Base64 存于 `signature` |
| 公钥 | 随包分发的 `update-public-key.pem`；私钥只留在发布机（`artifacts/update/keys/`，**不入库**） |
| GitHub 更新源 | 默认内置 `xinxindiandeng/LInqCode`（`UpdateOptions.DefaultGitHubRepo`），开箱即查更新，用户无需配置。需换源时用 `updates.json` 的 `githubRepo` 或环境变量 `LINQCODE_GITHUB_REPO` 填 `owner/repo`（优先级：文件 > 环境变量 > 内置）。客户端不调 API，直接取 `https://github.com/<owner>/<repo>/releases/latest/download/manifest-<前端>-<通道>.json`；`latest` 只指向最新正式 Release，所以 **beta 通道必须显式配置 `manifestUrl`**。仓库需公开 |
| 降级 | 默认禁止；同通道内 `minVersion` 可强制最低可运行版本 |
| 有效期 | `publishedAt` / `expiresAt` 均为 ISO-8601 UTC；`expiresAt` 必须晚于 `publishedAt`，过期清单即使签名有效也拒绝安装（默认 30 天，`-ValidDays` 可调）。两个字段都在签名负载内，改不了 |
| 兼容承诺 | 新版本必须能读旧版 `settings.json` / `connections.json` / `.linq`（格式规范第 0 节） |

**`updates.json`（可选，放程序目录；缺省即跟随内置 GitHub 仓库，无需创建）**：

```json
{
  "githubRepo": "owner/LinqCode",
  "channel": "stable",
  "manifestUrl": "",
  "publicKeyPath": "update-public-key.pem",
  "installRoot": ""
}
```

- `githubRepo`：换源时填写；为空时读环境变量 `LINQCODE_GITHUB_REPO`，两者都没有则用内置仓库 `xinxindiandeng/LInqCode`。
- `manifestUrl`：显式清单地址，优先级最高（企业镜像 / beta 通道用）；已配置时不再拼接 GitHub 地址。
- `publicKeyPath` / `installRoot`：相对程序目录解析；留空用默认值（公钥随包、版本目录在 `%LOCALAPPDATA%\LinqCode\updates`）。

**签名负载**（`LinqCode.Core.Updates.UpdateManifestSignature` 与 `scripts/release-common.ps1` 必须逐字节一致）：

```
lp-update-manifest-v2\n
<len>:<version>\n<len>:<channel>\n<len>:<url>\n<len>:<sha256>\n<len>:<notes>\n<len>:<minVersion>\n<len>:<publishedAt>\n<len>:<expiresAt>\n
```

`len` 是 UTF-16 码元数（C# `string.Length` == PowerShell `.Length`），`\r` 两端都剔除。
长度前缀的作用是让 `notes` 里出现换行也不产生歧义。v2 把发布时间/有效期也纳入签名，
避免一份被截获的旧清单在过期后仍被无限期重放；旧客户端不认 v2（有意为之：签名契约变更整体升级）。
**改格式必须同时改四处**：C# 实现、脚本实现、`SignedPayloadHasStableLayout` 测试、本节文档，并升级 `lp-update-manifest-v2` 前缀。

**校验入口**（清单必须有人验，否则签名对不对无从得知）：

```powershell
artifacts\publish\LinqCode.Arc\release_win-x64\LinqCode.Arc.exe --update-check <manifest.json> `
    --package <zip> --public-key <pem> --current 0.1.0 --channel stable --out <report>
```

退出码 0 = 读取 + 验签 + 包哈希全部通过。这是发布门禁的一项，且门禁里还会拷一份清单
改掉一个字符再跑一次，**必须失败**，否则说明验签没生效。WPF 前端没有命令行入口，
由 `release-common.ps1` 的 `Assert-UpdateManifestSignature` 用 PowerShell 独立实现验签
（两份实现互证：任何一边写错负载格式，另一边的清单就验不过）。

---

## 3. 安装与首次运行

**必须**：

1. 安装到当前用户目录（per-user），不要求管理员权限；写入 `%LOCALAPPDATA%` 程序目录与 `%APPDATA%` 数据目录分离。
2. 安装前检测依赖：
   - WebView2 Runtime 缺失 → 给出下载引导（不静默失败）；
   - 系统版本低于 Windows 10 1809 → 明确拒绝并说明原因。
3. 首次运行做一次数据目录初始化与写权限自检，失败给出可复制路径。
4. 卸载默认保留用户脚本与设置，询问是否一并删除（见安全规范第 6 节）。

**便携模式**：程序目录存在 `portable.marker` 时，设置、日志、恢复快照、缓存全部落在 `<程序目录>/data/`，不写 `%APPDATA%`。

---

## 4. 更新与回滚

```
读取清单 → 验签 → 版本判定 → 下载 → 校验 SHA-256 → 解压暂存（zip-slip 校验） → 切换 current 指针 → 重启
```

### 4.1 当前实现范围（如实标注）

| 环节 | 状态 | 位置 |
|---|---|---|
| 清单生成（版本/通道/URL/哈希/签名/说明/最低版本） | ✅ 已实现，每次发布自动产出 | `scripts/release-common.ps1` |
| 清单解析与字段校验 | ✅ 已实现（缺字段、非法版本/通道/URL/哈希一律拒绝） | `LinqCode.Core.Updates.UpdateManifestReader` |
| 签名与验签（ECDSA P-256） | ✅ 已实现，**跨实现互证**（脚本签、C# 验） | `UpdateManifestSignature` |
| 通道 / 降级 / 最低版本判定 | ✅ 已实现 | `LinqCode.Core.Updates.UpdateEvaluator` |
| 安装包哈希校验 | ✅ 已实现 | `UpdatePackageVerifier` |
| 「检查更新」UI 与下载器 | ✅ 已实现（WPF / Arc 工具窗口 + 启动静默检查） | `LinqCode.Runtime.Updates.UpdateClient` |
| GitHub Releases 更新源 | ✅ 已实现（`githubRepo` → `releases/latest/download/manifest-<前端>-<通道>.json`，继续验签） | `LinqCode.Runtime.Updates.UpdateOptions` |
| 解压暂存与 `current.txt` / `previous.txt` 原子切换 | ✅ 已实现 | `LinqCode.Runtime.Updates.UpdateInstaller` |
| 启动失败自动回滚（连续 2 次未达可交互即退回上一版本） | ✅ 已实现（进程内启动守卫，无需独立启动器） | `LinqCode.Runtime.Updates.UpdateStartupGuard` |

也就是说：**清单生成 → 验签 → 版本判定 → 下载 → 哈希 → 解压暂存 → 指针切换 → 重启交接 → 失败回滚
这条链已完整**。开源分发时发布侧只需把签名清单和便携包作为 GitHub Release 资产上传；
客户端重启后由当前版本先拉起 `versions/<ver>` 里的新版本，起不来就自动回退。

### 4.2 GitHub Releases 发布流程

1. 发布机执行 `pwsh scripts/release.ps1 -GitHubRepo <owner>/<repo>`；清单里的包地址会生成为
   `https://github.com/<owner>/<repo>/releases/download/v<version>/<zip 文件名>`。
2. 在标签 `v<version>` 的 Release 上传以下资产（文件名固定，客户端按名字取）：
   - `LinqCode-<version>-win-x64.zip`（WPF 便携包）
   - `LinqCode.Arc-<version>-win-x64.zip`（Arc 便携包）
   - `LinqCode.Arc-<version>-linux-x64.zip` / `-linux-arm64.zip` / `-osx-x64.zip` / `-osx-arm64.zip`（Arc 跨平台包，命令生成）
   - `manifest-wpf-<channel>.json`、`manifest-arc-<channel>.json`（签名清单）
3. 客户端默认即跟随内置 `githubRepo`（也可用 `updates.json` 覆盖），「帮助 → 检查更新」与启动静默检查都走 `latest/download/`，不调用
   `api.github.com`，因此没有 403 限流；清单验签、包 SHA-256、zip-slip 校验与之前完全一致。
4. GitHub 的 `latest` 只返回正式 Release；beta 通道请显式配置 `manifestUrl` 指向对应清单。
5. 私有仓库的 Release 下载需要令牌，本版不支持——开源仓库可直接用。
6. 自动发布：`main` 推送并经 CI 全绿后，推送标签 `v<Directory.Build.props 版本>`（如 `v0.1.3`）会触发
   `.github/workflows/release.yml`：Actions 在 Windows / Linux / macOS 上构建并门禁便携包、生成更新清单与校验和，
   最后创建或更新同名 GitHub Release。Windows job 执行含 `--smoke` 的完整功能门禁；Linux/macOS 与交叉包
   沿用 CI 口径执行 `package-arc.ps1` 静态门禁。仓库 Secret `UPDATE_SIGNING_KEY` 应配置为更新清单签名 PEM 私钥，
   否则 Windows job 会生成临时密钥（旧版本客户端无法验签新清单，仅适合全新安装）。

### 4.3 启动交接与自动回滚

1. 每次启动先读 `current.txt`；指针版本比当前进程新时，当前进程拉起
   `versions/<ver>/<exe>`，并通过环境变量 `LINQCODE_BOOTSTRAP_CHILD=1` /
   `LINQCODE_UPDATE_ROOT=<更新根>` 交接。
2. 新版本显示首帧后调用 `UpdateStartupGuard.MarkInteractive()` 写 `ready.ok`；
   守卫看到标记即退出，让新版本接管。等待上限 20 秒。
3. 子进程未写标记就退出（非 0）或超时 → 重试一次；连续 2 次失败 → 回滚：
   `current.txt` 退回 `previous.txt`（上一版本目录不可用时清空指针），失败版本目录移入 `trash/`，
   并写 `rollback-notice.txt`。
4. 回滚后的首次启动读走提示，在界面上告知「新版本 X 启动失败，已回滚」。
5. 退出码 0 且未写标记视为「已有实例自行退出」（例如第二实例把参数转给主实例），不算启动失败。
6. 指针版本不高于当前进程时直接忽略（旧指针顺手清掉），避免把用户降级。

### 4.4 规则

**必须**：

1. 更新在独立版本目录进行，**原子切换** `current` 指针；切换前旧版本保持可用。
2. 校验失败（哈希/签名/通道不匹配）→ 删除临时目录，保留旧版，提示原因。
   - 清单签名用程序内置公钥校验；发布密钥对由发布流程生成，CI 可用测试密钥。**不依赖安装包代码签名证书**，两者是不同机制。
3. 新版本启动失败（连续 2 次启动未达可交互）→ 自动回滚到上一版本并在下次启动提示。
4. 更新不触碰用户数据目录；数据迁移只在启动时单向执行，迁移前保留备份。
5. 更新过程可取消；取消后不得留下半安装状态。

---

## 5. 运行期运维

| 项 | 位置 / 规则 |
|---|---|
| 日志 | `%LOCALAPPDATA%\LinqCode\logs\lp-YYYYMMDD.log`，滚动保留 7 天 |
| 恢复快照 | `%LOCALAPPDATA%\LinqCode\Recovery\<queryId>.json`，启动时提示恢复 |
| 编译缓存 | `%LOCALAPPDATA%\LinqCode\Cache\compile\`，可安全删除（自动重建） |
| 崩溃转储 | 用户确认后生成于 `%LOCALAPPDATA%\LinqCode\dumps\`，仅本地 |
| 宿主进程 | `LinqCode.Host` 由 GUI 管理；残留进程在启动时按 PID 文件清理 |
| 支持包 | “收集诊断信息”生成 zip：版本、通道、日志、设置摘要（脱敏）、插件清单、最近错误码 |

**必须**：日志写入失败（磁盘满/无权限）不得导致主流程崩溃，降级为内存环形缓冲并在 UI 提示一次。

### 5.1 冷启动基线（MOD-10 门禁）

```powershell
# 采集基线：5 次 + 1 次预热，默认用发布目录里的 LinqCode.exe
./scripts/measure-cold-start.ps1 -Runs 5

# 只复测、判断是否退化（超过基线 5% 退出码 1）
./scripts/measure-cold-start.ps1 -Runs 5 -Baseline artifacts/baseline/cold-start-mod10-baseline.json -NoLatest

# 隔离内核启动开销：同一批次数用 LINQCODE_MODULES_RUNTIME=legacy 重跑
./scripts/measure-cold-start.ps1 -Runs 5 -ModulesRuntime legacy
```

| 项 | 说明 |
|---|---|
| 计时口径 | 进程外计时：`Process.Start` → `MainWindowHandle != 0`（"可输入"再记 `WaitForInputIdle`） |
| 前置条件 | **必须先关掉正在运行的 Lp**。应用是单实例，第二个进程会立刻退出，测出来的是假数据 |
| 输出 | `artifacts/baseline/cold-start-<stamp>.json` 与 `cold-start-latest.json`；含 `median/p95/min/max`、`workingSetMb`、`legacy` 对照 |
| 门禁 | `median ≤ 基线 median × 1.05` 才算通过；不通过时退出码 1，便于挂到 CI |
| 正式基线 | `artifacts/baseline/cold-start-mod10-baseline.json`（2026-11-15：**905.7 ms**，p95 912 ms，n=5） |
| 注意 | 数字对机器负载敏感，同一台机器前后对比才有意义；换机器需重采基线并更新本表 |

---

## 6. 故障处置手册

| 现象 | 首选排查 | 处置 |
|---|---|---|
| 启动闪退 | `logs` 最新文件 + 崩溃转储 | 安全模式 `--safe-mode`（禁用插件、跳过更新） |
| 宿主反复重启 | 宿主日志、脚本内容 | 第二次失败后停止重启，提示“改为进程内运行”或修复脚本 |
| 结果区空白 | WebView2 Runtime 是否存在 | 自动降级文本视图，提示安装 Runtime |
| 数据库连不上 | 脱敏连接串、驱动版本、TLS 设置 | 驱动与服务器版本矩阵提示；不打印密码 |
| 更新后起不来 | `current` 指针、启动计数 | 自动回滚；仍失败则引导重装（数据保留） |
| 插件导致异常 | 插件状态与最近错误码 | 安全模式禁用全部插件，逐个启用定位 |
| 中文乱码 | 文件编码/BOM、系统区域设置 | 按格式规范检测编码；提示用户改用 UTF-8 |

**必须**：`--safe-mode` 与 `--reset-settings` 两个排障开关在 M7 交付，并在支持包中记录是否使用。

---

## 7. 发布检查单（M7 门禁）

- [ ] `dotnet build LinqCode.sln -warnaserror` 零警告；`dotnet test` 全绿；架构测试全绿
- [ ] 本地全流程验收通过（M2–M6 主路径，不含授权校验）
- [ ] 冷启动门禁：`measure-cold-start.ps1 -Baseline artifacts/baseline/cold-start-mod10-baseline.json` 通过（≤ 基线 +5%）
- [ ] 许可证：`--locked-mode` 还原通过；无禁止许可证；`NOTICE` 与 SBOM 已生成
- [ ] 安全：`AC-SEC-01~03/05` 通过；支持包脱敏抽查
- [ ] 安装包：干净机安装、启动、卸载；缺 WebView2 的引导路径
- [ ] 便携包：`portable.marker` 下不写 `%APPDATA%`
- [ ] 更新清单：两个前端的 `manifest-<前端>-<通道>.json` 都已产出；`release.ps1` 摘要的「更新清单」段与磁盘哈希一致；
      使用 GitHub 分发时已传 `-GitHubRepo`（清单内 URL 指向 `releases/download/v<版本>/`），清单与便携包已上传到同一 Release；
      私钥不在仓库里（`artifacts/update/keys/` 被忽略）
- [ ] 更新：正常升级、哈希失败拒绝、签名失败拒绝、连续启动失败回滚（`UpdateStartupGuard`）均有门禁或单测覆盖
- [ ] 版本：Release 标签 `v<version>`、程序集版本、更新清单三者一致
- [ ] 回滚方案：上一版本安装包与数据备份可用

---

## 8. 未定项（实施前确认）

| # | 事项 | 影响 | 当前默认 |
|---|---|---|---|
| 1 | 安装包工具：MSIX / Inno Setup / WiX | 打包脚本与签名流程 | 优先 MSIX，Inno 备选；许可证需登记 |
| 2 | 代码签名证书与时间戳服务 | 用户信任与 SmartScreen | 未定；未签名时发布说明需标注 |
| 3 | 更新清单托管位置 | 更新可用性 | 开源分发默认走 GitHub Releases（客户端只配 `githubRepo`）；企业/离线镜像仍可用 `manifestUrl` 覆盖 |
| 4 | 是否公开 beta 通道 | 发布节奏 | 先内部 beta，稳定后再开放 |
| 5 | 崩溃转储符号服务器 | 线上定位能力 | v1 仅本地符号包，不建服务 |

---

## 9. 验收

| ID | 验收项 | 判定 |
|---|---|---|
| AC-OPS-01 | 干净机安装 | 无 .NET/WebView2 的机器按引导完成安装并启动 |
| AC-OPS-02 | 升级保数据 | 升级后设置、最近文件、连接、脚本均保留 |
| AC-OPS-03 | 更新校验 | 篡改哈希或签名后拒绝更新，旧版仍可启动 |
| AC-OPS-04 | 启动失败回滚 | 人为让新版本启动失败，自动回退上一版本 |
| AC-OPS-05 | 便携模式 | 便携包运行后 `%APPDATA%`、`%LOCALAPPDATA%` 无新增 Lp 数据 |
| AC-OPS-06 | 支持包脱敏 | 支持包含版本/日志/插件清单，不含密码、Token、脚本正文 |
