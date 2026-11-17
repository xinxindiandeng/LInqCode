# netcoredbg（调试后端）

Arc 与 WPF 前端的调试功能通过 DAP 驱动 [Samsung/netcoredbg](https://github.com/Samsung/netcoredbg)：
`NetCoreDbgLocator` 按 `程序目录\netcoredbg\netcoredbg.exe` 查找，`Directory.Build.targets`
在构建/发布后把本目录复制过去。

## 获取

二进制**不入库**，用脚本下载并校验哈希：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/fetch-netcoredbg.ps1
```

脚本固定版本 `3.2.0-1092`，SHA-256
`3c410a45fa502415203a94fcb88654af65bf8e3dac158a5527a722e7a6b9274a`，
先试镜像再试官方地址（部分网络无法直连 GitHub release CDN）。

目录里应包含：

| 文件 | 作用 |
|---|---|
| `netcoredbg.exe` | DAP 适配器本体 |
| `dbgshim.dll` | 启动目标进程所需的运行时 shim |
| `ManagedPart.dll` | 托管侧求值组件 |
| `Microsoft.CodeAnalysis*.dll` | 表达式求值用的 Roslyn |
| `LICENSE` | MIT 许可证（官方 zip 未带，由脚本单独下载） |

缺失时构建只给警告，不阻塞编译；但调试会报「未找到 netcoredbg 调试适配器」。

## 许可

MIT，Copyright (c) 2017 Samsung Electronics Co., LTD。发布包必须保留 `LICENSE`，
许可证台账见 `docs/LINQPad复刻-依赖与许可证台账.md`。
