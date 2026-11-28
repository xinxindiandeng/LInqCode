# 参考LinqPad：文件格式与配置规范

> 配套文档：
> [开发架构文档](LINQCode开发架构文档.md) ·
> [阶段功能与验收标准](LINQCode-阶段功能与验收标准.md) ·
> [编程与架构规范](LINQCode-编程与架构规范.md)
> 版本：v1.0
> 定位：M0 冻结、M1 实现的**契约级输入**。本文件定义磁盘上所有持久化格式，避免实现期各自发挥。

---

## 0. 总原则

| # | 原则 | 说明 |
|---|---|---|
| 1 | 向前兼容 | 读旧文件必须成功；未知元素/字段**原样保留**，不得丢弃 |
| 2 | 原子写 | 先写 `*.tmp`，`Flush` + 原子替换；禁止原地覆盖 |
| 3 | 保留原貌 | 编码、BOM、换行符按读入时保存；不做全局归一化 |
| 4 | 显式版本 | 每个自研格式带 `version`；无版本视为 `1` |
| 5 | 不存明文密钥 | 密码只存引用（`secret://`），真实值在平台密码库 |
| 6 | 失败不损坏 | 解析失败时保留原文件，提示行号/字段，不自动改写 |
| 7 | 大小上限 | 单文件读取上限 50 MB；超限拒绝并提示，不 OOM |

**通用原子写**：

```text
Write(path):
  tmp = path + ".tmp"
  write(tmp, bytes)
  flush(tmp)
  File.Replace(tmp, path, backup: path + ".bak")   // 或 Move(tmp, path, overwrite: true)
```

---

## 1. `.linq` 查询文件

### 1.1 结构

```
[可选 BOM] <Query Kind="Expression">           ← XML 头，单行或多行
  <Reference>...</Reference>                     ← 0..N
  ...
</Query>
                                            ← 空行分隔（读取时忽略）
[脚本正文：原始代码文本]
```

- 头部是**独立 XML 片段**，不是 XML 文档：无 XML 声明、无编码声明。
- 根元素名不参与语义（参考程序同时存在 `<query>` 与 `<Query>`），**读取时忽略根元素名**。
- `Kind` 属性名大小写敏感，值大小写不敏感（`Enum.Parse(..., ignoreCase: true)`）。
- 正文从头部结束标签之后开始；首个空行不属于正文内容。
- 无头部文件按 `Kind=Expression` 处理，正文全文生效。

### 1.2 `Kind` 取值

| 值 | 语义 | v1 |
|---|---|---|
| `Expression` | 单表达式，自动 Dump 结果 | 是 |
| `Statements` | 语句块 | 是 |
| `Program` | 完整程序（含 `Main` 或顶级语句） | 是 |
| `SQL` | SQL 脚本 | 是 |
| `VBExpression` / `VBStatements` / `VBProgram` | VB 形态 | 否（v2） |
| 其它/缺失 | 按 `Expression` 处理并提示 | 是 |

### 1.3 头部元素（v1 读写全集）

| 元素 | 出现 | 类型 | 默认 | 语义 |
|---|---|---|---|---|
| `Kind`（属性） | 0..1 | 字符串 | `Expression` | 查询种类 |
| `Name` | 0..1 | 字符串 | 文件名 | 显示名 |
| `Connection` | 0..1 | 复合 | 无 | 连接引用，结构见 1.4 |
| `Reference` | 0..N | 路径 | 无 | 程序集引用；`<RuntimeDirectory>` 前缀表示运行时目录相对路径 |
| `GACReference` | 0..N | 字符串 | 无 | GAC 引用（仅 Windows，v1 读取保留、不解析） |
| `NuGetReference` | 0..N | 包引用 | 无 | 格式 `Id` 或 `Id,Version`；带版本时按精确版本还原 |
| `Namespace` | 0..N | 字符串 | 无 | 追加命名空间；支持 `Alias = Full.Name` |
| `RemoveNamespace` | 0..N | 字符串 | 无 | 从默认命名空间移除 |
| `IncludePredicateBuilder` | 0..1 | bool | `false` | 引入 PredicateBuilder |
| `IncludeUncapsulator` | 0..1 | bool | `true` | 默认开启；写 `false` 才记录 |
| `UseNoncollectibleLoadContext` | 0..1 | bool | `false` | 非可回收 ALC |
| `IncludeLinqToSql` | 0..1 | bool | `false` | 引入 L2S（v1 保留不实现） |
| `IncludeAspNet` | 0..1 | bool | `false` | 引入 ASP.NET 程序集 |
| `IncludeWinSDK` | 0..1 | bool | `false` | 引入 Windows SDK |
| `DisableMyExtensions` | 0..1 | bool | `false` | 不加载用户扩展 |
| `CopyLocal` | 0..1 | bool | `false` | 引用复制到输出 |
| `AutoDumpHeading` | 0..1 | bool | `false` | Dump 自动标题 |
| `CreateRuntimesFolder` | 0..1 | bool | `false` | 生成 runtimes 目录 |
| `RuntimeVersion` | 0..1 | 字符串 | 当前 | 指定运行时版本 |
| `TransactionIsolationLevel` | 0..1 | 枚举名 | 无 | 事务隔离级别 |
| `CommandLineArgs` | 0..1 | 字符串 | 空 | 传入脚本的参数 |
| `Output` | 0..1 | 字符串 | 无 | `DataGrids` 时以网格呈现 |
| 未知元素 | 0..N | 任意 | — | **原样保留**，写回时按原顺序追加 |

> 空值/默认值不写入：`bool=false` 除 `IncludeUncapsulator` 外省略；空集合省略；`Kind=Expression` 仍写入（参考程序总是写 `Kind`）。
> 未列出的元素（如 `AppConfig`、`Output` 的其它取值）一律按「未知元素」保留，v1 不解析、不改写。

### 1.4 `Connection` 子结构

```xml
<Connection>
  <ID>54bf9502-9daf-4093-88e8-7177c12aaaaa</ID>
  <Persist>true</Persist>
  <Driver Assembly="(internal)" PublicKeyToken="no-strong-name">LINQPad.Drivers.EFCore.DynamicDriver</Driver>
  <AttachFileName>&lt;ApplicationData&gt;\LinqCode\demo.sqlite</AttachFileName>
  <DisplayName>Demo database (SQLite)</DisplayName>
  <DriverData>
    <EFProvider>Microsoft.EntityFrameworkCore.Sqlite</EFProvider>
  </DriverData>
</Connection>
```

- `Driver` 文本为驱动类型全名；`Assembly`/`PublicKeyToken` 为可选属性。
- `DriverData` 为驱动私有键值，**按字符串字典透传**，未知键保留。
- 密码**不写入** `.linq`；连接串中的密码替换为 `secret://<connectionId>`。
- 路径中的 `<ApplicationData>` / `<LocalApplicationData>` / `<RuntimeDirectory>` 为占位符，读取时展开，写回时还原。

### 1.5 正文与保存

- 正文按原文本保存，不做格式化、不改缩进。
- 保存编码：沿用读入编码；新文件默认 UTF-8 无 BOM。
- 换行：沿用读入换行；新文件默认 `Environment.NewLine`。
- 保存前保留未知头部元素与原始顺序。

### 1.6 兼容与迁移

| 场景 | 处理 |
|---|---|
| 读取参考程序导出的 `.linq` | 支持；未实现的 `Kind`（VB）给只读提示，不允许静默改写 |
| 读取到未知头部元素 | 原样保留，提示一次「含未识别设置」 |
| 头部 XML 损坏 | 抛 `QueryParseException`（含行/列），正文不覆盖 |
| 未来新增元素 | 旧版本读取时保留；新版本写入按需追加 |

### 1.7 验收（映射 AC-CORE-QM-*）

| ID | 验收项 | 判定 |
|---|---|---|
| FMT-LQ-01 | 往返保真 | 解析→写回后语义等价，未知元素与顺序保留 |
| FMT-LQ-02 | 根元素大小写 | `<query>` 与 `<Query>` 均正确解析 |
| FMT-LQ-03 | 默认值省略 | 默认 bool/空集合不写入（`Kind` 除外） |
| FMT-LQ-04 | 编码/换行 | UTF-8 BOM、CRLF 往返不变 |
| FMT-LQ-05 | 损坏头部 | 抛异常且原文件字节不变 |
| FMT-LQ-06 | 参考样例 | `samples/zip/**/*.linq` 全部可读，无异常 |

---

## 2. `settings.json`（自研）

路径：`%APPDATA%\LinqCode\settings.json`；便携模式：`<程序目录>\LinqCodeData\settings.json`。

> 改名兼容：首次启动时 `AppDataMigration.EnsureMigrated()` 会把旧的 `%APPDATA%\Lp`、`%LOCALAPPDATA%\Lp` 整目录迁移到 `LinqCode` 新路径（目标已存在或迁移失败则保留旧目录，不阻塞启动）。

```json
{
  "version": 1,
  "ui": { "culture": "zh-Hans", "theme": "system", "fontSize": 13, "restoreLayout": true },
  "editor": { "tabSize": 4, "useSpaces": true, "wordWrap": false, "showLineNumbers": true, "fontFamily": "Cascadia Mono" },
  "execution": { "isolation": "process", "softCancelMs": 2000, "hardCancelMs": 5000, "hostWarmCount": 1 },
  "results": { "maxRows": 10000, "maxStringLength": 1000000, "maxDepth": 20 },
  "files": { "autoSaveSeconds": 30, "recentLimit": 20 },
  "ai": { "enabled": false, "provider": "openai-compatible", "endpoint": "", "model": "", "keyRef": "secret://ai/default" },
  "updates": { "channel": "stable", "checkOnStart": true },
  "plugins": { "enabled": true, "requirePermissionConfirm": true }
}
```

| 约束 | 说明 |
|---|---|
| 未知键 | 保留，不删除 |
| 缺键 | 用默认值补齐，不回写（除非用户修改） |
| 损坏 | 备份为 `settings.json.bad-<时间戳>`，用默认值启动并提示 |
| 并发 | 单进程写；外部修改检测 mtime，冲突时提示 |
| 迁移 | `version` 小于当前时逐级迁移；迁移失败回滚备份 |
| 密钥 | 只允许 `secret://` 引用；出现疑似明文密钥立即脱敏并警告 |

**必须**：每个键有默认值、作用域（用户/机器/查询）、是否需重启，登记在下表。

| 键 | 默认 | 作用域 | 重启生效 |
|---|---|---|---|
| `ui.culture` | 系统 | 用户 | 是（v1） |
| `ui.theme` | `system` | 用户 | 否 |
| `editor.*` | 见示例 | 用户 | 否 |
| `execution.isolation` | `process` | 用户 | 是 |
| `execution.*CancelMs` | 2000/5000 | 用户 | 否 |
| `results.max*` | 见示例 | 用户 | 否 |
| `files.autoSaveSeconds` | 30 | 用户 | 否 |
| `ai.enabled` | `false` | 用户 | 否 |
| `ai.keyRef` | 空 | 用户 | 否 |
| `updates.channel` | `stable` | 机器 | 是 |
| `plugins.enabled` | `true` | 用户 | 是 |

**验收**：FMT-SET-01 损坏自恢复；FMT-SET-02 原子保存无半文件；FMT-SET-03 迁移可回滚；FMT-SET-04 明文密钥被脱敏。

---

## 3. 连接仓库 `connections.json`（自研，替代 `ConnectionsV2.xml`）

路径：`%APPDATA%\LinqCode\connections.json`。

```json
{
  "version": 1,
  "connections": [
    {
      "id": "54bf9502-9daf-4093-88e8-7177c12aaaaa",
      "name": "Demo (SQLite)",
      "driverId": "lp.efcore.sqlite",
      "driverVersion": "1.0",
      "connectionString": "Data Source=<ApplicationData>/LinqCode/demo.sqlite",
      "passwordRef": "secret://conn/54bf9502",
      "attachFile": null,
      "driverData": { "mapDates": "true" },
      "tags": ["demo"],
      "lastUsedAt": "2026-11-11T20:00:00+08:00"
    }
  ]
}
```

| 规则 | 说明 |
|---|---|
| `id` | 稳定不可变，`.linq` 的 `<ID>` 引用它 |
| `connectionString` | 允许含占位符；**禁止含密码** |
| `passwordRef` | 指向平台密码库；删除连接时同步删除密钥 |
| `driverData` | 字符串字典透传，未知键保留 |
| 导入 | 支持读取 `ConnectionsV2.xml`，一次性转换；失败逐条报告，不中断 |
| 导出 | 默认导出**脱敏版**（去 `passwordRef`）；显式选择才含引用 |

**验收**：FMT-CON-01 导入参考仓库成功；FMT-CON-02 导出无明文；FMT-CON-03 删除连接清理密钥。

---

## 4. 恢复快照与缓存

### 4.1 恢复快照

路径：`%LOCALAPPDATA%\LinqCode\Recovery\<queryId>.json`。

```json
{
  "version": 1,
  "queryId": "a1b2",
  "path": "C:\\work\\demo.linq",
  "savedAt": "2026-11-11T20:00:00+08:00",
  "header": "<Query Kind=\"Statements\">...</Query>",
  "text": "var x = 1;",
  "isDirty": true
}
```

- 每 `autoSaveSeconds` 写一次；字段级原子写。
- 启动时若快照 `isDirty=true` 且原文件 mtime 早于 `savedAt`，提示恢复。
- 恢复成功后删除快照；用户放弃时保留 7 天后清理。

### 4.2 编译缓存

路径：`%LOCALAPPDATA%\LinqCode\Cache\compile\<hash>\`。

```
<hash>/query.dll
<hash>/query.pdb
<hash>/meta.json     // 查询文本哈希、引用集合、编译选项、时间
```

- `hash` = 查询文本 + 引用集合 + 编译选项 + 编译器版本的稳定哈希。
- 缓存条目上限 500 MB，按最近使用淘汰。
- `meta.json` 损坏或缺失视为未命中，删除目录重建。

**验收**：FMT-REC-01 中断后可恢复；FMT-REC-02 缓存损坏自动重建；FMT-REC-03 超限淘汰。

---

## 5. 与其它格式的边界

| 文件 | 归属 | 说明 |
|---|---|---|
| `plugin.json` | [插件规范](LINQCode-插件规范.md) | 不在本文件重复定义 |
| `.xshd` 语法定义 | 编辑器 | M4 实现时补最小 schema，不复制参考 `.langdef` |
| `dict.json` / `.langdef` | 参考程序专有 | **不复用**；本地化用 `.resx` |
| 日志文件 | 诊断 | 结构化 JSON Lines，字段见规范「日志与可观测性」 |

---

## 6. 变更流程

1. 新增/修改格式字段 → 先改本文件并升 `version`。
2. 同步更新 `LinqCode.Core` 的 DTO 与 AC（`FMT-*` 或 `AC-CORE-*`）。
3. 提供「旧文件可读」测试样例；破坏性变更必须给迁移函数。
4. 未登记的字段不允许写入磁盘。
