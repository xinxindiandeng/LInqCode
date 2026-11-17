<#
.SYNOPSIS
    Downloads the netcoredbg debug adapter into third-party/netcoredbg.

.DESCRIPTION
    The binaries are not committed to the repository. This script pins a release,
    verifies its SHA-256, and extracts netcoredbg.exe + dbgshim.dll next to the
    sources so that Directory.Build.targets can copy them into the output folder.

    Mirrors are tried first because some networks cannot reach the GitHub release
    CDN directly; the pinned hash makes any source equally trustworthy.

.PARAMETER Version
    Release tag to download. Only tags listed in $PinnedHashes are accepted.

.PARAMETER Force
    Re-download even when third-party/netcoredbg/netcoredbg.exe already exists.
#>
[CmdletBinding()]
param(
    [string]$Version = '3.2.0-1092',
    [switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$repoRoot = Split-Path -Parent $PSScriptRoot
$target = Join-Path $repoRoot 'third-party/netcoredbg'
$downloadDir = Join-Path $repoRoot 'artifacts/netcoredbg-download'

$pinnedHashes = @{
    '3.2.0-1092' = '3c410a45fa502415203a94fcb88654af65bf8e3dac158a5527a722e7a6b9274a'
}

if (-not $pinnedHashes.ContainsKey($Version)) {
    throw "Unknown netcoredbg version '$Version'. Pinned: $($pinnedHashes.Keys -join ', ')"
}

$expectedHash = $pinnedHashes[$Version]
$exePath = Join-Path $target 'netcoredbg.exe'

if ((Test-Path $exePath) -and -not $Force) {
    Write-Host "netcoredbg already present: $exePath (use -Force to re-download)"
    return
}

$fileName = 'netcoredbg-win64.zip'
$official = "https://github.com/Samsung/netcoredbg/releases/download/$Version/$fileName"
$sources = @(
    "https://gh-proxy.com/$official",
    "https://ghfast.top/$official",
    $official
)

New-Item $downloadDir -ItemType Directory -Force | Out-Null
$zipPath = Join-Path $downloadDir $fileName

$downloaded = $false
foreach ($url in $sources) {
    Write-Host "Downloading $url"
    try {
        Invoke-WebRequest -Uri $url -OutFile $zipPath -NoProxy -TimeoutSec 300
        $hash = (Get-FileHash $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
        if ($hash -eq $expectedHash) {
            $downloaded = $true
            break
        }

        Write-Warning "Hash mismatch from $url (got $hash); trying next source."
    }
    catch {
        Write-Warning "Download failed from $url : $($_.Exception.Message)"
    }
}

if (-not $downloaded) {
    throw "Could not download netcoredbg $Version from any source. Download $official manually and extract it to $target"
}

$stage = Join-Path $downloadDir "stage-$Version"
New-Item $stage -ItemType Directory -Force | Out-Null
Expand-Archive -Path $zipPath -DestinationPath $stage -Force

# The official zip keeps everything under a top-level netcoredbg/ folder.
$sourceDir = Join-Path $stage 'netcoredbg'
if (-not (Test-Path (Join-Path $sourceDir 'netcoredbg.exe'))) {
    $sourceDir = $stage
}

New-Item $target -ItemType Directory -Force | Out-Null
Copy-Item (Join-Path $sourceDir '*') -Destination $target -Force -Recurse

# The release zip does not ship a LICENSE although the project requires one next to the binaries.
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

if (-not (Test-Path $exePath)) {
    throw "Extraction finished but $exePath is missing."
}

$size = (Get-ChildItem $target -Recurse -File | Measure-Object -Property Length -Sum).Sum
Write-Host "netcoredbg $Version ready: $target ($([math]::Round($size / 1MB, 2)) MB)"
