param([string]$Output = (Join-Path $PSScriptRoot '../dist'))
$ErrorActionPreference = 'Stop'
$root = [IO.Path]::GetFullPath((Join-Path $PSScriptRoot '..'))
$output = [IO.Path]::GetFullPath($Output)
$market = Join-Path $output 'marketplace'
$stage = Join-Path $market 'halcon-plugin'
$server = Join-Path $stage 'server/win-x64'
$worker = Join-Path $server 'worker'
$workerXl = Join-Path $server 'worker-xl'
$marketConfig = Join-Path $market '.agents/plugins'
$packageVersion = (Get-Content -LiteralPath (Join-Path $root 'plugin/plugin.json') -Raw | ConvertFrom-Json).version
$archive = Join-Path $output "halcon-plugin-$packageVersion-win-x64.zip"
New-Item -ItemType Directory -Force -Path $stage,$server,$worker,$workerXl,$marketConfig | Out-Null
Get-ChildItem -LiteralPath (Join-Path $root 'plugin') -Force |
    Copy-Item -Destination $stage -Recurse -Force

function Publish([string]$project, [string]$destination) {
    dotnet publish (Join-Path $root "src/$project/$project.csproj") -c Release -r win-x64 --no-self-contained -p:UseSharedCompilation=false -o $destination
    if ($LASTEXITCODE -ne 0) { throw "Publish failed for $project." }
}
Publish 'HalconPlugin.Server' $server
Publish 'HalconPlugin.Worker' $worker
Publish 'HalconPlugin.WorkerXL' $workerXl
Copy-Item (Join-Path $server 'app') $stage -Recurse -Force
$globalPackages = if ($env:NUGET_PACKAGES) { $env:NUGET_PACKAGES } else {
    Join-Path ([Environment]::GetFolderPath('UserProfile')) '.nuget/packages'
}
New-Item -ItemType Directory -Path (Join-Path $stage 'licenses') -Force | Out-Null
Copy-Item (Join-Path $globalPackages 'mvtec.hscriptenginedotnet/26111.0.0/eula_dotnet_core.txt') (Join-Path $stage 'licenses/MVTec-eula.txt')
foreach ($legalFile in @('LICENSE', 'NOTICE')) {
    $srcLegal = Join-Path $root $legalFile
    if (Test-Path -LiteralPath $srcLegal) { Copy-Item $srcLegal (Join-Path $stage $legalFile) -Force }
}
if (Test-Path -LiteralPath $archive) { Remove-Item -LiteralPath $archive }
[IO.Compression.ZipFile]::CreateFromDirectory($stage, $archive, [IO.Compression.CompressionLevel]::Optimal, $true)
'{"name":"halcon-local","plugins":[{"name":"halcon-plugin","source":{"source":"local","path":"./halcon-plugin"}}]}' |
    Set-Content -LiteralPath (Join-Path $marketConfig 'marketplace.json') -Encoding utf8
Get-FileHash -LiteralPath $archive

