# Development helper: build the plugin and copy it into a running CS2 Docker container.
# CounterStrikeSharp hot-reloads plugins when the DLL changes, so no server restart is needed.
#
#   powershell -File deploy.ps1
#   powershell -File deploy.ps1 -Container my-cs2
#   $env:GROPE_CONTAINER = "my-cs2"; powershell -File deploy.ps1
#
# The defaults match a joedwards32/cs2-style container named "grope-cs2". Pass -PluginDir if your
# CounterStrikeSharp plugins folder lives somewhere else inside the container.

param(
    [string]$Container = $env:GROPE_CONTAINER,
    [string]$PluginDir = "/home/steam/cs2-dedicated/game/csgo/addons/counterstrikesharp/plugins/Grope"
)

$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
if (-not $Container) { $Container = 'grope-cs2' }

if (-not (Get-Command docker -ErrorAction SilentlyContinue)) { throw 'docker is not on PATH' }

$csproj = Join-Path $root "Grope/Grope.csproj"
dotnet build $csproj -c Release --nologo -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { throw 'build failed' }

$project = [xml](Get-Content $csproj)
$tfm = @($project.Project.PropertyGroup.TargetFramework) | Where-Object { $_ } | Select-Object -First 1
if (-not $tfm) { throw "could not read TargetFramework from $csproj" }

$bin = Join-Path $root "Grope/bin/Release/$tfm"
docker exec -u 0 $Container mkdir -p $PluginDir
docker cp (Join-Path $bin "Grope.dll") "${Container}:$PluginDir/Grope.dll"
docker cp (Join-Path $bin "Grope.deps.json") "${Container}:$PluginDir/Grope.deps.json"
docker exec -u 0 $Container chown -R 1000:1000 $PluginDir
Write-Host "Deployed Grope to $Container ($PluginDir)"
