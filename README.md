# Strafe — keystrokes & live shot accuracy for CS2

A CounterStrikeSharp plugin that gives every player two HUD panels:

* **Keystrokes** (bottom-left): W A S D, SHIFT, CTRL, SPACE, M1, M2 light up as they are pressed.
* **Accuracy card** (bottom-centre): your speed against the speed your weapon is accurate at, a verdict
  (ACCURATE / MOVING / AIRBORNE, optionally RECOIL), a speed bar, the slowdown from being tagged, and your
  last 10 shots as coloured dots.

Everything runs on the server. Players install nothing by hand: the HUD layout is a small Steam Workshop
addon (26 KB) that the game downloads when they join. No client files are modified and nothing reads game
memory, so it is VAC-safe in the same way any community server HUD is.

Players: see **PLAYER_GUIDE.md** for what everything on screen means.

Prebuilt release zips are on the [Releases](https://github.com/dontlookgit/strafe/releases) page.

---

## Requirements

| What | Version | Why |
| --- | --- | --- |
| [Metamod:Source](https://www.sourcemm.net/downloads.php?branch=dev) | 2.0 (dev builds) | loads CounterStrikeSharp and MultiAddonManager |
| [CounterStrikeSharp](https://github.com/roflmuffin/CounterStrikeSharp/releases) | **1.0.381 or newer** (with runtime) | the plugin; needs the custom HUD API added in 1.0.374 |
| [MultiAddonManager](https://github.com/Source2ZE/MultiAddonManager/releases) | 1.7.5 or newer | makes players download the HUD addon when they join |

Linux servers: MultiAddonManager comes in a `steamrt3` and a `steamrt4` build, and you must use the one
matching your server's Steam Runtime. Hosts differ (DatHost, for example, runs Steam Runtime 3). To check:
`/etc/os-release` says `Steam Runtime 3` or `4`, and some plugins print it at startup, e.g. MatchZy logs
`Steam Runtime 3 (sniper)`. If you picked the wrong one, the console shows `[META] Loaded 1 plugin` instead
of 2 and players connect with `[addons:'']`.

## Install

1. Download the latest `Strafe-v*.zip` from
   [Releases](https://github.com/dontlookgit/strafe/releases) and unpack it.
2. Install Metamod:Source and CounterStrikeSharp if you have not already (see their docs).
3. Copy everything inside **`server-files/`** from the zip into your server's `game/csgo/` folder.
   You should end up with:
   ```
   game/csgo/addons/counterstrikesharp/plugins/Strafe/Strafe.dll
   game/csgo/addons/counterstrikesharp/plugins/Strafe/Strafe.deps.json
   ```
4. Install MultiAddonManager and add the Strafe HUD addon to its **client** addon list in
   `game/csgo/cfg/multiaddonmanager/multiaddonmanager.cfg`:
   ```
   mm_client_extra_addons "3855112289"
   ```
   It is `mm_client_extra_addons`, **not** `mm_extra_addons`: the server itself does not need the addon,
   only the players do. If you already list other client addons, separate the IDs with commas.
   If you built and published your own HUD addon (see
   [hud/README.md](https://github.com/dontlookgit/strafe/blob/main/hud/README.md)), use its Workshop ID
   instead.
   The plugin and the Workshop HUD must be updated together: the layout path changed in 0.3.0.
5. Restart the server. In the console you should see:
   ```
   [MultiAddonManager] Plugin loaded successfully!
   Finished loading plugin Strafe - Keystrokes & Accuracy
   [META] Loaded 2 plugins.
   ```
6. Join. The game downloads the addon first, then the HUD appears.

### Upgrading from 0.2.0

The project name and plugin paths changed in 0.3.0. Remove the previous plugin folder and its config folder,
install the new `Strafe` files, and update the Workshop HUD item at the same time. The HUD layout path changed,
so an old Workshop build will not work with the new plugin.

Workshop page of the reference HUD addon:
<https://steamcommunity.com/sharedfiles/filedetails/?id=3855112289>

## Configuration

The config is created on first load at
`game/csgo/addons/counterstrikesharp/configs/plugins/Strafe/Strafe.json`. Restart the server or reload the
plugin (`css_plugins reload Strafe`) after editing it.

| Key | Default | Meaning |
| --- | --- | --- |
| `HudMode` | `"layout"` | `layout` = the Workshop-addon HUD (recommended). `center` = old centre-screen text HUD that needs no addon but flickers about once a second. |
| `KeysOnByDefault` | `true` | Keystroke panel on for new players. |
| `AccuracyOnByDefault` | `true` | Accuracy card on for new players. |
| `RecoilOnByDefault` | `false` | Count leftover recoil in the verdict (RECOIL) for new players. Players toggle it with `!recoil`. |
| `RecoilExcessRatio` | `0.25` | With recoil on: a shot is RECOIL when the leftover recoil is more than this × the weapon's best inaccuracy. Lower = stricter. |
| `ShotHistory` | `10` | Shots remembered per player (the card shows the last 10). |
| `KeysX` / `KeysY` | `0` / `6` | Default position of the keystroke panel, 0–15. X moves it right, Y moves it up. |
| `AccuracyY` | `5` | Default height of the accuracy card, 0–15. |
| `HudUpdateTicks` | `2` | `center` mode only: ticks between refreshes. The layout HUD updates every tick and only sends what changed. |
| `AssetBaseUrl` | `""` | `center` mode only: URL of a web server hosting the PNGs in `extras/center-hud-assets/` for an image-based centre HUD. Empty = text only. |
| `Debug` | `false` | Print every shot's raw numbers to the server console. |

## Commands

Every `css_x` command can also be typed in chat as `!x`.

| Command | Who | What it does |
| --- | --- | --- |
| `!keys` | everyone | Toggle your keystroke panel. |
| `!acc` | everyone | Toggle your accuracy card. |
| `!recoil` | everyone | Toggle whether leftover recoil counts against your shots. |
| `!hudpos keys <x> <y>` | everyone | Move your keystroke panel (0–15 each). |
| `!hudpos acc <y>` | everyone | Move your accuracy card up/down (0–15). |
| `!shots` | everyone | Print your recent shots with the full breakdown to your console. |
| `!shotsclear` | everyone | Clear your shot history. |
| `!hudmode layout\|center` | admin (`@css/config`) | Switch the HUD type for the whole server until restart. |
| `!hudrebuild` | admin (`@css/config`) | Recreate the HUD if players see the boxes but no text. |
| `!hudrate <1-64>` | admin (`@css/config`) | `center` mode refresh interval until restart. |

Per-player settings (`!keys`, `!recoil`, `!hudpos`, …) last until the player disconnects.

## Troubleshooting

**Nobody sees the HUD.**
Look for this line in the server console when a player connects:
`Sending S2C_CONNECTION to … [addons:'3855112289']`. If the brackets are empty (`[addons:'']`),
MultiAddonManager is not handing out the addon: check `mm_client_extra_addons`, that MultiAddonManager
loaded (`meta list`), and that your MultiAddonManager build is recent enough for the current CS2 update.
While you fix it, `!hudmode center` gives everyone the text HUD, which needs no addon.

**One player does not see it.**
They may have declined the download, or Steam has not finished it. Have them reconnect.

**Boxes show but the text is empty.**
A known CS2 quirk after players join. The plugin works around it automatically a moment after each
join; if it still happens, an admin can run `!hudrebuild`.

**The HUD sits on top of something.**
Move it with `!hudpos`, then put the values you like in `KeysX` / `KeysY` / `AccuracyY`.

**After a CS2 update the HUD vanished.**
Update CounterStrikeSharp, Metamod and MultiAddonManager first; they all depend on game offsets that
updates can move.

## How it works (short version)

CS2 has a `custom_hud_layout` entity: the server points it at a Panorama layout the client already has and
then sets per-player CSS classes and text on it. The layout (`strafe_hud.xml` + two stylesheets) ships in the
Workshop addon; the plugin only sends changes like "W is pressed" or "speed bar at 40%". That is why the HUD
never flickers, unlike `PrintToCenterHtml`.

Accuracy uses the weapon's own data: a gun is fully accurate at or below 34% of its max speed and fully
inaccurate from 95%; the plugin reads your speed, the weapon's base inaccuracy, the leftover recoil
penalty, whether you are on the ground, crouched or scoped, and the tag slowdown (`VelocityModifier`).
Each shot is judged at the moment the game fires it.

## Repository layout

| Path | What it is |
| --- | --- |
| `Strafe/` | The CounterStrikeSharp plugin (C# / .NET 10). |
| `hud/` | Panorama HUD addon source and build scripts. |
| `assets/` | Generated PNGs for the optional center HUD. |
| `assets-src/` | Source keycap images used by `tools/resize_assets.ps1`. |
| `tools/` | Asset/HUD generators and release packaging. |
| `server/` | Optional dedicated-server pre-launch hook. |
| `deploy.ps1` | Dev helper: build and copy the plugin into a Docker container. |

## Building from source

Requirements:

* **.NET 10 SDK** for the plugin.
* **Python 3** only for the HUD CSS generator and the optional asset generator.
* **PowerShell 7 or Windows PowerShell 5.1** for the packaging scripts (`pwsh` on Linux/macOS).
* **Counter-Strike 2 Workshop Tools** only if you want to rebuild the client HUD addon.

Build the plugin:

```bash
dotnet build Strafe/Strafe.csproj -c Release
```

The output is `Strafe/bin/Release/net10.0/Strafe.dll` and `Strafe.deps.json`. Release builds are deterministic
and do not embed local source paths.

Package a server release zip:

```bash
pwsh -File tools/package.ps1
# Windows PowerShell:
powershell -File tools\package.ps1
```

The zip lands in `dist/Strafe-v<version>.zip` and contains `README.md`, `PLAYER_GUIDE.md`, `LICENSE`, the
plugin files under `server-files/`, and `extras/multiaddonmanager.cfg.example`.

Rebuild the HUD addon (Windows + Workshop Tools):

```powershell
powershell -File hud/build.ps1
```

See the [HUD build guide](https://github.com/dontlookgit/strafe/blob/main/hud/README.md) for the Workshop Tools
setup and publishing steps. The build writes compiled output into your CS2 install; the only repository file
it regenerates is `hud/styles/strafe_hud_gen.css`.

Regenerate the optional center-HUD images:

```bash
python tools/gen_assets.py assets
powershell -File tools/resize_assets.ps1   # Windows only (uses System.Drawing)
```

Development helpers:

* `deploy.ps1` builds the plugin and copies it into a running Docker container. Pass `-Container` or set
  `STRAFE_CONTAINER` if your container is not named `strafe-cs2`.
* `server/pre.sh` is an optional pre-launch hook for a CS2 Docker image; see
  [server/README.md](https://github.com/dontlookgit/strafe/blob/main/server/README.md).

Performance and correctness checks:

```powershell
pwsh -File tests/run.ps1
pwsh -File benchmarks/run.ps1 -Samples 11 -Warmup 3 -TargetMs 300
```

The benchmark replays one minute of a 20-player, 64-tick server through the managed HUD hot paths and reports
median/spread plus allocations. The golden test suite checks byte-for-byte HUD/layout output, numeric formatting,
and slot-churn memory retention. See `PERF_LOG.md` for baseline numbers, profiles, and the optimization record.

No build output (`bin/`, `obj/`, `dist/`) is committed; the repository is source-only.

## License and credits

MIT, see `LICENSE`.

The `custom_hud_layout` approach follows the notes of
[cs2-ui-kit](https://github.com/nvmxre/cs2-ui-kit) (MIT). CounterStrikeSharp, Metamod:Source and
MultiAddonManager are separate projects under their own licenses.
