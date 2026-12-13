# Strafe HUD addon

This is the client-side HUD that players download from the Steam Workshop. It is a CS2 Panorama
`custom_hud_layout` addon: the server plugin (`Strafe/LayoutHud.cs`) creates a `custom_hud_layout` entity
pointed at `panorama/layout/custom_game/strafe_hud.xml`, then sends per-player CSS classes and dialog variables.
The server never sends markup, pixel sizes or positions.

## Files

| Path | What it is |
| --- | --- |
| `layout/strafe_hud.xml` | The layout. Only `Panel`, `Label`, `Image` and `Button` panels are allowed. |
| `styles/strafe_hud.css` | The hand-written styles. |
| `styles/strafe_hud_gen.css` | Generated per-value classes (gauge widths, position presets). Do not edit by hand. |
| `addoninfo.txt` | Tells the Workshop Tools this is a non-playable addon. |
| `preview.png` | Workshop/preview image. |

## Rules for `custom_hud_layout`

These are CS2 limitations, not style choices:

* The root panel must not have an `id`.
* Visibility is toggled on `#strafe_keys` and `#strafe_acc` with the `shown` class.
* No inline `style=""` attributes; everything lives in the stylesheets.
* No comma selectors, no flexbox, no keyframes without quoted names.
* Nothing may take the mouse: `hittest="false"` everywhere.

## Build

Requirements:

* Counter-Strike 2 with **Counter-Strike 2 Workshop Tools** installed (Steam → CS2 → Properties →
  Installed Files → Workshop Tools).
* Python 3 on `PATH` (only for the small CSS generator).

From the repository root:

```powershell
powershell -File hud/build.ps1
# or point it at a non-default Steam library:
powershell -File hud/build.ps1 -Cs2 "D:\SteamLibrary\steamapps\common\Counter-Strike Global Offensive"
```

The script regenerates `styles/strafe_hud_gen.css` in this repository, copies `layout/` and `styles/` into the
CS2 install, runs the resource compiler, and writes the compiled addon to:

```text
<CS2>/game/csgo_addons/strafe
```

That folder is what the Workshop Manager publishes. The hand-written layout and styles are not modified.

## Publish

1. Open **Workshop Manager** in the CS2 Workshop Tools.
2. Select the `strafe` addon and publish it.
3. If this is a new Workshop item, copy its ID into:
   * `tools/package.ps1` (`$WorkshopId`), so the release zip's example config uses it;
   * the install instructions in `README.md`;
   * your server's `game/csgo/cfg/multiaddonmanager/multiaddonmanager.cfg`.

Updating an existing Workshop item keeps the same item ID. The plugin and the Workshop item must be updated
together because the layout path is now `panorama/layout/custom_game/strafe_hud.xml`.

The public listing for the reference HUD is
<https://steamcommunity.com/sharedfiles/filedetails/?id=3855112289>.

## Test locally before publishing

`hud/dev_install.ps1` copies the compiled Panorama files into your CS2 client as loose files:

```powershell
powershell -File hud/dev_install.ps1
```

Launch CS2 with `-insecure` while those files are installed. Restart CS2 after each reinstall because
Panorama caches layouts for the whole session. Remove the files before playing on VAC-protected servers:

```powershell
powershell -File hud/dev_install.ps1 -Remove
```
