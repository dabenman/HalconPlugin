<#
.SYNOPSIS
    Mandatory Release Verification Gate for HALCON Plugin.
    Enforces version parity, PowerShell syntax integrity, clean build, FULL test suite (no --filter),
    cold-start race loop, Windows deep-path testing, Release ZIP verification, and live Codex smoke test.

.EXAMPLE
    # Standard pre-release gate (12 cold starts, 2 deep-path lengths, full suite + package + Codex smoke):
    pwsh -NoProfile -File scripts/Release-Gate.ps1

.EXAMPLE
    # Full stress pre-release gate (48 cold starts, all 6 deep-path lengths matching QA feedback):
    pwsh -NoProfile -File scripts/Release-Gate.ps1 -FullStress
#>
param(
    [switch]$FullStress,
    [int]$ColdStartRuns = 12,
    [int[]]$DeepPathLengths = @(80, 93),
    [string]$Image = '',
    [switch]$SkipRestore,
    [switch]$SkipPackage,
    [switch]$SkipCodex
)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $false

if ($FullStress) {
    if (-not $PSBoundParameters.ContainsKey('ColdStartRuns')) { $ColdStartRuns = 48 }
    if (-not $PSBoundParameters.ContainsKey('DeepPathLengths')) { $DeepPathLengths = @(72, 74, 77, 78, 80, 93) }
}

$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$gateArtifactsRoot = Join-Path $root 'TestResults/release-gate'
$runTag = (Get-Date).ToString('yyyyMMdd-HHmmss')
$runArtifactsRoot = Join-Path $gateArtifactsRoot "run-$runTag"
New-Item -ItemType Directory -Force -Path $gateArtifactsRoot, $runArtifactsRoot | Out-Null

function Write-GateHeader([string]$msg) { Write-Host "`n=== $msg ===" -ForegroundColor Cyan }
function Write-GateOk([string]$msg)     { Write-Host "  [PASS] $msg" -ForegroundColor Green }
function Write-GateSkip([string]$msg)   { Write-Host "  [SKIP] $msg" -ForegroundColor Yellow }

function Invoke-Checked([string]$StepName, [scriptblock]$Action) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    & $Action | Out-Host
    if ($LASTEXITCODE -ne 0) {
        throw "Release Gate failed at '$StepName' (exit code $LASTEXITCODE)."
    }
    $sw.Stop()
    return [Math]::Round($sw.Elapsed.TotalSeconds, 2)
}

function Invoke-CaptureChecked([string]$StepName, [scriptblock]$Action) {
    $sw = [Diagnostics.Stopwatch]::StartNew()
    $captured = (& $Action 2>&1) | ForEach-Object { $line = $_.ToString(); Write-Host $line; $line }
    if ($LASTEXITCODE -ne 0) {
        throw "Release Gate failed at '$StepName' (exit code $LASTEXITCODE)."
    }
    $sw.Stop()
    return @{
        DurationSec = [Math]::Round($sw.Elapsed.TotalSeconds, 2)
        Output      = ($captured -join "`n")
    }
}

function Resolve-AcceptanceImage([string]$Requested) {
    $candidates = @()
    if (-not [string]::IsNullOrWhiteSpace($Requested)) { $candidates += $Requested }
    if (-not [string]::IsNullOrWhiteSpace($env:HALCON_ACCEPTANCE_IMAGE)) { $candidates += $env:HALCON_ACCEPTANCE_IMAGE }
    $candidates += @(
        (Join-Path $env:APPDATA 'MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png'),
        (Join-Path $env:LOCALAPPDATA 'Programs\MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png'),
        (Join-Path $env:ProgramFiles 'MVTec\HALCON-26.11-Progress-Steady\examples\images\clip.png')
    )
    if ($env:HALCONEXAMPLES) { $candidates += (Join-Path $env:HALCONEXAMPLES 'images\clip.png') }
    foreach ($c in $candidates | Where-Object { $_ }) {
        if (Test-Path -LiteralPath $c) { return (Get-Item -LiteralPath $c).FullName }
    }
    throw "Could not find acceptance image 'clip.png'. Pass -Image <path> or set HALCON_ACCEPTANCE_IMAGE."
}

function Resolve-CodexExe() {
    $cmd = Get-Command 'codex.exe' -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }
    try {
        $exe = Get-AppxPackage -Name 'OpenAI.Codex*' -ErrorAction SilentlyContinue |
            Sort-Object Version -Descending |
            ForEach-Object { Join-Path $_.InstallLocation 'app\resources\codex.exe' } |
            Where-Object { $_ -and (Test-Path -LiteralPath $_) } |
            Select-Object -First 1
        if ($exe) { return $exe }
    } catch { }
    $winApps = Join-Path $env:ProgramFiles 'WindowsApps'
    if (Test-Path -LiteralPath $winApps) {
        $candidate = Get-ChildItem -LiteralPath $winApps -Directory -Filter 'OpenAI.Codex_*' -ErrorAction SilentlyContinue |
            Sort-Object Name -Descending |
            ForEach-Object { Join-Path $_.FullName 'app\resources\codex.exe' } |
            Where-Object { Test-Path -LiteralPath $_ } | Select-Object -First 1
        if ($candidate) { return $candidate }
    }
    $npmCodexDir = Join-Path $env:APPDATA 'npm\node_modules\@openai\codex'
    if (Test-Path -LiteralPath $npmCodexDir) {
        $npmExe = Get-ChildItem -LiteralPath $npmCodexDir -Recurse -Filter 'codex.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($npmExe) { return $npmExe.FullName }
    }
    return $null
}

function New-ExactLengthTempPath([int]$TargetLength, [int]$Index) {
    $base = Join-Path ([IO.Path]::GetTempPath()).TrimEnd('\', '/') 'hpg'
    if ($TargetLength -le ($base.Length + 2)) {
        $base = 'C:\hpg'
    }
    $padLen = $TargetLength - $base.Length - 1
    if ($padLen -lt 1) {
        throw "Cannot construct deep path of length $TargetLength using base '$base'."
    }
    $tag = "p${TargetLength}_$Index"
    if ($tag.Length -gt $padLen) { $tag = $tag.Substring(0, $padLen) }
    $folderName = $tag + ('d' * ($padLen - $tag.Length))
    $fullPath = Join-Path $base $folderName
    if ($fullPath.Length -ne $TargetLength) {
        throw "Internal error: generated path length $($fullPath.Length) != $TargetLength ($fullPath)."
    }
    return $fullPath
}

$prevAcceptanceImage = $env:HALCON_ACCEPTANCE_IMAGE
$prevTestArtifacts = $env:HALCON_TEST_ARTIFACTS
$prevColdStartIter = $env:HALCON_COLD_START_ITERATIONS
$gateSw = [Diagnostics.Stopwatch]::StartNew()

$report = [ordered]@{
    started_at        = (Get-Date).ToString('o')
    full_stress       = [bool]$FullStress
    cold_start_runs   = $ColdStartRuns
    deep_path_lengths = @($DeepPathLengths)
    gates             = [ordered]@{}
}

Push-Location $root
try {
    $acceptanceImage = Resolve-AcceptanceImage $Image
    $report.acceptance_image = $acceptanceImage

    # ------------------------------------------------------------------------
    # Gate 1: Version & Script Integrity
    # ------------------------------------------------------------------------
    Write-GateHeader "Gate 1: Version Parity & PowerShell Script Integrity"
    $propsXml = [xml](Get-Content -LiteralPath (Join-Path $root 'Directory.Build.props') -Raw)
    $propsVersion = ([string]$propsXml.Project.PropertyGroup.Version).Trim()
    $pluginVersion = ([string](Get-Content -LiteralPath (Join-Path $root 'plugin/plugin.json') -Raw | ConvertFrom-Json).version).Trim()
    $codexPluginVersion = ([string](Get-Content -LiteralPath (Join-Path $root 'plugin/.codex-plugin/plugin.json') -Raw | ConvertFrom-Json).version).Trim()
    $lockVersion = ([string](Get-Content -LiteralPath (Join-Path $root 'plugin/version-lock.json') -Raw | ConvertFrom-Json).plugin).Trim()

    if (@($propsVersion, $pluginVersion, $codexPluginVersion, $lockVersion | Select-Object -Unique).Count -ne 1 -or [string]::IsNullOrWhiteSpace($propsVersion)) {
        throw "Version mismatch detected: Directory.Build.props='$propsVersion', plugin.json='$pluginVersion', .codex-plugin/plugin.json='$codexPluginVersion', version-lock.json='$lockVersion'."
    }

    $workbenchJsPath = Join-Path $root 'src/HalconPlugin.Server/app/workbench.js'
    $workbenchJs = Get-Content -LiteralPath $workbenchJsPath -Raw
    if ($workbenchJs -notmatch 'document\.documentElement\.dataset\.appVersion') {
        throw "$workbenchJsPath must read document.documentElement.dataset.appVersion."
    }
    $initLine = ($workbenchJs -split "`r?`n" | Where-Object { $_ -match 'ui/initialize' } | Select-Object -First 1)
    if (-not $initLine -or $initLine -notmatch 'dataset\.appVersion') {
        throw "ui/initialize in workbench.js must pass document.documentElement.dataset.appVersion."
    }
    if ($initLine -match '"(\d+\.\d+\.\d+)"' -and $Matches[1] -ne $propsVersion) {
        throw "Hardcoded fallback version in ui/initialize ('$($Matches[1])') does not match project version '$propsVersion'."
    }

    foreach ($psScript in @('install.ps1', 'scripts/Package.ps1', 'scripts/Release-Gate.ps1')) {
        $errors = $null; $tokens = $null
        [System.Management.Automation.Language.Parser]::ParseFile((Join-Path $root $psScript), [ref]$tokens, [ref]$errors) | Out-Null
        if ($errors.Count -gt 0) {
            throw "PowerShell syntax error(s) in ${psScript}: $($errors | Out-String)"
        }
    }
    $report.version = $propsVersion
    $report.gates.integrity = 'passed'
    Write-GateOk "Version '$propsVersion' unified across all manifests/props/workbench.js, and PowerShell scripts parsed cleanly."

    # ------------------------------------------------------------------------
    # Gate 2: Clean Restore & Build
    # ------------------------------------------------------------------------
    Write-GateHeader "Gate 2: Clean Build"
    if (-not $SkipRestore) {
        $tRestore = Invoke-Checked 'dotnet restore' { dotnet restore }
        Write-GateOk "dotnet restore completed in ${tRestore}s."
    } else {
        Write-GateSkip "dotnet restore skipped (-SkipRestore)."
    }
    $tBuild = Invoke-Checked 'dotnet build' { dotnet build --no-restore -c Debug }
    $report.gates.build = @{ status = 'passed'; duration_sec = $tBuild }
    Write-GateOk "dotnet build --no-restore -c Debug completed in ${tBuild}s."

    # ------------------------------------------------------------------------
    # Gate 3: Full Test Suite (NO --filter)
    # ------------------------------------------------------------------------
    Write-GateHeader "Gate 3: Full Test Suite (No --filter)"
    $fullArtifacts = Join-Path $runArtifactsRoot 'full'
    New-Item -ItemType Directory -Force -Path $fullArtifacts | Out-Null
    $env:HALCON_ACCEPTANCE_IMAGE = $acceptanceImage
    $env:HALCON_TEST_ARTIFACTS = $fullArtifacts
    Remove-Item Env:HALCON_COLD_START_ITERATIONS -ErrorAction SilentlyContinue

    $fullRes = Invoke-CaptureChecked 'full dotnet test' {
        dotnet test --no-build -c Debug
    }
    $tFull = $fullRes.DurationSec
    $fullOutput = $fullRes.Output
    if ($fullOutput -match 'Failed:\s*(\d+),\s*Passed:\s*(\d+),\s*Skipped:\s*(\d+),\s*Total:\s*(\d+)') {
        $failedCount = [int]$Matches[1]; $passedCount = [int]$Matches[2]; $totalCount = [int]$Matches[4]
        $report.gates.full_suite = @{ status = 'passed'; total = $totalCount; passed = $passedCount; failed = $failedCount; duration_sec = $tFull }
        Write-GateOk "Full suite passed: $passedCount/$totalCount tests in ${tFull}s."
    } elseif ($fullOutput -match 'Total:\s*(\d+),\s*Failed:\s*(\d+),\s*Succeeded:\s*(\d+)') {
        $totalCount = [int]$Matches[1]; $failedCount = [int]$Matches[2]; $passedCount = [int]$Matches[3]
        $report.gates.full_suite = @{ status = 'passed'; total = $totalCount; passed = $passedCount; failed = $failedCount; duration_sec = $tFull }
        Write-GateOk "Full suite passed: $passedCount/$totalCount tests in ${tFull}s."
    } else {
        $report.gates.full_suite = @{ status = 'passed'; duration_sec = $tFull }
        Write-GateOk "Full suite passed in ${tFull}s."
    }

    # ------------------------------------------------------------------------
    # Gate 4: Cold-Start Race Gate
    # ------------------------------------------------------------------------
    Write-GateHeader "Gate 4: Cold-Start Race Gate ($ColdStartRuns iterations)"
    $coldArtifacts = Join-Path $runArtifactsRoot 'cold-start'
    New-Item -ItemType Directory -Force -Path $coldArtifacts | Out-Null
    $env:HALCON_TEST_ARTIFACTS = $coldArtifacts
    $env:HALCON_COLD_START_ITERATIONS = [string]$ColdStartRuns
    $tCold = Invoke-Checked 'cold-start race test' {
        dotnet test --no-build -c Debug --filter "FullyQualifiedName~ColdStartWorkbenchOpensReliably"
    }
    Remove-Item Env:HALCON_COLD_START_ITERATIONS -ErrorAction SilentlyContinue
    $report.gates.cold_start = @{ status = 'passed'; iterations = $ColdStartRuns; duration_sec = $tCold }
    Write-GateOk "$ColdStartRuns/$ColdStartRuns cold-start iterations passed in ${tCold}s."

    # ------------------------------------------------------------------------
    # Gate 5: Windows Deep-Path Gate
    # ------------------------------------------------------------------------
    Write-GateHeader "Gate 5: Windows Deep-Path Gate (lengths: $($DeepPathLengths -join ', '))"
    $deepResults = @()
    for ($i = 0; $i -lt $DeepPathLengths.Count; $i++) {
        $targetLen = $DeepPathLengths[$i]
        $deepPath = New-ExactLengthTempPath -TargetLength $targetLen -Index $i
        New-Item -ItemType Directory -Force -Path $deepPath | Out-Null
        try {
            $env:HALCON_TEST_ARTIFACTS = $deepPath
            $tDeep = Invoke-Checked "deep-path ($targetLen chars)" {
                dotnet test --no-build -c Debug --filter "FullyQualifiedName~LineProfileColormapReportIntegrationAndDlHdictWorkEndToEnd"
            }
            $deepResults += @{ length = $targetLen; status = 'passed'; duration_sec = $tDeep }
            Write-GateOk "Deep path length $targetLen passed in ${tDeep}s."
        } finally {
            if (Test-Path -LiteralPath $deepPath) { Remove-Item -LiteralPath $deepPath -Recurse -Force -ErrorAction SilentlyContinue }
        }
    }
    $report.gates.deep_paths = $deepResults

    # ------------------------------------------------------------------------
    # Gate 6: Release Package & Archive Verification
    # ------------------------------------------------------------------------
    $archivePath = Join-Path $root "dist/halcon-plugin-$propsVersion-win-x64.zip"
    if (-not $SkipPackage) {
        Write-GateHeader "Gate 6: Release Packaging & Archive Verification"
        $tPkg = Invoke-Checked 'Package.ps1' {
            & (Join-Path $PSScriptRoot 'Package.ps1')
        }
        if (-not (Test-Path -LiteralPath $archivePath)) {
            throw "Expected Release ZIP not found at $archivePath"
        }
        Add-Type -AssemblyName System.IO.Compression.FileSystem
        $zip = [IO.Compression.ZipFile]::OpenRead($archivePath)
        try {
            $entryNames = @($zip.Entries | ForEach-Object { $_.FullName.Replace('\', '/') })
        } finally {
            $zip.Dispose()
        }
        $requiredEntries = @(
            'halcon-plugin/plugin.json',
            'halcon-plugin/.codex-plugin/plugin.json',
            'halcon-plugin/.mcp.json',
            'halcon-plugin/install.ps1',
            'halcon-plugin/LICENSE',
            'halcon-plugin/NOTICE',
            'halcon-plugin/THIRD-PARTY-NOTICES',
            'halcon-plugin/skills/halcon-development/SKILL.md',
            'halcon-plugin/server/win-x64/HalconPlugin.Server.dll',
            'halcon-plugin/server/win-x64/worker/HalconPlugin.Worker.dll',
            'halcon-plugin/server/win-x64/worker-xl/HalconPlugin.WorkerXL.dll'
        )
        foreach ($req in $requiredEntries) {
            if ($entryNames -notcontains $req) {
                throw "Release archive missing required entry: $req"
            }
        }
        foreach ($name in $entryNames) {
            if ($name.StartsWith('/') -or $name.Contains('..') -or $name -match '\.(sqlite|license)$') {
                throw "Release archive contains forbidden entry: $name"
            }
        }
        $zipItem = Get-Item -LiteralPath $archivePath
        $zipHash = (Get-FileHash -LiteralPath $archivePath -Algorithm SHA256).Hash
        $report.gates.package = @{
            status      = 'passed'
            archive     = $archivePath
            bytes       = $zipItem.Length
            entries     = $entryNames.Count
            sha256      = $zipHash
            duration_sec = $tPkg
        }
        Write-GateOk "Packaged & verified $($zipItem.Name) ($($zipItem.Length) bytes, $($entryNames.Count) entries, SHA256: $zipHash)."
    } else {
        Write-GateSkip "Packaging skipped (-SkipPackage)."
        $report.gates.package = @{ status = 'skipped' }
    }

    # ------------------------------------------------------------------------
    # Gate 7: Live Codex Package Smoke Verification
    # ------------------------------------------------------------------------
    if (-not $SkipCodex -and -not $SkipPackage) {
        Write-GateHeader "Gate 7: Live Codex Package Smoke Verification"
        $codexExe = Resolve-CodexExe
        $pyCmd = Get-Command 'python' -ErrorAction SilentlyContinue
        if ($codexExe -and $pyCmd) {
            $codexEvidence = Join-Path $runArtifactsRoot 'codex'
            New-Item -ItemType Directory -Force -Path $codexEvidence | Out-Null
            $tCodex = Invoke-Checked 'Verify-Codex.py' {
                & $pyCmd.Source (Join-Path $PSScriptRoot 'Verify-Codex.py') `
                    --codex $codexExe `
                    --marketplace (Join-Path $root 'dist/marketplace') `
                    --package (Join-Path $root 'dist/marketplace/halcon-plugin') `
                    --evidence $codexEvidence
            }
            $codexInfo = Get-Content -LiteralPath (Join-Path $codexEvidence 'codex-installation.json') -Raw | ConvertFrom-Json
            $report.gates.codex_smoke = @{
                status       = 'passed'
                tools_count  = @($codexInfo.tools).Count
                engines      = $codexInfo.engines
                duration_sec = $tCodex
            }
            Write-GateOk "Codex app-server loaded $(@($codexInfo.tools).Count) tools and verified all engines in ${tCodex}s."
        } else {
            Write-GateSkip "Codex CLI/App or Python not found on this machine; skipping live Codex smoke verification."
            $report.gates.codex_smoke = @{ status = 'skipped' }
        }
    } else {
        Write-GateSkip "Live Codex smoke verification skipped."
        $report.gates.codex_smoke = @{ status = 'skipped' }
    }

    $gateSw.Stop()
    $report.finished_at = (Get-Date).ToString('o')
    $report.total_duration_sec = [Math]::Round($gateSw.Elapsed.TotalSeconds, 2)
    $reportPath = Join-Path $gateArtifactsRoot 'gate-report.json'
    [IO.File]::WriteAllText($reportPath, ($report | ConvertTo-Json -Depth 10), (New-Object Text.UTF8Encoding($false)))

    Write-Host "`nALL RELEASE GATES PASSED in $($report.total_duration_sec)s! Report: $reportPath" -ForegroundColor Green
} finally {
    if ($null -eq $prevAcceptanceImage) { Remove-Item Env:HALCON_ACCEPTANCE_IMAGE -ErrorAction SilentlyContinue } else { $env:HALCON_ACCEPTANCE_IMAGE = $prevAcceptanceImage }
    if ($null -eq $prevTestArtifacts) { Remove-Item Env:HALCON_TEST_ARTIFACTS -ErrorAction SilentlyContinue } else { $env:HALCON_TEST_ARTIFACTS = $prevTestArtifacts }
    if ($null -eq $prevColdStartIter) { Remove-Item Env:HALCON_COLD_START_ITERATIONS -ErrorAction SilentlyContinue } else { $env:HALCON_COLD_START_ITERATIONS = $prevColdStartIter }
    Pop-Location
}
