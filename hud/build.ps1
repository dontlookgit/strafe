# Builds the Strafe HUD Workshop addon (Panorama layout + styles) with the CS2 Workshop Tools resource compiler.
#
#   powershell -File hud\build.ps1
#   powershell -File hud\build.ps1 -Cs2 "D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive"
#
# Source is copied to content\csgo_addons\strafe, compiled output lands in game\csgo_addons\strafe (what gets
# published to the Workshop). Needs: CS2 -> Settings -> "Install Counter-Strike Workshop Tools".
# Approach adapted from nvmxre/cs2-ui-kit (MIT).

param(
    [string]$Cs2 = "",
    [string]$Addon = "strafe"
)

$ErrorActionPreference = "Stop"
$hud = Split-Path -Parent $MyInvocation.MyCommand.Path
$root = Split-Path -Parent $hud

if (-not $Cs2) {
    $roots = @("C:\Program Files (x86)\Steam")
    $vdf = "C:\Program Files (x86)\Steam\steamapps\libraryfolders.vdf"
    if (Test-Path $vdf) {
        foreach ($line in (Select-String -Path $vdf -Pattern '"path"\s+"(.+?)"' -AllMatches)) {
            foreach ($m in $line.Matches) { $roots += $m.Groups[1].Value.Replace('\\', '\') }
        }
    }
    foreach ($r in $roots) {
        $candidate = Join-Path $r "steamapps/common/Counter-Strike Global Offensive"
        if (Test-Path $candidate) { $Cs2 = $candidate; break }
    }
}
if (-not $Cs2 -or -not (Test-Path $Cs2)) { Write-Output "CS2 not found. Pass -Cs2 <path>"; exit 1 }

$compiler = Join-Path $Cs2 "game/bin/win64/resourcecompiler.exe"
if (-not (Test-Path $compiler)) { Write-Output "Workshop Tools are not installed (no resourcecompiler.exe)"; exit 1 }

# The generator is plain Python 3; accept the usual command names on Windows and Unix.
$python = $null
foreach ($candidate in @("python", "python3", "py")) {
    $cmd = Get-Command $candidate -ErrorAction SilentlyContinue
    if ($cmd) { $python = $cmd.Source; break }
}
if (-not $python) { Write-Output "Python 3 not found on PATH (needed for tools/gen_hud_css.py)"; exit 1 }

# Generated classes (gauge widths, position presets).
& $python (Join-Path $root "tools/gen_hud_css.py") (Join-Path $hud "styles/strafe_hud_gen.css")
if ($LASTEXITCODE -ne 0) { Write-Output "gen_hud_css.py failed"; exit 1 }

$content = Join-Path $Cs2 "content/csgo_addons/$Addon"
$game = Join-Path $Cs2 "game/csgo_addons/$Addon"
$layoutDir = Join-Path $content "panorama/layout/custom_game"
$styleDir = Join-Path $content "panorama/styles/custom_game"
Remove-Item (Join-Path $content "panorama") -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force -Path $layoutDir, $styleDir, $game | Out-Null

Copy-Item (Join-Path $hud "layout/*.xml") $layoutDir -Force
Copy-Item (Join-Path $hud "styles/*.css") $styleDir -Force
Copy-Item (Join-Path $hud "addoninfo.txt") $game -Force

# Fresh timestamps and no old output: otherwise the compiler may answer "skipped" and keep a stale layout.
Get-ChildItem $layoutDir, $styleDir -File | ForEach-Object { $_.LastWriteTime = Get-Date }
Remove-Item (Join-Path $game "panorama") -Recurse -Force -ErrorAction SilentlyContinue

$failed = $false
foreach ($f in Get-ChildItem $styleDir -Filter *.css) {
    & $compiler -i $f.FullName -f -r
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}
foreach ($f in Get-ChildItem $layoutDir -Filter *.xml) {
    & $compiler -i $f.FullName -f -r
    if ($LASTEXITCODE -ne 0) { $failed = $true }
}

$built = Get-ChildItem (Join-Path $game "panorama") -Recurse -File -ErrorAction SilentlyContinue
Write-Output ""
Write-Output "Built $($built.Count) file(s) into $game"
$built | ForEach-Object { Write-Output "  $($_.FullName.Substring($game.Length + 1))" }
if ($failed) { Write-Output "One or more files FAILED to compile (see above)"; exit 1 }
