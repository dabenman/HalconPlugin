<#
.SYNOPSIS
    Zero-build one-command installer for HALCON Plugin (Codex / Antigravity / Claude Code).
    Downloads the prebuilt win-x64 release ZIP (or uses a local -ZipPath) and installs without
    requiring .NET SDK or compiling from source on the target machine.

.EXAMPLE
    # Auto-detect installed platforms (Codex / Antigravity / Claude Code) and install latest release:
    pwsh -NoProfile -File install.ps1

.EXAMPLE
    # Install only for Codex:
    pwsh -NoProfile -File install.ps1 -Platform codex

.EXAMPLE
    # Offline / air-gapped install from a local prebuilt ZIP:
    pwsh -NoProfile -File install.ps1 -ZipPath .\halcon-plugin-0.3.7-win-x64.zip -Platform codex
#>
param(
    [ValidateSet('auto', 'codex', 'antigravity', 'claude', 'all')]
    [string]$Platform = 'auto',
    [string]$Repo = 'dabenman/HalconPlugin',
    [string]$Version = 'latest',
    [string]$ZipPath = '',
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'HalconPlugin\marketplace'),
    [string]$Codex = 'codex',
    [switch]$SkipChecks
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }

function Write-Step([string]$msg) { Write-Host "==> $msg" -ForegroundColor Cyan }
function Write-Ok([string]$msg)   { Write-Host "  [OK] $msg" -ForegroundColor Green }
function Write-Warn([string]$msg) { Write-Host "  [WARN] $msg" -ForegroundColor Yellow }

function Resolve-CodexExecutable([string]$Requested) {
    if (-not [string]::IsNullOrWhiteSpace($Requested) -and $Requested -ne 'codex') {
        if (Test-Path -LiteralPath $Requested) { return (Get-Item -LiteralPath $Requested).FullName }
        $cmd = Get-Command $Requested -ErrorAction SilentlyContinue
        if ($cmd) { return $cmd.Source }
        return $null
    }
    $inPath = Get-Command 'codex' -ErrorAction SilentlyContinue
    if ($inPath) { return $inPath.Source }
    # Microsoft Store Codex Desktop (OpenAI.Codex)
    try {
        $pkg = Get-AppxPackage -Name 'OpenAI.Codex*' -ErrorAction SilentlyContinue |
            Sort-Object Version -Descending | Select-Object -First 1
        if ($pkg -and $pkg.InstallLocation) {
            $storeExe = Join-Path $pkg.InstallLocation 'app\resources\codex.exe'
            if (Test-Path -LiteralPath $storeExe) { return $storeExe }
        }
    } catch { }
    # Fallback scan of WindowsApps if Get-AppxPackage is unavailable
    $winApps = Join-Path $env:ProgramFiles 'WindowsApps'
    if (Test-Path -LiteralPath $winApps) {
        $candidate = Get-ChildItem -LiteralPath $winApps -Directory -Filter 'OpenAI.Codex_*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'app\resources\codex.exe' } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($candidate) { return $candidate }
    }
    return $null
}

# 1. Pre-flight environment checks (no compilation required, only runtime + HALCON 26.11.1)
if (-not $SkipChecks) {
    Write-Step "Checking environment requirements (Windows x64, .NET 10 ASP.NET Core Runtime, HALCON 26.11.1)..."
    if (-not [Environment]::Is64BitOperatingSystem) {
        throw "HALCON Plugin requires Windows x64."
    }
    $dotnetCmd = Get-Command dotnet -ErrorAction SilentlyContinue
    if (-not $dotnetCmd) {
        throw ".NET 10 ASP.NET Core Runtime (x64) is required. Download: https://dotnet.microsoft.com/download/dotnet/10.0"
    }
    $runtimes = & dotnet --list-runtimes 2>$null | Out-String
    if ($runtimes -notmatch 'Microsoft\.AspNetCore\.App\s+10\.') {
        throw "Missing .NET 10 ASP.NET Core Runtime (x64). Installed runtimes:`n$runtimes`nDownload: https://dotnet.microsoft.com/download/dotnet/10.0"
    }
    Write-Ok ".NET 10 ASP.NET Core Runtime detected."

    $halconCandidates = @(
        $env:HALCON_PLUGIN_ROOT,
        $(if ($env:HALCONROOT -and $env:HALCONROOT -like '*26.11*') { $env:HALCONROOT } else { $null }),
        (Join-Path $env:LOCALAPPDATA 'Programs\MVTec\HALCON-26.11-Progress-Steady'),
        (Join-Path $env:ProgramFiles 'MVTec\HALCON-26.11-Progress-Steady')
    ) | Where-Object { $_ -and (Test-Path (Join-Path $_ 'bin\x64-win64\halcon.dll')) }

    if ($halconCandidates.Count -gt 0) {
        $hRoot = $halconCandidates[0]
        $hVer = (Get-Item (Join-Path $hRoot 'bin\x64-win64\halcon.dll')).VersionInfo.ProductVersion
        $hasXl = Test-Path (Join-Path $hRoot 'bin\x64-win64\halconxl.dll')
        Write-Ok "HALCON detected at $hRoot (version $hVer, XL native: $hasXl)."
    } else {
        Write-Warn "HALCON 26.11.1 was not found in default paths. Set HALCON_PLUGIN_ROOT before running HALCON tools."
    }
}

# 2. Obtain prebuilt ZIP (no source build needed)
$tempDir = Join-Path ([IO.Path]::GetTempPath()) ("halcon-plugin-install-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null

function Invoke-FileDownload([string]$Url, [string]$OutFile, [hashtable]$Headers = @{}) {
    $lastErr = $null
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try {
            if (Test-Path -LiteralPath $OutFile) { Remove-Item -LiteralPath $OutFile -Force -ErrorAction SilentlyContinue }
            Invoke-WebRequest -Uri $Url -Headers $Headers -OutFile $OutFile -TimeoutSec 120 -UseBasicParsing
            if ((Test-Path -LiteralPath $OutFile) -and (Get-Item -LiteralPath $OutFile).Length -gt 0) { return }
        } catch {
            $lastErr = $_
            Write-Warn "Download attempt $attempt failed via Invoke-WebRequest: $($_.Exception.Message)"
        }
        # Fallback to Windows curl.exe with --ssl-no-revoke (handles corporate CRL/proxy CRYPT_E_REVOCATION_OFFLINE)
        $curlCmd = Get-Command curl.exe -ErrorAction SilentlyContinue
        if ($curlCmd) {
            if (Test-Path -LiteralPath $OutFile) { Remove-Item -LiteralPath $OutFile -Force -ErrorAction SilentlyContinue }
            $curlArgs = @('-fsSL', '--ssl-no-revoke', '--connect-timeout', '30', '--max-time', '180', '-o', $OutFile)
            foreach ($k in $Headers.Keys) { $curlArgs += @('-H', "${k}: $($Headers[$k])") }
            $curlArgs += $Url
            & curl.exe @curlArgs
            if ($LASTEXITCODE -eq 0 -and (Test-Path -LiteralPath $OutFile) -and (Get-Item -LiteralPath $OutFile).Length -gt 0) { return }
        }
        Start-Sleep -Seconds (2 * $attempt)
    }
    throw "Failed to download $Url after 3 attempts. Last error: $($lastErr.Exception.Message)"
}

try {
    if ([string]::IsNullOrWhiteSpace($ZipPath)) {
        Write-Step "Downloading prebuilt HALCON Plugin package from GitHub Releases ($Repo, $Version)..."
        $ghCmd = Get-Command gh -ErrorAction SilentlyContinue
        $downloaded = $false
        if ($ghCmd) {
            $ghArgs = @('release', 'download')
            if ($Version -ne 'latest') { $ghArgs += $Version }
            $ghArgs += @('-R', $Repo, '-p', 'halcon-plugin-*-win-x64.zip', '-D', $tempDir, '--clobber')
            & gh @ghArgs 2>$null
            if ($LASTEXITCODE -eq 0) { $downloaded = $true }
            else { Write-Warn "gh release download did not succeed (exit $LASTEXITCODE); falling back to HTTPS download." }
        }
        if (-not $downloaded) {
            $apiUrl = if ($Version -eq 'latest') {
                "https://api.github.com/repos/$Repo/releases/latest"
            } else {
                "https://api.github.com/repos/$Repo/releases/tags/$Version"
            }
            $apiHeaders = @{ 'User-Agent' = 'halcon-plugin-installer'; 'Accept' = 'application/vnd.github+json' }
            if ($env:GITHUB_TOKEN) { $apiHeaders['Authorization'] = "Bearer $($env:GITHUB_TOKEN)" }
            try {
                $release = Invoke-RestMethod -Uri $apiUrl -Headers $apiHeaders -TimeoutSec 60
            } catch {
                throw "Failed to query release metadata from $Repo. If this is a private repository, sign in with 'gh auth login' or set GITHUB_TOKEN, or pass -ZipPath <local-zip>. Error: $($_.Exception.Message)"
            }
            $asset = $release.assets | Where-Object { $_.name -like 'halcon-plugin-*-win-x64.zip' } | Select-Object -First 1
            if (-not $asset) { throw "Release $($release.tag_name) does not contain a halcon-plugin-*-win-x64.zip asset." }
            $targetZip = Join-Path $tempDir $asset.name
            if ($env:GITHUB_TOKEN) {
                # Private GitHub Release assets require the Asset API URL with Accept: application/octet-stream
                $dlHeaders = @{
                    'User-Agent'    = 'halcon-plugin-installer'
                    'Authorization' = "Bearer $($env:GITHUB_TOKEN)"
                    'Accept'        = 'application/octet-stream'
                }
                Invoke-FileDownload -Url $asset.url -OutFile $targetZip -Headers $dlHeaders
            } else {
                $dlHeaders = @{ 'User-Agent' = 'halcon-plugin-installer' }
                Invoke-FileDownload -Url $asset.browser_download_url -OutFile $targetZip -Headers $dlHeaders
            }
        }
        $foundZip = Get-ChildItem -LiteralPath $tempDir -Filter 'halcon-plugin-*-win-x64.zip' | Select-Object -First 1
        if (-not $foundZip) { throw "Could not find downloaded halcon-plugin-*-win-x64.zip in $tempDir." }
        $ZipPath = $foundZip.FullName
        Write-Ok "Downloaded $($foundZip.Name) ($($foundZip.Length) bytes)."
    } else {
        $ZipPath = [IO.Path]::GetFullPath($ZipPath)
        if (-not (Test-Path -LiteralPath $ZipPath)) { throw "ZipPath not found: $ZipPath" }
        Write-Ok "Using local package: $ZipPath"
    }

    # Verify ZIP integrity before extracting (catches truncated downloads cleanly)
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    try {
        $z = [IO.Compression.ZipFile]::OpenRead($ZipPath)
        $entryCount = $z.Entries.Count
        $z.Dispose()
        if ($entryCount -lt 5) { throw "ZIP archive contains too few entries ($entryCount)." }
    } catch {
        throw "Downloaded ZIP appears incomplete or corrupted ($ZipPath): $($_.Exception.Message)"
    }

    # 3. Extract prebuilt bundle to staging directory (compatible with both PowerShell 5.1 and 7)
    $stageRoot = Join-Path $tempDir 'extracted'
    if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
    [IO.Compression.ZipFile]::ExtractToDirectory($ZipPath, $stageRoot)
    $bundleSource = Join-Path $stageRoot 'halcon-plugin'
    if (-not (Test-Path -LiteralPath (Join-Path $bundleSource 'plugin.json'))) {
        if (Test-Path -LiteralPath (Join-Path $stageRoot 'plugin.json')) {
            $bundleSource = $stageRoot
        } else {
            throw "Invalid package structure: plugin.json not found inside $ZipPath."
        }
    }
    $manifest = Get-Content -LiteralPath (Join-Path $bundleSource 'plugin.json') -Raw | ConvertFrom-Json
    Write-Ok "Package version $($manifest.version) extracted."

    # 4. Detect target platforms
    $resolvedCodex = Resolve-CodexExecutable $Codex
    $targets = @()
    if ($Platform -eq 'auto') {
        if ($resolvedCodex) { $targets += 'codex' }
        if (Test-Path (Join-Path $env:USERPROFILE '.gemini\config')) { $targets += 'antigravity' }
        if ((Get-Command claude -ErrorAction SilentlyContinue) -or (Test-Path (Join-Path $env:USERPROFILE '.claude'))) { $targets += 'claude' }
        if ($targets.Count -eq 0) {
            throw "No supported host (Codex, Antigravity, or Claude Code) was auto-detected. Pass -Platform codex, -Platform antigravity, or -Platform claude explicitly."
        }
    } elseif ($Platform -eq 'all') {
        $targets = @('codex', 'antigravity', 'claude')
    } else {
        $targets = @($Platform)
    }
    Write-Step "Target platform(s): $($targets -join ', ')"

    function Stop-HalconServerAt([string]$pathFragment) {
        $normTarget = $pathFragment.Replace('/', '\')
        Get-CimInstance Win32_Process -Filter "Name = 'dotnet.exe'" -ErrorAction SilentlyContinue | Where-Object {
            $_.CommandLine -and $_.CommandLine.Replace('/', '\') -like "*$normTarget*" -and $_.CommandLine -like '*HalconPlugin.Server.dll*'
        } | ForEach-Object {
            Write-Host "  Stopping running HALCON MCP server PID $($_.ProcessId)..."
            Stop-Process -Id $_.ProcessId -Force -ErrorAction SilentlyContinue
        }
        Start-Sleep -Milliseconds 600
    }

    # 5A. Install for Codex (prebuilt local marketplace + codex plugin add)
    if ($targets -contains 'codex') {
        Write-Step "Installing HALCON Plugin for Codex..."
        if (-not $resolvedCodex) {
            throw "Codex CLI / Desktop ('codex.exe') not found in PATH or WindowsApps. Pass -Codex <path-to-codex.exe>."
        }
        Write-Ok "Using Codex executable: $resolvedCodex"
        $marketRoot = [IO.Path]::GetFullPath($InstallRoot)
        $codexBundle = Join-Path $marketRoot 'halcon-plugin'
        Stop-HalconServerAt $codexBundle
        New-Item -ItemType Directory -Force -Path $marketRoot | Out-Null
        if (Test-Path -LiteralPath $codexBundle) { Remove-Item -LiteralPath $codexBundle -Recurse -Force }
        Copy-Item -LiteralPath $bundleSource -Destination $codexBundle -Recurse -Force
        & (Join-Path $codexBundle 'install.ps1') -Codex $resolvedCodex
        Write-Ok "Codex installation complete. Reload the HALCON plugin connection in Codex."
    }

    # 5B. Install for Antigravity (~/.gemini/config/plugins/halcon-plugin)
    if ($targets -contains 'antigravity') {
        Write-Step "Installing HALCON Plugin for Antigravity..."
        $agyDir = Join-Path $env:USERPROFILE '.gemini\config\plugins\halcon-plugin'
        Stop-HalconServerAt $agyDir
        New-Item -ItemType Directory -Force -Path $agyDir | Out-Null
        foreach ($dir in @('server', 'skills', 'schemas', 'licenses')) {
            $s = Join-Path $bundleSource $dir
            $d = Join-Path $agyDir $dir
            if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force }
            if (Test-Path -LiteralPath $s) { Copy-Item -LiteralPath $s -Destination $d -Recurse -Force }
        }
        foreach ($file in @('THIRD-PARTY-NOTICES', 'version-lock.json')) {
            $s = Join-Path $bundleSource $file
            if (Test-Path -LiteralPath $s) { Copy-Item -LiteralPath $s -Destination (Join-Path $agyDir $file) -Force }
        }
        $utf8NoBom = New-Object Text.UTF8Encoding($false)
        $agyManifest = @{
            name        = 'halcon-plugin'
            version     = $manifest.version
            description = $manifest.description
            mcpServers  = './mcp_config.json'
            skills      = './skills'
        } | ConvertTo-Json -Depth 4
        [IO.File]::WriteAllText((Join-Path $agyDir 'plugin.json'), $agyManifest, $utf8NoBom)

        $agyMcp = @{
            mcpServers = @{
                halcon = @{
                    command = 'dotnet'
                    args    = @('${PLUGIN_ROOT}/server/win-x64/HalconPlugin.Server.dll')
                }
            }
        } | ConvertTo-Json -Depth 5
        [IO.File]::WriteAllText((Join-Path $agyDir 'mcp_config.json'), $agyMcp, $utf8NoBom)
        Write-Ok "Antigravity installation complete at $agyDir. Reload MCP servers in Antigravity."
    }

    # 5C. Install for Claude Code (~/.claude/plugins/halcon-plugin + skill + MCP)
    if ($targets -contains 'claude') {
        Write-Step "Installing HALCON Plugin for Claude Code..."
        $claudeBundle = Join-Path $env:LOCALAPPDATA 'HalconPlugin\claude-plugin'
        Stop-HalconServerAt $claudeBundle
        if (Test-Path -LiteralPath $claudeBundle) { Remove-Item -LiteralPath $claudeBundle -Recurse -Force }
        Copy-Item -LiteralPath $bundleSource -Destination $claudeBundle -Recurse -Force
        $claudeSkillDst = Join-Path $env:USERPROFILE '.claude\skills\halcon-development'
        New-Item -ItemType Directory -Force -Path (Split-Path $claudeSkillDst -Parent) | Out-Null
        if (Test-Path -LiteralPath $claudeSkillDst) { Remove-Item -LiteralPath $claudeSkillDst -Recurse -Force }
        Copy-Item -LiteralPath (Join-Path $claudeBundle 'skills\halcon-development') -Destination $claudeSkillDst -Recurse -Force
        $serverDll = Join-Path $claudeBundle 'server\win-x64\HalconPlugin.Server.dll'
        $claudeCmd = Get-Command claude -ErrorAction SilentlyContinue
        if ($claudeCmd) {
            & claude mcp remove halcon 2>$null | Out-Null
            & claude mcp add --scope user halcon -- dotnet $serverDll
            if ($LASTEXITCODE -ne 0) { Write-Warn "claude mcp add returned exit code $LASTEXITCODE; verify with 'claude mcp list'." }
            else { Write-Ok "Registered 'halcon' MCP server and skill for Claude Code." }
        } else {
            Write-Warn "Claude CLI not found in PATH. Copied binaries to $claudeBundle and skill to $claudeSkillDst; register MCP manually: claude mcp add --scope user halcon -- dotnet `"$serverDll`""
        }
    }

    Write-Host ""
    Write-Host "HALCON Plugin $($manifest.version) installation finished!" -ForegroundColor Green
    Write-Host "Next step: Open a new chat and ask: '幫我檢查本機 HALCON 環境' (runs halcon_get_environment)." -ForegroundColor Gray
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
