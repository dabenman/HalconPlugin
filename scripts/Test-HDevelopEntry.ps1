param([string]$Evidence = (Join-Path $PSScriptRoot '../TestResults/v0.3'))
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$evidence = [IO.Path]::GetFullPath($Evidence)
if (-not $evidence.StartsWith($root + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'Evidence must remain inside the workspace.'
}
$report = Get-Content -LiteralPath (Join-Path $evidence 'clip-v3-hdev.json') -Raw | ConvertFrom-Json
$source = [IO.Path]::GetFullPath($report.moved)
if (-not $source.StartsWith($evidence + [IO.Path]::DirectorySeparatorChar, [StringComparison]::OrdinalIgnoreCase)) {
    throw 'The native delivery is outside the expected evidence directory.'
}
$target = Join-Path $evidence ('hdevelop-entry-' + [Guid]::NewGuid().ToString('N'))
New-Item -ItemType Directory -Path $target | Out-Null
Get-ChildItem -LiteralPath $source -File | Copy-Item -Destination $target
foreach ($name in @('summary.tup','contours.hobj')) {
    $path = Join-Path $target $name
    if ([IO.File]::Exists($path)) { Remove-Item -LiteralPath $path }
}
$halconRoot = if ($env:HALCON_PLUGIN_ROOT) { $env:HALCON_PLUGIN_ROOT } else {
    Join-Path $env:LOCALAPPDATA 'Programs/MVTec/HALCON-26.11-Progress-Steady'
}
$executable = Join-Path $halconRoot 'bin/x64-win64/hdevelop.exe'
if (-not [IO.File]::Exists($executable)) { throw 'HALCON 26.11 HDevelop executable is unavailable.' }
$entry = Join-Path $target 'clip_matching.hdev'
$hash = (Get-FileHash -LiteralPath $entry).Hash
$started = [DateTimeOffset]::UtcNow
$nativeProcess = Start-Process -FilePath $executable -ArgumentList @('-override_stop','0','-run',$entry) -WorkingDirectory $target -WindowStyle Hidden -PassThru -RedirectStandardOutput (Join-Path $target 'hdevelop-stdout.log') -RedirectStandardError (Join-Path $target 'hdevelop-stderr.log')
try {
    $deadline = $started.AddSeconds(45)
    $summary = Join-Path $target 'summary.tup'
    $contours = Join-Path $target 'contours.hobj'
    while (-not ([IO.File]::Exists($summary) -and [IO.File]::Exists($contours))) {
        if ($nativeProcess.HasExited -or [DateTimeOffset]::UtcNow -gt $deadline) {
            throw "HDevelop did not produce the expected native outputs. Process exited: $($nativeProcess.HasExited); exit code: $(if($nativeProcess.HasExited){$nativeProcess.ExitCode}else{'running'})."
        }
        Start-Sleep -Milliseconds 250
    }
    Start-Sleep -Milliseconds 500
    $values = Get-Content -LiteralPath $summary -Raw
    if ($values -notmatch '(?m)^13\s*$') { throw 'HDevelop output does not report thirteen matches.' }
    [pscustomobject]@{
        entry='HDevelop application -run'; passed=$true; directory=$target; scriptSha256=$hash
        runtimeVersion=[Diagnostics.FileVersionInfo]::GetVersionInfo($executable).ProductVersion
        count=13; regeneratedPluginSnapshot=$false; visualInspection=$false; finished=[DateTimeOffset]::UtcNow
    } | ConvertTo-Json | Set-Content -LiteralPath (Join-Path $evidence 'hdevelop-entry.json') -Encoding utf8
    Get-Content -LiteralPath (Join-Path $evidence 'hdevelop-entry.json')
}
catch {
    [pscustomobject]@{ entry='HDevelop application -run'; passed=$false; directory=$target;
        scriptSha256=$hash; error=$_.Exception.Message; visualInspection=$false } |
        ConvertTo-Json | Set-Content -LiteralPath (Join-Path $evidence 'hdevelop-entry.json') -Encoding utf8
    throw
}
finally {
    if (-not $nativeProcess.HasExited) { $nativeProcess.Kill(); $nativeProcess.WaitForExit(5000) | Out-Null }
    $nativeProcess.Dispose()
}
