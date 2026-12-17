using System.Text.Json.Serialization;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Core.Attributes.Registration;
using CounterStrikeSharp.API.Modules.Admin;
using CounterStrikeSharp.API.Modules.Commands;

namespace Strafe;

public sealed class StrafeConfig : BasePluginConfig
{
    [JsonPropertyName("HudUpdateTicks")] public int HudUpdateTicks { get; set; } = 2;
    [JsonPropertyName("ShotHistory")] public int ShotHistory { get; set; } = 10;
    /// <summary>Shot counts as "RECOIL" when leftover recoil penalty (above base) exceeds base inaccuracy × this.</summary>
    [JsonPropertyName("RecoilExcessRatio")] public float RecoveringRatio { get; set; } = 0.25f;
    [JsonPropertyName("KeysOnByDefault")] public bool KeysOnByDefault { get; set; } = true;
    [JsonPropertyName("AccuracyOnByDefault")] public bool AccuracyOnByDefault { get; set; } = true;
    /// <summary>Count leftover recoil in the verdict (RECOIL) and quality. Players toggle it with !recoil.</summary>
    [JsonPropertyName("RecoilOnByDefault")] public bool RecoilOnByDefault { get; set; } = false;
    /// <summary>Log raw per-shot numbers to the server console.</summary>
    [JsonPropertyName("Debug")] public bool Debug { get; set; } = false;
    /// <summary>Center mode only: base URL of a web server hosting the PNGs from assets/. Empty = plain-text center HUD.</summary>
    [JsonPropertyName("AssetBaseUrl")] public string AssetBaseUrl { get; set; } = "";
    /// <summary>
    /// "layout": flicker-free custom_hud_layout HUD (players need the Strafe Workshop addon).
    /// "center": the old center-message HUD (images from AssetBaseUrl, or text when that is empty).
    /// </summary>
    [JsonPropertyName("HudMode")] public string HudMode { get; set; } = "layout";
    /// <summary>Default position presets for the layout HUD, 0-15 (see !hudpos).</summary>
    [JsonPropertyName("KeysX")] public int KeysX { get; set; } = 0;
    [JsonPropertyName("KeysY")] public int KeysY { get; set; } = 6;
    [JsonPropertyName("AccuracyY")] public int AccuracyY { get; set; } = 5;
}

internal sealed class PlayerState
{
    public bool ShowKeys;
    public bool ShowAccuracy;
    public bool IncludeRecoil;
    public int KeysX, KeysY, AccY;
    public int SampledTick = -1;
    public readonly AccuracySnapshot Live = new();
    public readonly List<ShotRecord> Shots = new();
}

public sealed class StrafePlugin : BasePlugin, IPluginConfig<StrafeConfig>
{
    public override string ModuleName => "Strafe - Keystrokes & Accuracy";
    public override string ModuleVersion => "0.4.0";
    public override string ModuleAuthor => "Strafe";
    public override string ModuleDescription => "Keystroke visualizer with live per-shot accuracy feedback";

    public StrafeConfig Config { get; set; } = new();
    private PlayerState?[] _players = new PlayerState?[65];
    private bool _loggedHtmlSize;
    private LayoutHud _hud = null!;

    private bool UseLayout => string.Equals(Config.HudMode, "layout", StringComparison.OrdinalIgnoreCase);

    public void OnConfigParsed(StrafeConfig config)
    {
        config.HudUpdateTicks = Math.Clamp(config.HudUpdateTicks, 1, 32);
        config.ShotHistory = Math.Clamp(config.ShotHistory, 1, 30);
        Config = config;
    }

    public override void Load(bool hotReload)
    {
        _hud = new LayoutHud(msg => Console.WriteLine("[strafe] " + msg));
        RegisterListener<Listeners.OnTick>(OnTick);
        RegisterListener<Listeners.OnClientDisconnect>(slot =>
        {
            if ((uint)slot < (uint)_players.Length) _players[slot] = null;
            _hud.ForgetSlot(slot);
        });
        RegisterListener<Listeners.OnClientPutInServer>(slot => _hud.ResetSlot(slot));
        RegisterListener<Listeners.OnMapEnd>(() =>
        {
            _hud.WorldReady = false;
            _hud.Detach();
        });

        // A hot reload happens on a running map, so entities are safe now; a cold boot waits for round_start.
        if (hotReload && UseLayout)
        {
            _hud.WorldReady = true;
            _hud.Spawn();
        }
    }

    public override void Unload(bool hotReload) => _hud.Remove();

    [GameEventHandler]
    public HookResult OnRoundStart(EventRoundStart ev, GameEventInfo info)
    {
        _hud.WorldReady = true;
        if (UseLayout) _hud.Spawn();
        return HookResult.Continue;
    }

    [GameEventHandler]
    public HookResult OnPlayerConnectFull(EventPlayerConnectFull ev, GameEventInfo info)
    {
        // CS2 blanks a slot's texts when a player takes it; a fresh entity is the only cure (see LayoutHud.Rebuild).
        if (UseLayout) AddTimer(1.5f, () => { if (_hud.WorldReady) _hud.Rebuild(); });
        return HookResult.Continue;
    }

    [GameEventHandler]
    public HookResult OnPlayerSpawn(EventPlayerSpawn ev, GameEventInfo info)
    {
        var p = ev.Userid;
        if (p == null || !p.IsValid) return HookResult.Continue;
        int slot = p.Slot;
        // Classes sent while the client is still building the layout get lost: send everything again, twice.
        _hud.ResetSlot(slot);
        AddTimer(2f, () => _hud.ResetSlot(slot));
        return HookResult.Continue;
    }

    private PlayerState State(CCSPlayerController p)
    {
        int slot = p.Slot;
        if ((uint)slot >= (uint)_players.Length)
            Array.Resize(ref _players, Math.Max(slot + 1, _players.Length * 2));

        if (_players[slot] is not { } st)
        {
            st = new PlayerState
            {
                ShowKeys = Config.KeysOnByDefault,
                ShowAccuracy = Config.AccuracyOnByDefault,
                IncludeRecoil = Config.RecoilOnByDefault,
                KeysX = Config.KeysX,
                KeysY = Config.KeysY,
                AccY = Config.AccuracyY,
            };
            _players[slot] = st;
        }
        return st;
    }

    private static bool IsValidHuman(CCSPlayerController? p) =>
        p != null && p.IsValid && !p.IsBot && !p.IsHLTV && p.Connected == PlayerConnectedState.Connected;

    /// <summary>The pawn whose data this viewer should see: their own if alive, otherwise who they spectate.</summary>
    private static CCSPlayerPawn? ViewedPawn(CCSPlayerController viewer, out CCSPlayerController? owner)
    {
        owner = viewer;
        var own = viewer.PlayerPawn.Value;
        if (own != null && own.IsValid && own.LifeState == (byte)LifeState_t.LIFE_ALIVE) return own;

        var obs = viewer.Pawn.Value?.ObserverServices?.ObserverTarget;
        if (obs == null || !obs.IsValid || obs.Value == null) return null;
        var target = obs.Value.As<CCSPlayerPawn>();
        if (target == null || !target.IsValid) return null;
        owner = target.Controller.Value?.As<CCSPlayerController>();
        return target;
    }

    private void OnTick()
    {
        if (UseLayout)
        {
            LayoutTick();
            return;
        }
        if (Server.TickCount % Config.HudUpdateTicks != 0) return;
        int tick = Server.TickCount;
        float recoveringRatio = Config.RecoveringRatio;

        foreach (var viewer in Utilities.GetPlayers())
        {
            if (!IsValidHuman(viewer)) continue;
            var vs = State(viewer);
            if (!vs.ShowKeys && !vs.ShowAccuracy) continue;

            var pawn = ViewedPawn(viewer, out var owner);
            if (pawn == null || owner == null || !owner.IsValid) continue;

            var os = ReferenceEquals(owner, viewer) ? vs : State(owner);
            SampleOwner(tick, pawn, os);
            // Image HUD when an asset server is configured; the plain-text panel is the fallback.
            var html = string.IsNullOrWhiteSpace(Config.AssetBaseUrl)
                ? HudRenderer.Build(owner.Buttons, os.Live, os.Shots, vs.ShowKeys, vs.ShowAccuracy, recoveringRatio)
                : ImageHud.Build(Config.AssetBaseUrl, owner.Buttons, os.Live, os.Shots, Config.ShotHistory, vs.ShowKeys, vs.ShowAccuracy, recoveringRatio);

            if (Config.Debug && !_loggedHtmlSize)
            {
                _loggedHtmlSize = true;
                Console.WriteLine($"[strafe] center html length: {html.Length} chars");
            }
            viewer.PrintToCenterHtml(html, 1);
        }
    }

    /// <summary>Layout HUD: runs every tick, but only values that changed go over the network.</summary>
    private void LayoutTick()
    {
        var players = Utilities.GetPlayers();
        if (!_hud.HasEntity)
        {
            // A connected player proves a map is loaded (covers a late load without a round start).
            if (players.Count == 0) return;
            _hud.WorldReady = true;
            _hud.Spawn();
            if (!_hud.HasEntity) return;
        }

        int tick = Server.TickCount;
        float recoveringRatio = Config.RecoveringRatio;
        foreach (var viewer in players)
        {
            if (!IsValidHuman(viewer)) continue;
            var vs = State(viewer);
            CCSPlayerController? owner = null;
            var pawn = (vs.ShowKeys || vs.ShowAccuracy) ? ViewedPawn(viewer, out owner) : null;
            if (pawn == null || owner == null || !owner.IsValid)
            {
                _hud.Hide(viewer);
                continue;
            }

            var os = ReferenceEquals(owner, viewer) ? vs : State(owner);
            SampleOwner(tick, pawn, os);
            _hud.Push(viewer, owner.Buttons, os.Live, os.Shots, vs.ShowKeys, vs.ShowAccuracy, recoveringRatio,
                      vs.KeysX, vs.KeysY, vs.AccY);
        }
    }

    /// <summary>Spectators of the same player reuse one sample for this tick.</summary>
    private static void SampleOwner(int tick, CCSPlayerPawn pawn, PlayerState state)
    {
        if (state.SampledTick == tick) return;
        AccuracyModel.Sample(pawn, state.Live);
        state.Live.IncludeRecoil = state.IncludeRecoil;
        state.SampledTick = tick;
    }

    [RequiresPermissions("@css/config")]
    [ConsoleCommand("css_hudrate", "How many server ticks between HUD refreshes (1-64); not saved")]
    [CommandHelper(minArgs: 1, usage: "<ticks>", whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdHudRate(CCSPlayerController? p, CommandInfo cmd)
    {
        if (!int.TryParse(cmd.GetArg(1), out int ticks) || ticks is < 1 or > 64)
        {
            cmd.ReplyToCommand("[strafe] usage: !hudrate 1-64 (64 = once per second)");
            return;
        }
        Config.HudUpdateTicks = ticks;
        cmd.ReplyToCommand($"[strafe] HUD refresh every {ticks} ticks (~{64f / ticks:0.#}/s)");
    }

    [GameEventHandler]
    public HookResult OnWeaponFire(EventWeaponFire ev, GameEventInfo info)
    {
        var shooter = ev.Userid;
        if (shooter == null || !shooter.IsValid) return HookResult.Continue;
        var pawn = shooter.PlayerPawn.Value;
        if (pawn == null || !pawn.IsValid) return HookResult.Continue;

        var snap = new AccuracySnapshot();
        AccuracyModel.Sample(pawn, snap);
        if (!snap.IsGun) return HookResult.Continue;

        var st = State(shooter);
        snap.IncludeRecoil = st.IncludeRecoil;
        // weapon_fire runs before the game adds this shot's own kick (logged: a first shot reads exactly
        // base), so the penalty sampled here is the pre-shot state, which is what decides this bullet.
        if (Config.Debug)
        {
            Console.WriteLine($"[strafe] {shooter.PlayerName} {snap.Weapon} tick={Server.TickCount} " +
                              $"recoilLeft={snap.PenaltyInaccuracy * 1000f:0.00} base={snap.BaseInaccuracy * 1000f:0.00} " +
                              $"move={snap.MoveInaccuracy * 1000f:0.00} air={snap.AirInaccuracy * 1000f:0.00} speed={snap.Speed:0} " +
                              $"ducked={snap.Ducked} shotsFired={pawn.ShotsFired} verdict={snap.Verdict(Config.RecoveringRatio)}");
        }

        st.Shots.Add(new ShotRecord
        {
            State = snap,
            Verdict = snap.Verdict(Config.RecoveringRatio),
            Tick = Server.TickCount,
            ShotInSpray = pawn.ShotsFired + 1,
        });
        while (st.Shots.Count > Config.ShotHistory) st.Shots.RemoveAt(0);
        _hud.InvalidateShots(shooter.Slot);
        return HookResult.Continue;
    }

    /// <summary>Only fires when a bullet damages a player, but carries the engine's own inaccuracy numbers.</summary>
    [GameEventHandler]
    public HookResult OnBulletDamage(EventBulletDamage ev, GameEventInfo info)
    {
        var attacker = ev.Attacker;
        if (attacker == null || !attacker.IsValid) return HookResult.Continue;
        int attackerSlot = attacker.Slot;
        if ((uint)attackerSlot >= (uint)_players.Length || _players[attackerSlot] is not { } st)
            return HookResult.Continue;

        for (int i = st.Shots.Count - 1; i >= 0; i--)
        {
            var shot = st.Shots[i];
            if (Server.TickCount - shot.Tick > 2) break;
            if (shot.HasEngineData) continue;
            shot.HasEngineData = true;
            shot.EngineTotal = ev.InaccuracyTotal;
            shot.EngineMove = ev.InaccuracyMove;
            shot.EngineAir = ev.InaccuracyAir;
            shot.EngineInAir = ev.InAir;
            shot.EngineRecoilIndex = ev.RecoilIndex;
            shot.AimPunchPitch = ev.AimPunchX;
            shot.AimPunchYaw = ev.AimPunchY;
            shot.HitVictim = ev.Victim?.PlayerName;
            if (Config.Debug)
                Console.WriteLine($"[strafe] hit by {attacker.PlayerName}: engine total={ev.InaccuracyTotal * 1000f:0.00} move={ev.InaccuracyMove * 1000f:0.00} " +
                                  $"air={ev.InaccuracyAir * 1000f:0.00} est total={shot.State.TotalInaccuracy * 1000f:0.00} recoilIdx={ev.RecoilIndex:0.0} punch={ev.AimPunchX:0.00},{ev.AimPunchY:0.00}");
            _hud.InvalidateShots(attacker.Slot);
            break;
        }
        return HookResult.Continue;
    }

    [ConsoleCommand("css_hudpos", "Move the layout HUD: !hudpos keys <x 0-15> <y 0-15> | !hudpos acc <y 0-15>")]
    [CommandHelper(minArgs: 2, usage: "keys <x> <y> | acc <y>", whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdHudPos(CCSPlayerController? p, CommandInfo cmd)
    {
        if (p == null) return;
        var st = State(p);
        int Arg(int i, int fallback) => int.TryParse(cmd.GetArg(i), out var v) ? Math.Clamp(v, 0, LayoutHud.PosSteps - 1) : fallback;
        switch (cmd.GetArg(1).ToLowerInvariant())
        {
            case "keys":
                st.KeysX = Arg(2, st.KeysX);
                st.KeysY = Arg(3, st.KeysY);
                cmd.ReplyToCommand($"[strafe] keys at x{st.KeysX} y{st.KeysY} (put KeysX/KeysY in the config to keep it)");
                break;
            case "acc":
                st.AccY = Arg(2, st.AccY);
                cmd.ReplyToCommand($"[strafe] accuracy at y{st.AccY} (put AccuracyY in the config to keep it)");
                break;
            default:
                cmd.ReplyToCommand("[strafe] usage: !hudpos keys <x 0-15> <y 0-15> | !hudpos acc <y 0-15>");
                break;
        }
    }

    [RequiresPermissions("@css/config")]
    [ConsoleCommand("css_hudrebuild", "Recreate the layout HUD entity (if texts are blank)")]
    public void CmdHudRebuild(CCSPlayerController? p, CommandInfo cmd)
    {
        _hud.WorldReady = true;
        _hud.Rebuild();
        cmd.ReplyToCommand(_hud.HasEntity ? "[strafe] HUD rebuilt" : "[strafe] HUD entity could not be created");
    }

    [RequiresPermissions("@css/config")]
    [ConsoleCommand("css_hudmode", "Switch HUD: !hudmode layout | center (not saved)")]
    [CommandHelper(minArgs: 1, usage: "layout|center")]
    public void CmdHudMode(CCSPlayerController? p, CommandInfo cmd)
    {
        var mode = cmd.GetArg(1).ToLowerInvariant();
        if (mode is not ("layout" or "center"))
        {
            cmd.ReplyToCommand("[strafe] usage: !hudmode layout | center");
            return;
        }
        Config.HudMode = mode;
        if (mode == "center")
        {
            _hud.Remove();
            cmd.ReplyToCommand("[strafe] HUD mode: center");
            return;
        }

        // Recreate immediately and drop every memo so the next tick re-sends all panels/classes to each client.
        _hud.WorldReady = true;
        _hud.Rebuild();
        cmd.ReplyToCommand(_hud.HasEntity
            ? "[strafe] HUD mode: layout (HUD entity rebuilt)"
            : "[strafe] HUD mode: layout, but the HUD entity could not be created; check the server log");
    }

    [ConsoleCommand("css_recoil", "Toggle whether leftover recoil counts against your accuracy")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdRecoil(CCSPlayerController? p, CommandInfo cmd)
    {
        if (p == null) return;
        var st = State(p);
        st.IncludeRecoil = !st.IncludeRecoil;
        cmd.ReplyToCommand(st.IncludeRecoil
            ? "[strafe] recoil ON: shots fired before the gun has recovered show as RECOIL"
            : "[strafe] recoil OFF: only movement and jumping count");
    }

    [ConsoleCommand("css_keys", "Toggle the keystroke display")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdKeys(CCSPlayerController? p, CommandInfo cmd)
    {
        if (p == null) return;
        var st = State(p);
        st.ShowKeys = !st.ShowKeys;
        cmd.ReplyToCommand($"[strafe] keystrokes {(st.ShowKeys ? "ON" : "OFF")}");
    }

    [ConsoleCommand("css_acc", "Toggle the accuracy display")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdAcc(CCSPlayerController? p, CommandInfo cmd)
    {
        if (p == null) return;
        var st = State(p);
        st.ShowAccuracy = !st.ShowAccuracy;
        cmd.ReplyToCommand($"[strafe] accuracy {(st.ShowAccuracy ? "ON" : "OFF")}");
    }

    [ConsoleCommand("css_shots", "Print your recent shots with full accuracy breakdown to console")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdShots(CCSPlayerController? p, CommandInfo cmd)
    {
        if (p == null) return;
        var st = State(p);
        p.PrintToConsole("---- strafe shot log (oldest first) ----");
        p.PrintToConsole("verdict    weapon       speed  limit  slow  base recoil move   air  total  (inaccuracy x1000)  | engine total/move/air  punch");
        foreach (var s in st.Shots)
        {
            var a = s.State;
            string engine = s.HasEngineData
                ? $"| {s.EngineTotal * 1000,6:0.0}/{s.EngineMove * 1000,5:0.0}/{s.EngineAir * 1000,5:0.0}  {s.AimPunchPitch:0.00},{s.AimPunchYaw:0.00}  hit {s.HitVictim}"
                : "| (no hit: engine data only on damage)";
            p.PrintToConsole($"{HudRenderer.VerdictText(s.Verdict),-10} {a.Weapon,-11} {a.Speed,6:0} {a.AccurateSpeed,6:0} {a.VelocityModifier * 100,4:0}% {a.BaseInaccuracy * 1000,5:0.0} {a.PenaltyInaccuracy * 1000,5:0.0} {a.MoveInaccuracy * 1000,5:0.0} {a.AirInaccuracy * 1000,5:0.0} {a.TotalInaccuracy * 1000,6:0.0}  {engine}");
        }
        int acc = st.Shots.Count(s => s.Verdict == ShotVerdict.Accurate);
        p.PrintToConsole($"accurate {acc}/{st.Shots.Count}");
        cmd.ReplyToCommand("[strafe] shot log printed to console");
    }

    [ConsoleCommand("css_shotsclear", "Clear your shot history")]
    [CommandHelper(whoCanExecute: CommandUsage.CLIENT_ONLY)]
    public void CmdClear(CCSPlayerController? p, CommandInfo cmd)
    {
        if (p == null) return;
        State(p).Shots.Clear();
        _hud.InvalidateShots(p.Slot);
        cmd.ReplyToCommand("[strafe] shot history cleared");
    }
}
