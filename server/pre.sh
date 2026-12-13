#!/bin/bash
# strafe pre-hook: runs before every CS2 launch (after SteamCMD updates), so CS2 updates
# that overwrite gameinfo.gi don't silently unload Metamod / CounterStrikeSharp.

GI="${STEAMAPPDIR}/game/csgo/gameinfo.gi"
if [[ -f "$GI" ]] && ! grep -q "csgo/addons/metamod" "$GI"; then
    # gameinfo.gi ships with CRLF line endings, so allow an optional \r before end of line.
    sed -i '0,/^\([[:space:]]*\)Game[[:space:]]\+csgo\(\r\?\)$/s//\1Game\tcsgo\/addons\/metamod\2\n&/' "$GI"
    if grep -q "csgo/addons/metamod" "$GI"; then
        echo "pre-hook: patched gameinfo.gi for Metamod"
    else
        echo "pre-hook: ERROR could not patch gameinfo.gi - Metamod will not load"
    fi
else
    echo "pre-hook: gameinfo.gi already has Metamod"
fi

# Practice settings, auto-run after the competitive gamemode cfg.
cat > "${STEAMAPPDIR}/game/csgo/cfg/gamemode_competitive_server.cfg" <<'EOF'
mp_warmuptime 99999
mp_warmup_pausetimer 1
mp_do_warmup_period 1
sv_infinite_ammo 1
mp_buy_anywhere 1
mp_buytime 99999
mp_startmoney 16000
mp_maxmoney 16000
mp_respawn_on_death_ct 1
mp_respawn_on_death_t 1
mp_autoteambalance 0
mp_limitteams 0
bot_dont_shoot 1
mp_warmup_start
EOF
