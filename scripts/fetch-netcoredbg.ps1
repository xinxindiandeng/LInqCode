<#
.SYNOPSIS
    Downloads the netcoredbg debug adapter for one or more target platforms.

.DESCRIPTION
    The binaries are not committed to the repository. This script pins a release,
    verifies the SHA-256 of every archive, and extracts it into
    third-party/netcoredbg/<rid>/ so that Directory.Build.targets can copy the
    right one into the output folder for the RID being built.

    Layout (one directory per platform, because the adapter is a native binary):

        third-party/netcoredbg/
          LICENSE                 shared, MIT
          netcoredbg.exe ...      legacy flat Windows layout, still understood
          win-x64/                netcoredbg.exe + dbgshim.dll + ManagedPart + Roslyn
          linux-x64/              netcoredbg (0755) + libdbgshim.so + ...
          linux-arm64/            same, arm64 build
          osx-arm64/              netcoredbg (0755) + libdbgshim.dylib + ...

    Upstream 3.2.0-1092 does NOT ship an osx-x64 build, so Intel Macs have no
    debugger; the script says so instead of copying an arm64 binary that cannot run.

    Mirrors are tried first because some networks cannot reach the GitHub release
    CDN directly; the pinned hash makes any source equally trustworthy.

.PARAMETER Runtime
    Target RIDs to fetch. 'auto' (default) fetches the host RID only, 'all' fetches
    every platform upstream ships. Explicit values win, e.g.
    -Runtime linux-x64,linux-arm64 for cross-publishing from Windows.

.PARAMETER Version
    Release tag to download. Only tags listed in $pinned are accepted.

.PARAMETER Force
    Re-download even when the adapter for that RID already exists.
#>
[CmdletBinding()]
param(
    [string[]]$Runtime = @('auto'),
    [string]$Version = '3.2.0-1092',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$target = Join-Path $repoRoot 'third-party/netcoredbg'
$downloadDir = Join-Path $repoRoot 'artifacts/netcoredbg-download'

# 平台判定不要用 $IsWindows：Windows PowerShell 5.1 里它根本不存在（$null 会被当成「非 Windows」）。
$isWindowsHost = [System.Environment]::OSVersion.Platform -eq [System.PlatformID]::Win32NT

# ---------------------------------------------------------------------------
# 版本清单：每个 RID 一条，Sha256 是**压缩包**的哈希（解压后文件不入库，无法逐个校验）。
# Adapter/Shim 是解压后必须存在的两个文件——少一个适配器就起不来，早失败比晚失败好。
# $null 表示上游没有该平台的官方构建。
# ---------------------------------------------------------------------------
$pinned = @{
    '3.2.0-1092' = [ordered]@{
        'win-x64'     = @{ Asset = 'netcoredbg-win64.zip';         Kind = 'zip';    Sha256 = '3c410a45fa502415203a94fcb88654af65bf8e3dac158a5527a722e7a6b9274a'; Adapter = 'netcoredbg.exe'; Shim = 'dbgshim.dll' }
        'linux-x64'   = @{ Asset = 'netcoredbg-linux-amd64.tar.gz'; Kind = 'tar.gz'; Sha256 = '080eb3b2d2152465f599d3b33d1ee6e747794e11cc0a3773ec689f5e5f2c5afa'; Adapter = 'netcoredbg';     Shim = 'libdbgshim.so' }
        'linux-arm64' = @{ Asset = 'netcoredbg-linux-arm64.tar.gz'; Kind = 'tar.gz'; Sha256 = '065ff49badec8a695dbea2de6ab6a330c774a191e426a217ab8cc05250627ccb'; Adapter = 'netcoredbg';     Shim = 'libdbgshim.so' }
        'osx-arm64'   = @{ Asset = 'netcoredbg-osx-arm64.zip';      Kind = 'zip';    Sha256 = 'f4fa33b3ff874910cc184b4bb3b9c56d0abdf5c6521cee0b144d7c6e4a6e59ea'; Adapter = 'netcoredbg';     Shim = 'libdbgshim.dylib' }
        'osx-x64'     = $null
    }
}

if (-not $pinned.Contains($Version)) {
    throw "Unknown netcoredbg version '$Version'. Pinned: $($pinned.Keys -join ', ')"
}

$table = $pinned[$Version]

function Resolve-RequestedRuntime {
    param([string[]]$Requested)

    $values = @($Requested | Where-Object { $_ } | ForEach-Object { $_.Trim() })
    if ($values.Count -eq 0 -or $values -contains 'auto') {
        return @([System.Runtime.InteropServices.RuntimeInformation]::RuntimeIdentifier)
    }
    if ($values -contains 'all') {
        return @($table.Keys | Where-Object { $null -ne $table[$_] })
    }
    return $values
}

function Expand-TarGz {
    <#
    .SYNOPSIS
    解压 .tar.gz；优先 System.Formats.Tar（.NET 8+，pwsh 7 自带），
    退回系统 tar（Windows 10 1803+ / Linux / macOS 都有），两条路都不依赖额外组件。
    #>
    param(
        [Parameter(Mandatory)][string]$Archive,
        [Parameter(Mandatory)][string]$Destination
    )

    # 用类型字面量探测：它会触发程序集按需加载；PSTypeName 只查「已加载」的，pwsh 7 里恒为 null。
    $hasTar = $true
    try { $null = [System.Formats.Tar.TarReader] } catch { $hasTar = $false }

    if ($hasTar) {
        $inputStream = [System.IO.File]::OpenRead($Archive)
        try {
            $gzip = [System.IO.Compression.GZipStream]::new(
                $inputStream, [System.IO.Compression.CompressionMode]::Decompress)
            try {
                # 构造签名只有 (Stream, bool leaveOpen)：.NET 10 里带 TarEntryFormat 的重载已被移除。
                $reader = [System.Formats.Tar.TarReader]::new($gzip, $false)
                try {
                    while ($null -ne ($entry = $reader.GetNextEntry())) {
                        $path = Join-Path $Destination $entry.Name
                        if ($entry.EntryType -eq [System.Formats.Tar.TarEntryType]::Directory) {
                            New-Item $path -ItemType Directory -Force | Out-Null
                        }
                        else {
                            New-Item (Split-Path -Parent $path) -ItemType Directory -Force | Out-Null
                            $entry.ExtractToFile($path, $true)
                        }
                    }
                }
                finally { $reader.Dispose() }
            }
            finally { $gzip.Dispose() }
        }
        finally { $inputStream.Dispose() }
        return
    }

    & tar -xzf $Archive -C $Destination
    if ($LASTEXITCODE -ne 0) {
        throw "tar failed to extract $Archive (exit $LASTEXITCODE). Install a .NET 8+ PowerShell (pwsh) or bsdtar."
    }
}

function Get-Archive {
    param(
        [Parameter(Mandatory)][string]$Asset,
        [Parameter(Mandatory)][string]$Sha256
    )

    New-Item $downloadDir -ItemType Directory -Force | Out-Null
    $path = Join-Path $downloadDir $Asset
    if ((Test-Path $path) -and (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() -eq $Sha256) {
        Write-Host "cached  $Asset"
        return $path
    }

    $official = "https://github.com/Samsung/netcoredbg/releases/download/$Version/$Asset"
    $sources = @(
        "https://gh-proxy.com/$official",
        "https://ghfast.top/$official",
        $official
    )

    foreach ($url in $sources) {
        Write-Host "fetch   $url"
        try {
            Invoke-WebRequest -Uri $url -OutFile $path -NoProxy -TimeoutSec 300
            $hash = (Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant()
            if ($hash -eq $Sha256) { return $path }
            Write-Warning "Hash mismatch from $url (got $hash); trying next source."
            Remove-Item $path -Force
        }
        catch {
            Write-Warning "Download failed from $url : $($_.Exception.Message)"
        }
    }

    throw "Could not download $Asset from any source. Download $official manually, verify sha256 $Sha256 and extract it to $(Join-Path $target '<rid>')"
}

function Expand-ArchiveForRid {
    param(
        [Parameter(Mandatory)][string]$ArchivePath,
        [Parameter(Mandatory)][string]$Kind,
        [Parameter(Mandatory)][string]$Stage
    )

    New-Item $Stage -ItemType Directory -Force | Out-Null
    if ($Kind -eq 'zip') {
        Expand-Archive -Path $ArchivePath -DestinationPath $Stage -Force
    }
    else {
        Expand-TarGz -Archive $ArchivePath -Destination $Stage
    }

    # 官方包的顶层目录都叫 netcoredbg/；先按它取，取不到再退到解压根。
    # 括号不能省：`Test-Path $x -or Test-Path $y` 会被解析成给 Test-Path 传一个叫 or 的参数。
    $inner = Join-Path $Stage 'netcoredbg'
    if ((Test-Path (Join-Path $inner 'netcoredbg.exe')) -or (Test-Path (Join-Path $inner 'netcoredbg'))) {
        return $inner
    }
    return $Stage
}

function Copy-Adapters {
    <#
    .SYNOPSIS
    把解压结果拷进 third-party/netcoredbg/<rid>/，过滤掉 macOS 的 __MACOSX 资源叉
    （每个文件都配一个 ._xxx 影子文件，拷进去等于给包里多塞 8 个 163 字节的垃圾）。
    #>
    param(
        [Parameter(Mandatory)][string]$Source,
        [Parameter(Mandatory)][string]$Destination
    )

    New-Item $Destination -ItemType Directory -Force | Out-Null
    $copied = 0
    foreach ($file in Get-ChildItem $Source -Recurse -File) {
        $relative = $file.FullName.Substring($Source.Length).TrimStart('\', '/')
        if ($relative -match '__MACOSX' -or $file.Name.StartsWith('._')) { continue }
        $path = Join-Path $Destination $relative
        New-Item (Split-Path -Parent $path) -ItemType Directory -Force | Out-Null
        Copy-Item $file.FullName $path -Force
        $copied++
    }
    return $copied
}

$requested = Resolve-RequestedRuntime -Requested $Runtime
$prepared = [System.Collections.Generic.List[object]]::new()

foreach ($rid in $requested) {
    if (-not $table.Contains($rid)) {
        throw "Unknown runtime '$rid'. Known RIDs: $($table.Keys -join ', ') (osx-x64 is listed but has no upstream build)."
    }

    $entry = $table[$rid]
    $destination = Join-Path $target $rid

    if ($null -eq $entry) {
        Write-Warning "netcoredbg $Version has no official $rid build; the debugger stays unavailable on that platform (no binary is copied)."
        continue
    }

    $adapterPath = Join-Path $destination $entry.Adapter
    if ((Test-Path $adapterPath) -and -not $Force) {
        Write-Host "present $rid -> $destination (use -Force to re-download)"
        $prepared.Add([pscustomobject]@{ Runtime = $rid; Path = $destination; Adapter = $entry.Adapter; Reused = $true })
        continue
    }

    $archive = Get-Archive -Asset $entry.Asset -Sha256 $entry.Sha256
    $stage = Join-Path $downloadDir "stage-$Version-$rid"
    if (Test-Path $stage) { Remove-Item $stage -Recurse -Force }

    $source = Expand-ArchiveForRid -ArchivePath $archive -Kind $entry.Kind -Stage $stage
    $count = Copy-Adapters -Source $source -Destination $destination

    $adapterPath = Join-Path $destination $entry.Adapter
    $shimPath = Join-Path $destination $entry.Shim
    if (-not (Test-Path $adapterPath)) { throw "Extraction finished but $adapterPath is missing." }
    if (-not (Test-Path $shimPath)) { throw "Extraction finished but $shimPath is missing ($rid needs it to launch the target)." }

    # 非 Windows 上适配器必须是可执行文件，否则 Process.Start 直接 Permission denied。
    if (-not $isWindowsHost) {
        & chmod 755 $adapterPath
        if ($LASTEXITCODE -ne 0) { throw "chmod 755 failed for $adapterPath." }
    }

    Write-Host "ready   $rid -> $destination ($count files)"
    $prepared.Add([pscustomobject]@{ Runtime = $rid; Path = $destination; Adapter = $entry.Adapter; Reused = $false })
    Remove-Item $stage -Recurse -Force
}

# LICENSE 只有一份，放仓库根目录（随包时由构建目标一并复制）。官方 zip 不带它，缺了就补。
$licensePath = Join-Path $target 'LICENSE'
if (-not (Test-Path $licensePath)) {
    $licenseSources = @(
        'https://gh-proxy.com/https://raw.githubusercontent.com/Samsung/netcoredbg/master/LICENSE',
        'https://raw.githubusercontent.com/Samsung/netcoredbg/master/LICENSE'
    )
    foreach ($url in $licenseSources) {
        try {
            Invoke-WebRequest -Uri $url -OutFile $licensePath -NoProxy -TimeoutSec 120
            break
        }
        catch {
            Write-Warning "LICENSE download failed from $url : $($_.Exception.Message)"
        }
    }
}

foreach ($item in $prepared) {
    $size = (Get-ChildItem $item.Path -Recurse -File | Measure-Object -Property Length -Sum).Sum
    Write-Host ("{0,-12} {1,7:N2} MB  {2}" -f $item.Runtime, ($size / 1MB), $item.Path)
}

if ($prepared.Count -eq 0) {
    # ${Version} 必须带花括号：`$Version:` 会被当成驱动器限定变量（$env:PATH 那种语法）。
    Write-Host "netcoredbg ${Version}: 没有为请求的平台准备任何文件（见上面的警告）。"
}
else {
    Write-Host "netcoredbg $Version ready for: $(($prepared | ForEach-Object { $_.Runtime }) -join ', ')"
}
