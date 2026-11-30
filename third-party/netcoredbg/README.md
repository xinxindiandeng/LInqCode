# netcoredbg（调试后端）

Arc 与 WPF 前端的调试功能通过 DAP 驱动 [Samsung/netcoredbg](https://github.com/Samsung/netcoredbg)：
`NetCoreDbgLocator` 按「程序目录/netcoredbg/netcoredbg(`.exe`)」查找，`Directory.Build.targets`
的 `CopyNetCoreDbg` 按**本次发布的目标 RID** 从 `third-party/netcoredbg/<rid>/` 复制过去。

## 平台矩阵（固定版本 3.2.0-1092）

| RID | 官方产物 | 适配器 | 运行时 shim |
|---|---|---|---|
| `win-x64` | `netcoredbg-win64.zip` | `netcoredbg.exe` | `dbgshim.dll` |
| `linux-x64` | `netcoredbg-linux-amd64.tar.gz` | `netcoredbg`（0755） | `libdbgshim.so` |
| `linux-arm64` | `netcoredbg-linux-arm64.tar.gz` | `netcoredbg`（0755） | `libdbgshim.so` |
| `osx-arm64` | `netcoredbg-osx-arm64.zip` | `netcoredbg`（0755） | `libdbgshim.dylib` |
| `osx-x64` | **无** | — | 上游不发布 Intel Mac 构建，该平台调试功能如实不可用 |

`osx-x64` 不拿 arm64 顶替：架构不符只会在启动时以 `0x80004005` 失败，比「干脆没有」更难排查。
`LinqCode.Abstractions.Debugging.NetCoreDbgArtifact` 是这张表在 C# 侧的唯一副本（缺失文案、执行位检查都用它）。

## 获取

```powershell
pwsh scripts/fetch-netcoredbg.ps1                 # 只取宿主平台（默认）
pwsh scripts/fetch-netcoredbg.ps1 -Runtime all    # 四平台全取（约 36 MB，交叉发布用）
pwsh scripts/fetch-netcoredbg.ps1 -Runtime linux-x64,linux-arm64
pwsh scripts/fetch-netcoredbg.ps1 -Force          # 重新下载
```

脚本按 RID 建目录，解压后逐个校验适配器与 shim 是否存在，并在 Linux/macOS 上补 `chmod 755`；
macOS 包里的 `__MACOSX/._*` 资源叉会被过滤掉（否则包里白多 8 个 163 字节垃圾文件）。

目录布局：

```
third-party/netcoredbg/
  LICENSE              共用（官方压缩包都不带，脚本会补）
  win-x64/             netcoredbg.exe + dbgshim.dll + ManagedPart + Roslyn 4 件
  linux-x64/           netcoredbg + libdbgshim.so + …
  linux-arm64/         netcoredbg + libdbgshim.so + …
  osx-arm64/           netcoredbg + libdbgshim.dylib + …
```

二进制**不入库**（见 `.gitignore`）。压缩包 SHA-256 锚定在脚本的 `$pinned` 表里：

| 压缩包 | SHA-256 |
|---|---|
| `netcoredbg-win64.zip` | `3c410a45fa502415203a94fcb88654af65bf8e3dac158a5527a722e7a6b9274a` |
| `netcoredbg-linux-amd64.tar.gz` | `080eb3b2d2152465f599d3b33d1ee6e747794e11cc0a3773ec689f5e5f2c5afa` |
| `netcoredbg-linux-arm64.tar.gz` | `065ff49badec8a695dbea2de6ab6a330c774a191e426a217ab8cc05250627ccb` |
| `netcoredbg-osx-arm64.zip` | `f4fa33b3ff874910cc184b4bb3b9c56d0abdf5c6521cee0b144d7c6e4a6e59ea` |

缺失时构建只给警告，不阻塞编译；但调试会报「未找到 netcoredbg 调试适配器」，
文案里给出的下载包名与文件名按平台切换。

## 许可

MIT，Copyright (c) 2017 Samsung Electronics Co., LTD。发布包必须保留 `LICENSE`，
许可证台账见 `docs/LINQCode-依赖与许可证台账.md`。
