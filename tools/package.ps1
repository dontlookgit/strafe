# Builds the plugin and packs a server release zip into dist/.
#
#   pwsh -File tools/package.ps1
#   powershell -File tools\package.ps1      # Windows PowerShell 5.1
#
# Zip layout:
#   README.md, PLAYER_GUIDE.md, LICENSE
#   server-files/addons/counterstrikesharp/plugins/Strafe/Strafe.dll (+ deps.json)  -> copy into game/csgo/
#   extras/multiaddonmanager.cfg.example   the one line MultiAddonManager needs
#   extras/center-hud-assets/*.png          optional images for HudMode "center"
#
# If you publish your own HUD addon, change $WorkshopId below.

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot

# Steam Workshop item ID of the Strafe HUD addon.
$WorkshopId = "3855112289"

$csproj = Join-Path $root "Strafe/Strafe.csproj"
$pluginSource = Join-Path $root "Strafe/StrafePlugin.cs"

dotnet build $csproj -c Release --nologo -v q -p:DebugType=None -p:DebugSymbols=false
if ($LASTEXITCODE -ne 0) { Write-Output "build failed"; exit 1 }

$version = (Select-String -Path $pluginSource -Pattern 'ModuleVersion => "(.+?)"').Matches[0].Groups[1].Value
$project = [xml](Get-Content $csproj)
$tfm = @($project.Project.PropertyGroup.TargetFramework) | Where-Object { $_ } | Select-Object -First 1
if (-not $tfm) { Write-Output "could not read TargetFramework from $csproj"; exit 1 }

$name = "Strafe-v$version"
$stage = Join-Path $root "dist/$name"
$zip = Join-Path $root "dist/$name.zip"
Remove-Item $stage -Recurse -Force -ErrorAction SilentlyContinue
Remove-Item $zip -Force -ErrorAction SilentlyContinue

$plugin = Join-Path $stage "server-files/addons/counterstrikesharp/plugins/Strafe"
$extras = Join-Path $stage "extras"
New-Item -ItemType Directory -Force -Path $plugin, $extras, (Join-Path $extras "center-hud-assets") | Out-Null

$bin = Join-Path $root "Strafe/bin/Release/$tfm"
Copy-Item (Join-Path $bin "Strafe.dll"), (Join-Path $bin "Strafe.deps.json") $plugin
Copy-Item (Join-Path $root "README.md"), (Join-Path $root "PLAYER_GUIDE.md"), (Join-Path $root "LICENSE") $stage
Copy-Item (Join-Path $root "assets/*.png") (Join-Path $extras "center-hud-assets")

@"
// Add the Strafe HUD addon to MultiAddonManager's client addons in
// game/csgo/cfg/multiaddonmanager/multiaddonmanager.cfg
// (append with a comma if you already list other client addons)
mm_client_extra_addons "$WorkshopId"
"@ | Set-Content -Path (Join-Path $extras "multiaddonmanager.cfg.example") -Encoding ascii

# Not Compress-Archive: Windows PowerShell 5.1 writes "\" into entry names, which Linux unzip turns into
# files literally named "server-files\addons\...". Entries here always use "/".
Add-Type -AssemblyName System.IO.Compression
Add-Type -AssemblyName System.IO.Compression.FileSystem -ErrorAction SilentlyContinue
$fs = [System.IO.File]::Open($zip, [System.IO.FileMode]::CreateNew)
$archive = New-Object System.IO.Compression.ZipArchive($fs, [System.IO.Compression.ZipArchiveMode]::Create)
try {
    foreach ($f in Get-ChildItem $stage -Recurse -File) {
        $entry = $f.FullName.Substring($stage.Length + 1).Replace('\', '/')
        [System.IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $f.FullName, $entry, [System.IO.Compression.CompressionLevel]::Optimal) | Out-Null
    }
}
finally {
    $archive.Dispose()
    $fs.Dispose()
}
Write-Output "packed $zip ($([math]::Round((Get-Item $zip).Length / 1KB)) KB)"
