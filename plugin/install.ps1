param([string]$Codex = 'codex')
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false
$pluginRoot = [IO.Path]::GetFullPath($PSScriptRoot)
$marketRoot = [IO.Path]::GetFullPath((Join-Path $pluginRoot '..'))
$manifest = Get-Content -LiteralPath (Join-Path $pluginRoot 'plugin.json') -Raw | ConvertFrom-Json
if ($manifest.name -ne 'halcon-plugin' -or $manifest.version -notmatch '^\d+\.\d+\.\d+(?:[-+][0-9A-Za-z.-]+)?$') {
    throw 'Invalid HALCON plugin manifest.'
}
$codexDirectory = if ($env:CODEX_HOME) { $env:CODEX_HOME } else { Join-Path $env:USERPROFILE '.codex' }
$cacheRoot = [IO.Path]::GetFullPath((Join-Path $codexDirectory 'plugins/cache/halcon-local/halcon-plugin'))
$installed = Join-Path $cacheRoot $manifest.version
$sourceFiles = @(Get-ChildItem -LiteralPath $pluginRoot -File -Recurse -Force)

function Get-RelativePathCompat([string]$BaseDir, [string]$FullPath) {
    $prefix = $BaseDir.TrimEnd('\', '/') + [IO.Path]::DirectorySeparatorChar
    if ($FullPath.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) {
        return $FullPath.Substring($prefix.Length)
    }
    return [Uri]::UnescapeDataString(([Uri]$prefix).MakeRelativeUri([Uri]$FullPath).ToString()).Replace('/', [IO.Path]::DirectorySeparatorChar)
}

function Test-InstalledFiles {
    foreach ($file in $sourceFiles) {
        $relative = Get-RelativePathCompat $pluginRoot $file.FullName
        $target = Join-Path $installed $relative
        if (-not [IO.File]::Exists($target)) { return $false }
        if ((Get-FileHash -LiteralPath $file.FullName).Hash -ne (Get-FileHash -LiteralPath $target).Hash) { return $false }
    }
    return $true
}

function Stop-CacheServers {
    if (-not [IO.Directory]::Exists($cacheRoot)) { return }
    if (-not ('HalconPlugin.Installation.FileLocks' -as [type])) {
        Add-Type -Path (Join-Path $pluginRoot 'installation/FileLocks.cs')
    }
    $files = @(Get-ChildItem -LiteralPath $cacheRoot -File -Recurse -Force | Select-Object -ExpandProperty FullName)
    $owners = @([HalconPlugin.Installation.FileLocks]::Find([string[]]$files))
    $servers = @()
    foreach ($owner in $owners) {
        $processId = $owner.ProcessId
        $process = Get-Process -Id $processId -ErrorAction SilentlyContinue
        if (-not $process) { continue }
        if ($process.StartTime.ToUniversalTime().ToFileTimeUtc() -ne $owner.StartFileTime) {
            throw "The process owning a cache lock changed. Retry installation. PID: $processId"
        }
        $info = Get-CimInstance Win32_Process -Filter "ProcessId = $processId"
        if (-not $info) { continue }
        if ($info.CommandLine -match 'HalconPlugin\.Worker(XL)?\.(dll|exe)(\s|"|$)') {
            throw "An active HALCON worker is using the plugin cache (PID $processId). Wait for the algorithm to finish or cancel it in Chat, then retry installation."
        }
        if ($process.ProcessName -in @('dotnet', 'HalconPlugin.Server') -and
            $info.CommandLine -match 'HalconPlugin\.Server\.(dll|exe)(\s|"|$)') {
            $servers += $process
        } else {
            throw "Another application is using the HALCON cache: $($owner.AppName) (PID $processId). Close that application before updating."
        }
    }
    foreach ($process in $servers) {
        Write-Host "Stopping HALCON MCP server PID $($process.Id) before updating its cache."
        $process.Kill()
        if (-not $process.WaitForExit(10000)) { throw 'HALCON MCP server did not stop in time.' }
    }
}

$configDir = Join-Path $marketRoot '.agents/plugins'
New-Item -ItemType Directory -Force -Path $configDir | Out-Null
[IO.File]::WriteAllText((Join-Path $configDir 'marketplace.json'),
    '{"name":"halcon-local","plugins":[{"name":"halcon-plugin","source":{"source":"local","path":"./halcon-plugin"}}]}',
    (New-Object Text.UTF8Encoding($false)))
& $Codex plugin marketplace add $marketRoot
if ($LASTEXITCODE -ne 0) { throw 'Marketplace registration failed.' }
if (Test-InstalledFiles) {
    Write-Host "HALCON Plugin $($manifest.version) is already installed; all packaged file hashes match. Running servers were preserved."
    return
}
Stop-CacheServers
& $Codex plugin add halcon-plugin@halcon-local --json
if ($LASTEXITCODE -ne 0) {
    throw 'Codex could not replace the HALCON cache. Disconnect the HALCON plugin and retry. If Access is denied persists without a reported file owner, inspect the cache directory permissions. Existing task data is retained.'
}
if (-not (Test-InstalledFiles)) {
    throw 'Installed files differ from the package.'
}
Write-Host "HALCON Plugin $($manifest.version) installed; all packaged file hashes verified. Reload the HALCON plugin connection in Codex."
