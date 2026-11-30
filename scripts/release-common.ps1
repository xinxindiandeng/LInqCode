<#
.SYNOPSIS
发布流水线共用件：版本、体积口径、便携包、符号包、NOTICE、SBOM。

.DESCRIPTION
由 release.ps1、package-release.ps1（WPF）、package-arc.ps1（Avalonia）dot-source。
只放「两个前端口径必须一致」的东西 —— 版本解析、体积与文件数度量、符号断言、
zip 打包、合规文件、发布描述符。产品差异（门禁项、必需文件清单、体积上限）
留在各自脚本里。

共用的理由很实在：这些口径此前在两个脚本里各写一份，一次实测就发现口径漂移
（WPF 扣符号、Arc 不扣；WPF 有 SBOM、Arc 没有），而两边都是"发布"，不该有两套。
#>

function Resolve-LpVersion {
    <#
    .SYNOPSIS
    版本号以 Directory.Build.props 为唯一真相；显式传入（CI 标签）时优先。
    #>
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [string]$Version
    )

    if ($Version) { return $Version }

    $propsPath = Join-Path $RepoRoot 'Directory.Build.props'
    if (Test-Path $propsPath) {
        [xml]$props = Get-Content $propsPath -Raw
        $declared = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
        if ($declared) { return $declared }
    }
    return '0.0.0'
}

function Get-PayloadMetrics {
    <#
    .SYNOPSIS
    按「发布体积口径」度量一个目录：字节、MB、文件数、文件清单。
    .DESCRIPTION
    不加 -Force：隐藏文件不算进包体，避免把 .DS_Store / Thumbs.db 这类噪声算成负载。
    #>
    param([Parameter(Mandatory)][string]$Path)

    $files = @(Get-ChildItem -LiteralPath $Path -Recurse -File)
    $bytes = ($files | Measure-Object -Property Length -Sum).Sum
    if ($null -eq $bytes) { $bytes = 0 }

    return [pscustomobject]@{
        Path      = (Resolve-Path -LiteralPath $Path).Path
        Files     = $files
        FileCount = $files.Count
        Bytes     = [int64]$bytes
        SizeMb    = [Math]::Round($bytes / 1MB, 2)
    }
}

function Add-SymbolFindings {
    <#
    .SYNOPSIS
    用户包里不许有 *.pdb / *.xml。命中即登记为门禁错误。
    .DESCRIPTION
    原生符号（SkiaSharp 80.1 MB、HarfBuzzSharp 19.9 MB）不受 DebugType=None 管，
    这条是唯一能拦住它们的静态检查。
    #>
    # 两个参数都可能是空的（干净的包里既没有符号，也没有错误），
    # 缺 AllowEmptyCollection 时 PowerShell 会以「不能绑定空集合」直接失败。
    param(
        [Parameter(Mandatory)][AllowEmptyCollection()][object[]]$Files,
        [Parameter(Mandatory)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Errors
    )

    foreach ($file in $Files) {
        if ($file.Extension -in '.pdb', '.xml') {
            $Errors.Add("Unexpected symbol/doc file: $($file.FullName)")
        }
    }
}

function Get-FileSha256 {
    param([Parameter(Mandatory)][string]$Path)
    return (Get-FileHash -LiteralPath $Path -Algorithm SHA256).Hash.ToLowerInvariant()
}

function New-PortableZip {
    <#
    .SYNOPSIS
    把发布目录打成「解压即用」的便携 zip（zip 根就是程序目录，没有外层文件夹）。
    .DESCRIPTION
    不再保留一份未压缩的 staging 副本：那会让每个包在磁盘上多占一倍，而它唯一
    的用途是给压缩当输入。需要看解压布局时看 publish 目录即可。
    #>
    param(
        [Parameter(Mandatory)][string]$SourceDir,
        [Parameter(Mandatory)][string]$ZipPath
    )

    New-Item (Split-Path -Parent $ZipPath) -ItemType Directory -Force | Out-Null
    if (Test-Path $ZipPath) { Remove-Item $ZipPath -Force }
    Compress-Archive -Path (Join-Path $SourceDir '*') -DestinationPath $ZipPath -CompressionLevel Optimal

    $item = Get-Item $ZipPath
    return [pscustomobject]@{
        Kind   = 'portable-zip'
        Path   = $item.FullName
        Bytes  = $item.Length
        Sha256 = Get-FileSha256 $item.FullName
    }
}

function New-PortableTarGz {
    <#
    .SYNOPSIS
    把发布目录打成 .tar.gz，并**显式写入权限位**（exec 的文件 0755，其余 0644）。
    .DESCRIPTION
    Unix 包不能用 zip：zip 里没有可信的权限位（Compress-Archive 完全不写 Unix 外部属性），
    用户解压出来 apphost 与 netcoredbg 都是 0644，双击/命令行一跑就是 Permission denied。
    在 Linux/macOS 上构建时可以把源文件的模式读出来；在 Windows 上交叉打包时源文件根本没有
    模式可言——所以这里对「哪些文件必须可执行」用白名单显式指定，两种宿主产出的包一致。

    用 System.Formats.Tar（.NET 8+ 自带）而不是调 tar 命令：Windows 的 bsdtar 不接受
    --mode，写出来的条目权限是 000 或按 umask，等于没有；自己写条目才能保证 0755。

    形参 $Executables 是相对发布根的路径（如 LinqCode.Arc、netcoredbg/netcoredbg）。
    #>
    param(
        [Parameter(Mandatory)][string]$SourceDir,
        [Parameter(Mandatory)][string]$ArchivePath,
        [string[]]$Executables = @()
    )

    # 用类型字面量探测：它触发程序集按需加载；PSTypeName 只查「已加载」的，pwsh 7.6 里恒为 null
    # （实测：同一句 $null = [System.Formats.Tar.TarWriter] 成功，PSTypeName 却返回空）。
    $hasTar = $true
    try { $null = [System.Formats.Tar.TarWriter] } catch { $hasTar = $false }
    if (-not $hasTar) {
        throw 'System.Formats.Tar is unavailable (PowerShell 5.1 on .NET Framework). Use pwsh 7+ to package Linux/macOS payloads.'
    }

    New-Item (Split-Path -Parent $ArchivePath) -ItemType Directory -Force | Out-Null
    if (Test-Path $ArchivePath) { Remove-Item $ArchivePath -Force }

    $root = (Resolve-Path -LiteralPath $SourceDir).Path.TrimEnd('\', '/')
    $execSet = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
    foreach ($name in $Executables) { [void]$execSet.Add($name.Replace('\', '/')) }

    # 493 = 0755，420 = 0644；UnixFileMode 是 flags 枚举，直接按数值构造最不容易写错。
    $modeExec = [System.IO.UnixFileMode]493
    $modePlain = [System.IO.UnixFileMode]420

    $entries = @(Get-ChildItem -LiteralPath $root -Recurse -Force | Sort-Object FullName)
    $stream = [System.IO.File]::Create($ArchivePath)
    try {
        $gzip = [System.IO.Compression.GZipStream]::new($stream, [System.IO.Compression.CompressionLevel]::Optimal)
        try {
            $writer = [System.Formats.Tar.TarWriter]::new($gzip, $false)
            try {
                foreach ($item in $entries) {
                    $relative = $item.FullName.Substring($root.Length).TrimStart('\', '/').Replace('\', '/')
                    if (-not $relative) { continue }

                    if ($item.PSIsContainer) {
                        $entry = [System.Formats.Tar.PaxTarEntry]::new(
                            [System.Formats.Tar.TarEntryType]::Directory, $relative + '/')
                        # 目录必须带 x 位，否则解压后进不去。
                        $entry.Mode = $modeExec
                    }
                    else {
                        $entry = [System.Formats.Tar.PaxTarEntry]::new(
                            [System.Formats.Tar.TarEntryType]::RegularFile, $relative)
                        $entry.Mode = if ($execSet.Contains($relative)) { $modeExec } else { $modePlain }
                        $entry.DataStream = [System.IO.File]::OpenRead($item.FullName)
                    }

                    $entry.ModificationTime = $item.LastWriteTimeUtc
                    $writer.WriteEntry($entry)
                    if ($entry.DataStream) { $entry.DataStream.Dispose() }
                }
            }
            finally { $writer.Dispose() }
        }
        finally { $gzip.Dispose() }
    }
    finally { $stream.Dispose() }

    $item = Get-Item $ArchivePath
    return [pscustomobject]@{
        Kind   = 'portable-targz'
        Path   = $item.FullName
        Bytes  = $item.Length
        Sha256 = Get-FileSha256 $item.FullName
    }
}

function Get-TarGzEntryMode {
    <#
    .SYNOPSIS
    读回 .tar.gz 的条目权限位（名字 → 八进制模式），用于给「包里的可执行位」上闸。
    .DESCRIPTION
    光看源目录不够：源目录在 Windows 上没有模式，真正决定用户能否运行的是**归档里**的模式。
    所以门禁只查归档，不查目录。
    #>
    param([Parameter(Mandatory)][string]$ArchivePath)

    $result = @{}
    $stream = [System.IO.File]::OpenRead($ArchivePath)
    try {
        $gzip = [System.IO.Compression.GZipStream]::new($stream, [System.IO.Compression.CompressionMode]::Decompress)
        try {
            # 构造签名只有 (Stream, bool leaveOpen)：.NET 10 里带 TarEntryFormat 的重载已被移除。
            $reader = [System.Formats.Tar.TarReader]::new($gzip, $false)
            try {
                while ($null -ne ($entry = $reader.GetNextEntry())) {
                    # 读取后必须把数据流读空，否则下一条目解析会错位。
                    if ($entry.DataStream) { $entry.DataStream.CopyTo([System.IO.Stream]::Null) }
                    $result[$entry.Name.TrimEnd('/')] = [int]$entry.Mode
                }
            }
            finally { $reader.Dispose() }
        }
        finally { $gzip.Dispose() }
    }
    finally { $stream.Dispose() }

    return $result
}

function Test-UnixArchiveModes {
    <#
    .SYNOPSIS
    断言归档里指定的几个文件带执行位（0o111）。
    .DESCRIPTION
    只查「必须可执行」的那几个：apphost、检查宿主、调试适配器。少一个执行位，
    用户看到的都是同一句「无法启动」。
    #>
    param(
        [Parameter(Mandatory)][string]$ArchivePath,
        [Parameter(Mandatory)][AllowEmptyCollection()][string[]]$Required,
        [Parameter(Mandatory)][AllowEmptyCollection()][System.Collections.Generic.List[string]]$Errors
    )

    $modes = Get-TarGzEntryMode -ArchivePath $ArchivePath
    foreach ($name in $Required) {
        $key = $name.Replace('\', '/')
        if (-not $modes.ContainsKey($key)) {
            $Errors.Add("Unix archive is missing $key")
            continue
        }
        if (($modes[$key] -band 0x49) -ne 0x49) {
            $Errors.Add(("Unix archive entry $key has mode {0} (expected 0755, needs the executable bit)" -f [Convert]::ToString($modes[$key], 8)))
        }
    }
}

function New-SymbolBundle {
    <#
    .SYNOPSIS
    为发布负载收托管符号，单独成包（不随用户包分发）。
    .DESCRIPTION
    按负载里的每个 *.dll 反查 pdb，而不是「拷某个目录下的全部 pdb」：
      * 单个工程的 bin 目录收不齐依赖的符号（实测 LinqCode.App 的 bin 有 104 个 dll、1 个 pdb），
        旧写法只按 pivot 扫 artifacts/bin 又会把测试工程的 pdb 一起装进去；
      * 反查得到的集合正好等于「发出去的程序集」，一个不多一个不少。
    目录结构按负载的相对路径保留，避免 zh-Hans 下的资源 pdb 与根目录同名互相覆盖。
    #>
    param(
        [Parameter(Mandatory)][string]$PayloadDir,
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string]$OutDir,
        [string]$Configuration = 'Release'
    )

    $binRoot = Join-Path $RepoRoot 'artifacts\bin'
    if (-not (Test-Path $binRoot)) { return $null }

    # artifacts\bin 下 Debug 与 Release 两套 pdb 并存，按名字取第一个可能拿到错配置的符号。
    # 先按「配置+RID 转折 > 仅配置转折 > 其他」排序，再按写入时间兜底。
    $candidates = foreach ($pdb in @(Get-ChildItem -LiteralPath $binRoot -Recurse -File -Filter *.pdb)) {
        $score = 0
        if ($pdb.FullName -match "\\$([regex]::Escape($Configuration))_") { $score = 2 }
        elseif ($pdb.FullName -match "\\$([regex]::Escape($Configuration))\\") { $score = 1 }
        [pscustomobject]@{ Name = $pdb.Name; FullName = $pdb.FullName; Score = $score; Written = $pdb.LastWriteTimeUtc }
    }

    $index = @{}
    foreach ($candidate in @($candidates | Sort-Object -Property Score, Written -Descending)) {
        $key = $candidate.Name.ToLowerInvariant()
        if (-not $index.ContainsKey($key)) { $index[$key] = $candidate.FullName }
    }

    if (Test-Path $OutDir) { Remove-Item $OutDir -Recurse -Force }
    New-Item $OutDir -ItemType Directory -Force | Out-Null

    $count = 0
    foreach ($dll in @(Get-ChildItem -LiteralPath $PayloadDir -Recurse -File -Filter *.dll)) {
        # 只收托管程序集：原生库（libSkiaSharp、av_libglesv2 …）的 pdb 是从 NuGet 包里
        # 顺手带出来的副本，在不在 artifacts/bin 取决于有没有构建过测试工程 —— 会让符号包
        # 大小在 1.6 MB 和 101 MB 之间跳（实测）。GetAssemblyName 只读元数据、不加载程序集，
        # 原生 DLL 会抛 BadImageFormatException，正好当过滤器。
        try { [void][System.Reflection.AssemblyName]::GetAssemblyName($dll.FullName) }
        catch { continue }

        $pdbName = [System.IO.Path]::GetFileNameWithoutExtension($dll.Name) + '.pdb'
        $key = $pdbName.ToLowerInvariant()
        if (-not $index.ContainsKey($key)) { continue }

        $relative = $dll.FullName.Substring($PayloadDir.Length).TrimStart('\', '/')
        $destination = Join-Path $OutDir ([System.IO.Path]::ChangeExtension($relative, '.pdb'))
        New-Item (Split-Path -Parent $destination) -ItemType Directory -Force | Out-Null
        Copy-Item $index[$key] $destination -Force
        $count++
    }

    return [pscustomobject]@{ Kind = 'symbols'; Path = $OutDir; Files = $count }
}

function New-SampleLibraryZip {
    <#
    .SYNOPSIS
    转换示例库单独成包，解压到安装根目录即可启用 samples/<分类>。
    .DESCRIPTION
    直接用 ZipFile 逐条写条目，不再「先拷到 staging 目录、再压缩、再删 staging」：
    那套写法每跑一次要多拷 337 个文件，而 staging 的删除偶尔失败（实测留下过 1 MB 的
    残留目录，且 finally 没报错，属于看不见的垃圾）。写条目既省一次拷贝，也不产生中间物。

    zip 内的路径统一是 samples/<分类>/<文件>，与完整包的布局一致。
    #>
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$OutRoot
    )

    $source = Join-Path $RepoRoot 'samples\示例库'
    if (-not (Test-Path $source)) { return $null }

    New-Item $OutRoot -ItemType Directory -Force | Out-Null
    $zip = Join-Path $OutRoot "LinqCode-$Version-sample-library.zip"
    if (Test-Path $zip) { Remove-Item $zip -Force }

    $sourceRoot = (Resolve-Path -LiteralPath $source).Path
    $archive = [System.IO.Compression.ZipFile]::Open($zip, [System.IO.Compression.ZipArchiveMode]::Create)
    try {
        foreach ($file in @(Get-ChildItem -LiteralPath $sourceRoot -Recurse -File)) {
            $relative = $file.FullName.Substring($sourceRoot.Length).TrimStart('\', '/').Replace('\', '/')
            [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile(
                $archive, $file.FullName, "samples/$relative",
                [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
        }
    }
    finally {
        $archive.Dispose()
    }

    return [pscustomobject]@{
        Kind   = 'sample-library-zip'
        Path   = $zip
        Bytes  = (Get-Item $zip).Length
        Sha256 = Get-FileSha256 $zip
    }
}

function Write-NoticeFile {
    <#
    .SYNOPSIS
    生成随包分发的 NOTICE.txt（第三方组件清单的入口，不是完整台账）。
    #>
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][string]$Product,
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string[]]$Components,
        [string]$Footer
    )

    $lines = @(
        "$Product $Version",
        '',
        'This package includes third-party components. See docs/LINQPad复刻-依赖与许可证台账.md',
        'for the full ledger. Key components:'
    )
    $lines += $Components
    if ($Footer) {
        $lines += ''
        $lines += $Footer
    }

    Set-Content -Path $Path -Value ($lines -join "`r`n") -Encoding UTF8
}

function Resolve-ProjectAssets {
    <#
    .SYNOPSIS
    找工程最近一次的 project.assets.json（ArtifactsPath 会让路径带配置/RID 转折）。
    #>
    param(
        [Parameter(Mandatory)][string]$RepoRoot,
        [Parameter(Mandatory)][string]$Project
    )

    $dir = Join-Path $RepoRoot "artifacts\obj\$Project"
    if (-not (Test-Path $dir)) { return $null }
    return Get-ChildItem $dir -Recurse -Filter project.assets.json |
        Sort-Object LastWriteTime -Descending |
        Select-Object -First 1 -ExpandProperty FullName
}

function Write-SpdxSbom {
    <#
    .SYNOPSIS
    按 SPDX-2.3 输出依赖清单（包名 + 版本，取自还原后的 assets 文件）。
    #>
    param(
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$OutFile,
        [string]$AssetsPath
    )

    $packages = @()
    if ($AssetsPath -and (Test-Path $AssetsPath)) {
        $json = Get-Content $AssetsPath -Raw | ConvertFrom-Json
        $packages = @($json.libraries.PSObject.Properties.Name |
            Where-Object { $_ -match '/' } |
            ForEach-Object {
                $parts = $_ -split '/', 2
                [pscustomobject]@{ name = $parts[0]; versionInfo = $parts[1] }
            } |
            Sort-Object name, versionInfo -Unique)
    }

    $spdx = [ordered]@{
        spdxVersion       = 'SPDX-2.3'
        name              = "$Name-$Version"
        documentNamespace = "https://lp.local/sbom/$Name-$Version"
        packages          = @($packages | ForEach-Object {
            [ordered]@{
                name        = $_.name
                versionInfo = $_.versionInfo
                SPDXID      = 'SPDXRef-Package-' + ($_.name -replace '[^A-Za-z0-9-]', '-')
            }
        })
    }

    New-Item (Split-Path -Parent $OutFile) -ItemType Directory -Force | Out-Null
    $spdx | ConvertTo-Json -Depth 4 | Set-Content $OutFile -Encoding UTF8
    return $packages.Count
}

function Write-ReleaseDescriptor {
    <#
    .SYNOPSIS
    写一个前端本次发布的机器可读描述（release.ps1 据此聚合总清单）。
    .DESCRIPTION
    失败路径也会写（status=failed + errors），否则 CI 只能看到"脚本抛异常"，
    看不到到底哪一条门禁挂了。
    #>
    param(
        [Parameter(Mandatory)][string]$Path,
        [Parameter(Mandatory)][System.Collections.IDictionary]$Descriptor
    )

    New-Item (Split-Path -Parent $Path) -ItemType Directory -Force | Out-Null
    $Descriptor | ConvertTo-Json -Depth 6 | Set-Content $Path -Encoding UTF8
}

# ---------------------------------------------------------------------------
# 更新清单
#
# 客户端（LinqCode.Core.Updates）与脚本必须生成**逐字节相同**的签名负载，否则清单
# 永远验不过。负载格式见 UpdateManifestSignature 的注释：
#   lp-update-manifest-v2\n<len>:<value>\n × 8（version/channel/url/sha256/notes/minVersion/publishedAt/expiresAt）
# 长度按 UTF-16 码元（C# 的 string.Length == PowerShell 的 .Length），\r 两端都剔除。
# 改格式必须同时改两边 + 升级前缀，并把 Core 的 SignedPayloadHasStableLayout 一起改。
# ---------------------------------------------------------------------------

function Get-UpdateSigningKey {
    <#
    .SYNOPSIS
    取（或首次生成）更新清单的签名密钥对。
    .DESCRIPTION
    私钥只留在 artifacts/update/keys 下（已在 .gitignore 里），公钥随包分发。
    真实发布必须把私钥放进密钥库；CI 用测试密钥即可，两者机制相同。
    #>
    param([Parameter(Mandatory)][string]$KeysDir)

    $privatePath = Join-Path $KeysDir 'update-private.pem'
    New-Item $KeysDir -ItemType Directory -Force | Out-Null

    if (Test-Path $privatePath) {
        $pem = [System.IO.File]::ReadAllText($privatePath)
        $key = [System.Security.Cryptography.ECDsa]::Create()
        $key.ImportFromPem($pem)
    }
    else {
        $key = [System.Security.Cryptography.ECDsa]::Create([System.Security.Cryptography.ECCurve+NamedCurves]::nistP256)
        [System.IO.File]::WriteAllText($privatePath, $key.ExportPkcs8PrivateKeyPem(), [System.Text.UTF8Encoding]::new($false))
    }

    try {
        return [pscustomobject]@{
            PrivateKeyPem = [System.IO.File]::ReadAllText($privatePath)
            PublicKeyPem  = $key.ExportSubjectPublicKeyInfoPem()
            PrivateKeyPath = $privatePath
        }
    }
    finally {
        $key.Dispose()
    }
}

function Write-UpdatePublicKey {
    <#
    .SYNOPSIS
    把更新公钥写进发布目录（客户端默认从程序目录读 update-public-key.pem）。
    .DESCRIPTION
    必须写成无 BOM 的 UTF-8：ImportFromPem 遇到 BOM 会把它当成 PEM 正文的一部分。
    #>
    param(
        [Parameter(Mandatory)][string]$PublicKeyPem,
        [Parameter(Mandatory)][string]$TargetDirectory
    )

    $path = Join-Path $TargetDirectory 'update-public-key.pem'
    [System.IO.File]::WriteAllText($path, $PublicKeyPem, [System.Text.UTF8Encoding]::new($false))
    return $path
}

function Format-UpdateField {
    <#
    .SYNOPSIS
    负载里的一个字段：<UTF-16 长度>:<值>\n。长度前缀让 notes 里的换行不再有歧义。
    #>
    param([string]$Value)

    $normalized = ($Value ?? '') -replace "`r", ''
    return ([string]$normalized.Length) + ':' + $normalized + "`n"
}

function New-UpdateManifest {
    <#
    .SYNOPSIS
    生成并签名更新清单，返回清单对象与路径。
    .DESCRIPTION
    -PackagePath 是已经打好的便携 zip：清单里的 sha256 必须是**这个文件**的哈希，
    否则客户端下载后哈希校验必然失败。
    #>
    param(
        [Parameter(Mandatory)][string]$Version,
        [Parameter(Mandatory)][string]$Channel,
        [Parameter(Mandatory)][string]$PackagePath,
        [Parameter(Mandatory)][string]$UpdateBaseUrl,
        [Parameter(Mandatory)][string]$PrivateKeyPem,
        [Parameter(Mandatory)][string]$OutFile,
        [string]$GitHubRepo,
        [string]$Notes = '',
        [string]$MinVersion,
        [ValidateRange(1, 3650)][int]$ValidDays = 30
    )

    if (-not (Test-Path $PackagePath)) { throw "Package not found: $PackagePath" }

    $sha256 = (Get-FileHash $PackagePath -Algorithm SHA256).Hash.ToLowerInvariant()
    $fileName = Split-Path -Leaf $PackagePath
    if ($GitHubRepo) {
        # 开源发布走 GitHub Releases：标签固定 v<版本>，包作为该 Release 的资产上传。
        if ($GitHubRepo -notmatch '^[A-Za-z0-9._-]+/[A-Za-z0-9._-]+$') {
            throw "GitHubRepo must be owner/repo: $GitHubRepo"
        }
        $url = "https://github.com/$GitHubRepo/releases/download/v$Version/$fileName"
    }
    else {
        $url = ($UpdateBaseUrl.TrimEnd('/')) + '/' + $Channel + '/' + $fileName
    }

    $now = (Get-Date).ToUniversalTime()
    $publishedAt = $now.ToString('o')
    $expiresAt = $now.AddDays($ValidDays).ToString('o')

    $payload = 'lp-update-manifest-v2' + "`n" +
        (Format-UpdateField $Version) +
        (Format-UpdateField $Channel) +
        (Format-UpdateField $url) +
        (Format-UpdateField $sha256) +
        (Format-UpdateField $Notes) +
        (Format-UpdateField ($MinVersion ?? '')) +
        (Format-UpdateField $publishedAt) +
        (Format-UpdateField $expiresAt)

    $key = [System.Security.Cryptography.ECDsa]::Create()
    try {
        $key.ImportFromPem($PrivateKeyPem)
        $signature = $key.SignData([System.Text.Encoding]::UTF8.GetBytes($payload),
            [System.Security.Cryptography.HashAlgorithmName]::SHA256)
    }
    finally {
        $key.Dispose()
    }

    $manifest = [ordered]@{
        version    = $Version
        channel    = $Channel
        url        = $url
        sha256     = $sha256
        signature  = [Convert]::ToBase64String($signature)
        notes      = $Notes
        minVersion = $(if ($MinVersion) { $MinVersion } else { $null })
        publishedAt = $publishedAt
        expiresAt   = $expiresAt
    }

    New-Item (Split-Path -Parent $OutFile) -ItemType Directory -Force | Out-Null
    $manifest | ConvertTo-Json -Depth 4 | Set-Content $OutFile -Encoding UTF8

    return [pscustomobject]@{
        Kind   = 'update-manifest'
        Path   = $OutFile
        Bytes  = (Get-Item $OutFile).Length
        Sha256 = (Get-FileHash $OutFile -Algorithm SHA256).Hash.ToLowerInvariant()
        Url    = $url
    }
}

function Test-UpdateManifestGate {
    <#
    .SYNOPSIS
    用发布产物自己的 --update-check 验一遍清单，并证明「篡改后必红」。
    .DESCRIPTION
    只验真清单不够：验签代码写错时它照样返回 0。这里再拷一份、改掉一个字符，
    如果仍返回 0，说明签名根本没生效 —— 那才是真正要拦住的情况。
    #>
    param(
        [Parameter(Mandatory)][string]$ExePath,
        [Parameter(Mandatory)][string]$ManifestPath,
        [Parameter(Mandatory)][string]$PackagePath,
        [Parameter(Mandatory)][string]$PublicKeyPath,
        [Parameter(Mandatory)][string]$CurrentVersion,
        [Parameter(Mandatory)][string]$Channel,
        [Parameter(Mandatory)][string]$WorkDir
    )

    $findings = [System.Collections.Generic.List[string]]::new()
    New-Item $WorkDir -ItemType Directory -Force | Out-Null

    $passReport = Join-Path $WorkDir 'update-check-pass.txt'
    $passExit = Invoke-UpdateCheck -ExePath $ExePath -Arguments @(
        '--update-check', $ManifestPath, '--package', $PackagePath, '--public-key', $PublicKeyPath,
        '--current', $CurrentVersion, '--channel', $Channel, '--out', $passReport)
    if ($passExit -ne 0) {
        $detail = if (Test-Path $passReport) { (Get-Content $passReport -Raw).Trim() } else { '（无报告）' }
        $findings.Add("Update manifest rejected by the shipped client: $detail")
    }

    # 篡改：改动 notes 的一个字符。签名覆盖 notes，所以必然验签失败。
    $tamperedPath = Join-Path $WorkDir 'update-check-tampered.json'
    # PS 7.5+ 的 ConvertFrom-Json 会把 ISO 时间串自动转成 DateTime，[string] 再转回来就是
    # 本地化格式，签名负载逐字节不一致。这里固定按字符串读，和 C# 侧保持一致。
    $tampered = Get-Content $ManifestPath -Raw | ConvertFrom-Json -DateKind String
    $tampered.notes = "$($tampered.notes)×"
    $tampered | ConvertTo-Json -Depth 4 | Set-Content $tamperedPath -Encoding UTF8

    $tamperReport = Join-Path $WorkDir 'update-check-tampered.txt'
    $tamperExit = Invoke-UpdateCheck -ExePath $ExePath -Arguments @(
        '--update-check', $tamperedPath, '--public-key', $PublicKeyPath,
        '--current', $CurrentVersion, '--channel', $Channel, '--out', $tamperReport)
    if ($tamperExit -eq 0) {
        $findings.Add('Tampered manifest was accepted: signature verification is not in effect.')
    }

    return $findings
}

function Invoke-UpdateCheck {
    <#
    .SYNOPSIS
    跑一次 --update-check 并返回退出码。
    .DESCRIPTION
    两个前端都是 WinExe：& 调用不会等进程结束，$LASTEXITCODE 也不可靠，
    必须 Start-Process -Wait -PassThru。路径逐个加引号，避免带空格的安装路径踩坑。
    #>
    param(
        [Parameter(Mandatory)][string]$ExePath,
        [Parameter(Mandatory)][string[]]$Arguments
    )

    $quoted = foreach ($argument in $Arguments) {
        if ($argument.StartsWith('--', [System.StringComparison]::Ordinal)) { $argument }
        else { '"' + $argument + '"' }
    }

    $process = Start-Process -FilePath $ExePath -ArgumentList $quoted -Wait -PassThru -NoNewWindow
    return $process.ExitCode
}

function Assert-UpdateManifestSignature {
    <#
    .SYNOPSIS
    在脚本侧独立验一次清单签名（WPF 前端的门禁用）。
    .DESCRIPTION
    Arc 前端用发布产物自己的 --update-check（C# 实现）验签；WPF 是 WPF 界面程序，
    不值得为一次门禁加命令行入口，所以这里用 PowerShell 独立实现一遍。
    两份实现互证：任何一边把负载格式写错，另一边的清单就验不过。
    #>
    param(
        [Parameter(Mandatory)][string]$ManifestPath,
        [Parameter(Mandatory)][string]$PublicKeyPath
    )

    if (-not (Test-Path $ManifestPath)) { return 'Update manifest was not produced.' }
    if (-not (Test-Path $PublicKeyPath)) { return "Update public key missing: $PublicKeyPath" }

    # 同 Test-UpdateManifestGate：时间字段必须按字符串读，否则签名负载被本地化格式污染。
    $manifest = Get-Content $ManifestPath -Raw | ConvertFrom-Json -DateKind String
    $payload = 'lp-update-manifest-v2' + "`n" +
        (Format-UpdateField ([string]$manifest.version)) +
        (Format-UpdateField ([string]$manifest.channel)) +
        (Format-UpdateField ([string]$manifest.url)) +
        (Format-UpdateField ([string]$manifest.sha256)) +
        (Format-UpdateField ([string]$manifest.notes)) +
        (Format-UpdateField ([string]$manifest.minVersion)) +
        (Format-UpdateField ([string]$manifest.publishedAt)) +
        (Format-UpdateField ([string]$manifest.expiresAt))

    $key = [System.Security.Cryptography.ECDsa]::Create()
    try {
        $key.ImportFromPem([System.IO.File]::ReadAllText($PublicKeyPath))
        $signature = [Convert]::FromBase64String([string]$manifest.signature)
        $expected = $key.KeySize / 8 * 2
        if ($signature.Length -ne $expected) {
            return "Update manifest signature is $($signature.Length) bytes (expected $expected)."
        }

        if (-not $key.VerifyData([System.Text.Encoding]::UTF8.GetBytes($payload), $signature,
                [System.Security.Cryptography.HashAlgorithmName]::SHA256)) {
            return 'Update manifest signature does not match its content.'
        }
    }
    catch {
        return "Update manifest signature check failed: $($_.Exception.Message)"
    }
    finally {
        $key.Dispose()
    }

    # 篡改自检：改动一个字符必须验不过，否则等于没有签名。
    $tampered = $manifest.PSObject.Copy()
    $tampered.notes = "$($manifest.notes)×"
    $tamperedPayload = 'lp-update-manifest-v2' + "`n" +
        (Format-UpdateField ([string]$tampered.version)) +
        (Format-UpdateField ([string]$tampered.channel)) +
        (Format-UpdateField ([string]$tampered.url)) +
        (Format-UpdateField ([string]$tampered.sha256)) +
        (Format-UpdateField ([string]$tampered.notes)) +
        (Format-UpdateField ([string]$tampered.minVersion)) +
        (Format-UpdateField ([string]$tampered.publishedAt)) +
        (Format-UpdateField ([string]$tampered.expiresAt))

    $key = [System.Security.Cryptography.ECDsa]::Create()
    try {
        $key.ImportFromPem([System.IO.File]::ReadAllText($PublicKeyPath))
        $signature = [Convert]::FromBase64String([string]$manifest.signature)
        if ($key.VerifyData([System.Text.Encoding]::UTF8.GetBytes($tamperedPayload), $signature,
                [System.Security.Cryptography.HashAlgorithmName]::SHA256)) {
            return 'Tampered manifest was accepted: signature verification is not in effect.'
        }
    }
    finally {
        $key.Dispose()
    }

    return $null
}
