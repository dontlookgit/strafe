# Development only: copies the compiled HUD (from hud/build.ps1) into your CS2 client as loose files, so you can
# test it before publishing the Workshop addon. Launch CS2 with -insecure while these files are there (VAC off for
# that session; your test server must accept insecure clients). Restart CS2 after each reinstall: Panorama caches
# layouts for the whole session.
#
#   powershell -File hud\dev_install.ps1            # copy in
#   powershell -File hud\dev_install.ps1 -Remove    # take them out again before playing on VAC servers

param(
    [string]$Cs2 = "C:\Program Files (x86)\Steam\steamapps\common\Counter-Strike Global Offensive",
    [string]$Addon = "strafe",
    [switch]$Remove
)

$ErrorActionPreference = "Stop"
$src = Join-Path $Cs2 "game/csgo_addons/$Addon/panorama"
$dst = Join-Path $Cs2 "game/csgo/panorama"
$files = @(
    "layout/custom_game/strafe_hud.vxml_c",
    "styles/custom_game/strafe_hud.vcss_c",
    "styles/custom_game/strafe_hud_gen.vcss_c"
)

foreach ($f in $files) {
    $target = Join-Path $dst $f
    if ($Remove) {
        if (Test-Path $target) { Remove-Item $target -Force; Write-Output "removed $target" }
        continue
    }
    $from = Join-Path $src $f
    if (-not (Test-Path $from)) { Write-Output "missing $from - run hud\build.ps1 first"; exit 1 }
    New-Item -ItemType Directory -Force -Path (Split-Path -Parent $target) | Out-Null
    Copy-Item $from $target -Force
    Write-Output "installed $target"
}

if ($Remove) {
    # Drop the folders we created, only if empty.
    foreach ($d in @("layout/custom_game", "styles/custom_game", "layout", "styles", "")) {
        $p = Join-Path $dst $d
        if ((Test-Path $p) -and -not (Get-ChildItem $p -Force)) { Remove-Item $p -Force }
    }
}
