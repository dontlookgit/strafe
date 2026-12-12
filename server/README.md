# Server helpers

`pre.sh` is a pre-launch hook for a CS2 dedicated server container (for example the
[joedwards32/cs2](https://github.com/joedwards32/CS2) image). It runs after SteamCMD updates and before the
server starts, and does two things:

1. Adds `Game csgo/addons/metamod` to `game/csgo/gameinfo.gi` if a CS2 update removed it, so Metamod and
   CounterStrikeSharp still load.
2. Writes a small practice config to `game/csgo/cfg/gamemode_competitive_server.cfg` (infinite ammo, free
   money, respawns, warmup).

## Use

Copy the script into the pre-hook directory used by your image and make it executable, for example:

```bash
chmod +x pre.sh
```

The image must provide `STEAMAPPDIR` (the dedicated server root). Check your image's documentation for the
exact hook location; for the image above it is usually mounted or copied next to the container entrypoint and
run as a pre-hook.

The practice settings are optional. Delete or edit the `gamemode_competitive_server.cfg` block if you want a
normal competitive server.
