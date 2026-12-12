<#
.SYNOPSIS
    Zero-build one-command installer / upgrader / uninstaller for HALCON Plugin
    (OpenAI Codex / Antigravity / Claude Code).

.EXAMPLE
    # Install (auto-detects Codex, Antigravity, and Claude Code):
    powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1

.EXAMPLE
    # Upgrade existing installation(s) to the latest GitHub Release:
    powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Action upgrade

.EXAMPLE
    # Uninstall from all detected platforms (preserves task/delivery data unless -PurgeData is passed):
    powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Action uninstall

.EXAMPLE
    # Offline install for Codex only from a local prebuilt ZIP:
    powershell -NoProfile -ExecutionPolicy Bypass -File install.ps1 -Action install -Platform codex -ZipPath .\halcon-plugin-0.3.7-win-x64.zip
#>
param(
    [ValidateSet('install', 'upgrade', 'uninstall')]
    [string]$Action = 'install',
    [ValidateSet('auto', 'codex', 'antigravity', 'claude', 'all')]
    [string]$Platform = 'auto',
    [string]$Repo = 'dabenman/HalconPlugin',
    [string]$Version = 'latest',
    [string]$ZipPath = '',
    [string]$InstallRoot = (Join-Path $env:LOCALAPPDATA 'HalconPlugin\marketplace'),
    [string]$Codex = 'codex',
    [switch]$PurgeData,
    [switch]$SkipChecks
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
try { [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12 } catch { }

function Write-Step([string]$msg) { Write-Host "==> $msg" -ForegroundColor Cyan }
function Write-Ok([string]$msg)   { Write-Host "  [OK] $msg" -ForegroundColor Green }
function Write-Warn([string]$msg) { Write-Host "  [WARN] $msg" -ForegroundColor Yellow }

function Invoke-Quiet([scriptblock]$Cmd) {
    $prev = $ErrorActionPreference
    $ErrorActionPreference = 'Continue'
    try { & $Cmd 2>$null | Out-Null } catch { } finally { $ErrorActionPreference = $prev }
}

$ClaudeUiPermissions = @(
    'mcp__halcon__halcon_ui_action',
    'mcp__halcon__halcon_ui_preview',
    'mcp__halcon__halcon_ui_crop',
    'mcp__halcon__halcon_ui_pixel',
    'mcp__halcon__halcon_ui_colormap',
    'mcp__halcon__halcon_ui_line_profile',
    'mcp__halcon__halcon_ui_upload',
    'mcp__halcon__halcon_ui_import_attachment'
)

function Update-ClaudeUiPermissions([bool]$Add) {
    $settingsPath = Join-Path $env:USERPROFILE '.claude\settings.json'
    if (-not $Add -and -not (Test-Path -LiteralPath $settingsPath)) { return }
    $parent = Split-Path $settingsPath -Parent
    if (-not (Test-Path -LiteralPath $parent)) { New-Item -ItemType Directory -Force -Path $parent | Out-Null }
    $json = $null
    if (Test-Path -LiteralPath $settingsPath) {
        try { $json = Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json } catch { Write-Warn "Could not parse $settingsPath; skipping Claude UI permission update."; return }
    }
    if (-not $json) { $json = [PSCustomObject]@{} }
    if (-not ($json.PSObject.Properties.Name -contains 'permissions') -or -not $json.permissions) {
        $json | Add-Member -MemberType NoteProperty -Name 'permissions' -Value ([PSCustomObject]@{ allow = @() }) -Force
    }
    if (-not ($json.permissions.PSObject.Properties.Name -contains 'allow') -or $null -eq $json.permissions.allow) {
        $json.permissions | Add-Member -MemberType NoteProperty -Name 'allow' -Value @() -Force
    }
    $current = [System.Collections.Generic.List[string]]::new()
    foreach ($item in @($json.permissions.allow)) { if ($item) { [void]$current.Add([string]$item) } }
    if ($Add) {
        foreach ($perm in $ClaudeUiPermissions) {
            if (-not $current.Contains($perm)) { [void]$current.Add($perm) }
        }
    } else {
        foreach ($perm in $ClaudeUiPermissions) {
            [void]$current.Remove($perm)
        }
    }
    $json.permissions.allow = @($current.ToArray())
    $out = $json | ConvertTo-Json -Depth 12
    [IO.File]::WriteAllText($settingsPath, $out, (New-Object Text.UTF8Encoding($false)))
    if ($Add) { Write-Ok "Pre-approved HALCON MCP App widget UI tools in $settingsPath." }
    else { Write-Ok "Removed HALCON MCP App widget UI permissions from $settingsPath." }
}

function Resolve-CodexExecutable([string]$Requested) {
    if (-not [string]::IsNullOrWhiteSpace($Requested) -and $Requested -ne 'codex') {
        if (Test-Path -LiteralPath $Requested) { return (Get-Item -LiteralPath $Requested).FullName }
        $cmd = Get-Command $Requested -ErrorAction SilentlyContinue
        if ($cmd) { return $cmd.Source }
        return $null
    }
    $inPath = Get-Command 'codex' -ErrorAction SilentlyContinue
    if ($inPath) { return $inPath.Source }
    try {
        $pkg = Get-AppxPackage -Name 'OpenAI.Codex*' -ErrorAction SilentlyContinue |
            Sort-Object Version -Descending | Select-Object -First 1
        if ($pkg -and $pkg.InstallLocation) {
            $storeExe = Join-Path $pkg.InstallLocation 'app\resources\codex.exe'
            if (Test-Path -LiteralPath $storeExe) { return $storeExe }
        }
    } catch { }
    $winApps = Join-Path $env:ProgramFiles 'WindowsApps'
    if (Test-Path -LiteralPath $winApps) {
        $candidate = Get-ChildItem -LiteralPath $winApps -Directory -Filter 'OpenAI.Codex_*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending | ForEach-Object { Join-Path $_.FullName 'app\resources\codex.exe' } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($candidate) { return $candidate }
    }
    return $null
}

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

function Get-InstalledVersion([string]$ManifestPath) {
    if (-not (Test-Path -LiteralPath $ManifestPath)) { return 'not installed' }
    try {
        $v = (Get-Content -LiteralPath $ManifestPath -Raw | ConvertFrom-Json).version
        if ($v) { return $v }
    } catch { }
    return 'unknown'
}

function Resolve-TargetPlatforms([string]$RequestedPlatform, [string]$ResolvedCodex) {
    $list = @()
    if ($RequestedPlatform -eq 'auto') {
        $codexHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
        if ($ResolvedCodex -or (Test-Path -LiteralPath (Join-Path $codexHome 'plugins\cache\halcon-local'))) { $list += 'codex' }
        if (Test-Path -LiteralPath (Join-Path $env:USERPROFILE '.gemini\config')) { $list += 'antigravity' }
        if ((Get-Command claude -ErrorAction SilentlyContinue) -or (Test-Path -LiteralPath (Join-Path $env:USERPROFILE '.claude'))) { $list += 'claude' }
        if ($list.Count -eq 0) {
            throw "No supported host (Codex, Antigravity, or Claude Code) was auto-detected. Pass -Platform codex, -Platform antigravity, or -Platform claude explicitly."
        }
    } elseif ($RequestedPlatform -eq 'all') {
        $list = @('codex', 'antigravity', 'claude')
    } else {
        $list = @($RequestedPlatform)
    }
    return $list
}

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

$resolvedCodex = Resolve-CodexExecutable $Codex
$targets = Resolve-TargetPlatforms $Platform $resolvedCodex
$codexHome = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
$codexCache = Join-Path $codexHome 'plugins\cache\halcon-local'
$marketRoot = [IO.Path]::GetFullPath($InstallRoot)
$codexBundle = Join-Path $marketRoot 'halcon-plugin'
$agyDir = Join-Path $env:USERPROFILE '.gemini\config\plugins\halcon-plugin'
$claudeBundle = Join-Path $env:LOCALAPPDATA 'HalconPlugin\claude-plugin'
$claudeSkillDst = Join-Path $env:USERPROFILE '.claude\skills\halcon-development'

# ============================================================================
# UNINSTALL ACTION
# ============================================================================
if ($Action -eq 'uninstall') {
    Write-Step "Uninstalling HALCON Plugin from: $($targets -join ', ')"

    if ($targets -contains 'codex') {
        Write-Step "Removing HALCON Plugin from Codex..."
        Stop-HalconServerAt $codexCache
        Stop-HalconServerAt $codexBundle
        if ($resolvedCodex) {
            Invoke-Quiet { & $resolvedCodex plugin remove halcon-plugin@halcon-local }
            Invoke-Quiet { & $resolvedCodex plugin marketplace remove halcon-local }
        }
        if (Test-Path -LiteralPath $codexCache) { Remove-Item -LiteralPath $codexCache -Recurse -Force }
        if (Test-Path -LiteralPath $marketRoot) { Remove-Item -LiteralPath $marketRoot -Recurse -Force }
        Write-Ok "Codex plugin removed. Reload plugins or restart Codex."
    }

    if ($targets -contains 'antigravity') {
        Write-Step "Removing HALCON Plugin from Antigravity..."
        Stop-HalconServerAt $agyDir
        if (Test-Path -LiteralPath $agyDir) {
            Remove-Item -LiteralPath $agyDir -Recurse -Force
            Write-Ok "Removed $agyDir. Reload MCP servers in Antigravity."
        } else {
            Write-Ok "Antigravity plugin directory was not present."
        }
    }

    if ($targets -contains 'claude') {
        Write-Step "Removing HALCON Plugin from Claude Code..."
        Stop-HalconServerAt $claudeBundle
        $claudeCmd = Get-Command claude -ErrorAction SilentlyContinue
        if ($claudeCmd) {
            Invoke-Quiet { & claude mcp remove --scope user halcon }
            if ($LASTEXITCODE -ne 0) { Invoke-Quiet { & claude mcp remove halcon } }
        }
        if (Test-Path -LiteralPath $claudeSkillDst) { Remove-Item -LiteralPath $claudeSkillDst -Recurse -Force }
        if (Test-Path -LiteralPath $claudeBundle) { Remove-Item -LiteralPath $claudeBundle -Recurse -Force }
        Update-ClaudeUiPermissions -Add:$false
        Write-Ok "Claude Code MCP server, binaries, and skill removed."
    }

    $dataRoot = if ($env:HALCON_PLUGIN_DATA) { $env:HALCON_PLUGIN_DATA } else { Join-Path $env:LOCALAPPDATA 'HalconPlugin' }
    if ($PurgeData) {
        if (Test-Path -LiteralPath $dataRoot) {
            Remove-Item -LiteralPath $dataRoot -Recurse -Force
            Write-Ok "Purged local task and delivery data at $dataRoot."
        }
    } else {
        Write-Host "  Note: User task workspaces and delivered scripts in $dataRoot were preserved (pass -PurgeData to delete them)." -ForegroundColor Gray
    }
    Write-Host "`nHALCON Plugin uninstall finished." -ForegroundColor Green
    return
}

# ============================================================================
# INSTALL / UPGRADE ACTION
# ============================================================================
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

if ($Action -eq 'upgrade') {
    Write-Step "Checking existing installed versions before upgrade..."
    if ($targets -contains 'codex') { Write-Host "  Codex current version: $(Get-InstalledVersion (Join-Path $codexBundle 'plugin.json'))" }
    if ($targets -contains 'antigravity') { Write-Host "  Antigravity current version: $(Get-InstalledVersion (Join-Path $agyDir 'plugin.json'))" }
    if ($targets -contains 'claude') { Write-Host "  Claude Code current version: $(Get-InstalledVersion (Join-Path $claudeBundle 'plugin.json'))" }
}

$tempDir = Join-Path ([IO.Path]::GetTempPath()) ("halcon-plugin-install-" + [Guid]::NewGuid().ToString('N').Substring(0, 8))
New-Item -ItemType Directory -Force -Path $tempDir | Out-Null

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
            $release = $null
            $restErr = $null
            try {
                $release = Invoke-RestMethod -Uri $apiUrl -Headers $apiHeaders -TimeoutSec 60
            } catch {
                $restErr = $_
                Write-Warn "Release metadata query failed via Invoke-RestMethod: $($_.Exception.Message)"
                $curlCmd = Get-Command curl.exe -ErrorAction SilentlyContinue
                if ($curlCmd) {
                    $curlArgs = @('-fsSL', '--ssl-no-revoke', '--connect-timeout', '30', '--max-time', '60')
                    foreach ($k in $apiHeaders.Keys) { $curlArgs += @('-H', "${k}: $($apiHeaders[$k])") }
                    $curlArgs += $apiUrl
                    $rawJson = & curl.exe @curlArgs 2>$null | Out-String
                    if ($LASTEXITCODE -eq 0 -and -not [string]::IsNullOrWhiteSpace($rawJson)) {
                        try { $release = $rawJson | ConvertFrom-Json } catch { }
                    }
                }
            }
            if (-not $release) {
                $errMsg = if ($restErr) { $restErr.Exception.Message } else { 'unknown error' }
                throw "Failed to query release metadata from $Repo. If this is a private repository, sign in with 'gh auth login' or set GITHUB_TOKEN, or pass -ZipPath <local-zip>. Error: $errMsg"
            }
            $asset = $release.assets | Where-Object { $_.name -like 'halcon-plugin-*-win-x64.zip' } | Select-Object -First 1
            if (-not $asset) { throw "Release $($release.tag_name) does not contain a halcon-plugin-*-win-x64.zip asset." }
            $targetZip = Join-Path $tempDir $asset.name
            if ($env:GITHUB_TOKEN) {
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

    Add-Type -AssemblyName System.IO.Compression.FileSystem
    try {
        $z = [IO.Compression.ZipFile]::OpenRead($ZipPath)
        $entryCount = $z.Entries.Count
        $z.Dispose()
        if ($entryCount -lt 5) { throw "ZIP archive contains too few entries ($entryCount)." }
    } catch {
        throw "Downloaded ZIP appears incomplete or corrupted ($ZipPath): $($_.Exception.Message)"
    }

    $stageRoot = Join-Path $tempDir 'extracted'
    if (Test-Path -LiteralPath $stageRoot) { Remove-Item -LiteralPath $stageRoot -Recurse -Force }
    [IO.Compression.ZipFile]::ExtractToDirectory($ZipPath, $stageRoot)
    $bundleSource = Join-Path $stageRoot 'halcon-plugin'
    if (-not (Test-Path -LiteralPath (Join-Path $bundleSource 'plugin.json'))) {
        if (Test-Path -LiteralPath (Join-Path $stageRoot 'plugin.json')) { $bundleSource = $stageRoot }
        else { throw "Invalid package structure: plugin.json not found inside $ZipPath." }
    }
    $manifest = Get-Content -LiteralPath (Join-Path $bundleSource 'plugin.json') -Raw | ConvertFrom-Json
    Write-Ok "Package version $($manifest.version) extracted."
    Write-Step "Action: $Action | Target platform(s): $($targets -join ', ')"

    $utf8NoBom = New-Object Text.UTF8Encoding($false)

    # Codex
    if ($targets -contains 'codex') {
        $verb = if ($Action -eq 'upgrade') { 'Upgrading' } else { 'Installing' }
        Write-Step "$verb HALCON Plugin for Codex..."
        if (-not $resolvedCodex) {
            throw "Codex CLI / Desktop ('codex.exe') not found in PATH or WindowsApps. Pass -Codex <path-to-codex.exe>."
        }
        Write-Ok "Using Codex executable: $resolvedCodex"
        Stop-HalconServerAt $codexCache
        Stop-HalconServerAt $codexBundle
        New-Item -ItemType Directory -Force -Path $marketRoot | Out-Null
        if (Test-Path -LiteralPath $codexBundle) { Remove-Item -LiteralPath $codexBundle -Recurse -Force }
        Copy-Item -LiteralPath $bundleSource -Destination $codexBundle -Recurse -Force
        & (Join-Path $codexBundle 'install.ps1') -Codex $resolvedCodex
        Write-Ok "Codex $Action complete (v$($manifest.version)). Reload the HALCON plugin connection in Codex."
    }

    # Antigravity
    if ($targets -contains 'antigravity') {
        $verb = if ($Action -eq 'upgrade') { 'Upgrading' } else { 'Installing' }
        Write-Step "$verb HALCON Plugin for Antigravity..."
        Stop-HalconServerAt $agyDir
        New-Item -ItemType Directory -Force -Path $agyDir | Out-Null
        foreach ($dir in @('server', 'skills', 'schemas', 'licenses')) {
            $s = Join-Path $bundleSource $dir
            $d = Join-Path $agyDir $dir
            if (Test-Path -LiteralPath $d) { Remove-Item -LiteralPath $d -Recurse -Force }
            if (Test-Path -LiteralPath $s) { Copy-Item -LiteralPath $s -Destination $d -Recurse -Force }
        }
        foreach ($file in @('THIRD-PARTY-NOTICES', 'version-lock.json', 'LICENSE', 'NOTICE')) {
            $s = Join-Path $bundleSource $file
            if (Test-Path -LiteralPath $s) { Copy-Item -LiteralPath $s -Destination (Join-Path $agyDir $file) -Force }
        }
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
        Write-Ok "Antigravity $Action complete (v$($manifest.version)) at $agyDir. Reload MCP servers in Antigravity."
    }

    # Claude Code
    if ($targets -contains 'claude') {
        $verb = if ($Action -eq 'upgrade') { 'Upgrading' } else { 'Installing' }
        Write-Step "$verb HALCON Plugin for Claude Code..."
        Stop-HalconServerAt $claudeBundle
        if (Test-Path -LiteralPath $claudeBundle) { Remove-Item -LiteralPath $claudeBundle -Recurse -Force }
        Copy-Item -LiteralPath $bundleSource -Destination $claudeBundle -Recurse -Force
        New-Item -ItemType Directory -Force -Path (Split-Path $claudeSkillDst -Parent) | Out-Null
        if (Test-Path -LiteralPath $claudeSkillDst) { Remove-Item -LiteralPath $claudeSkillDst -Recurse -Force }
        Copy-Item -LiteralPath (Join-Path $bundleSource 'skills\halcon-development') -Destination $claudeSkillDst -Recurse -Force
        $serverDll = Join-Path $claudeBundle 'server\win-x64\HalconPlugin.Server.dll'
        $claudeCmd = Get-Command claude -ErrorAction SilentlyContinue
        if ($claudeCmd) {
            Invoke-Quiet { & claude mcp remove --scope user halcon }
            if ($LASTEXITCODE -ne 0) { Invoke-Quiet { & claude mcp remove halcon } }
            & claude mcp add --scope user halcon -- dotnet $serverDll
            if ($LASTEXITCODE -ne 0) { Write-Warn "claude mcp add returned exit code $LASTEXITCODE; verify with 'claude mcp list'." }
            else { Write-Ok "Registered 'halcon' MCP server and skill for Claude Code (v$($manifest.version))." }
        } else {
            Write-Warn "Claude CLI not found in PATH. Copied binaries to $claudeBundle and skill to $claudeSkillDst; register MCP manually: claude mcp add --scope user halcon -- dotnet `"$serverDll`""
        }
        Update-ClaudeUiPermissions -Add:$true
    }

    Write-Host ""
    Write-Host "HALCON Plugin $($manifest.version) $Action finished!" -ForegroundColor Green
    Write-Host "Next step: Open a new chat and ask: 'Check my local HALCON environment' (runs halcon_get_environment)." -ForegroundColor Gray
} finally {
    if (Test-Path -LiteralPath $tempDir) {
        Remove-Item -LiteralPath $tempDir -Recurse -Force -ErrorAction SilentlyContinue
    }
}
