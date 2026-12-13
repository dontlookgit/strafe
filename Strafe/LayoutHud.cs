using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Extensions;

namespace Strafe;

/// <summary>
/// The flicker-free HUD: one <c>custom_hud_layout</c> entity showing hud/layout/strafe_hud.xml, which players get
/// from the Strafe Workshop addon. The server cannot send markup, sizes or positions, only per-player text
/// (dialog variables) and CSS classes, so every value the HUD shows is a class or a label text.
///
/// Every value sent is remembered per slot and only re-sent when it changes, which keeps network traffic
/// tiny even when pushing every tick. That memo must be dropped whenever the client may have lost state: a new
/// entity, a player taking the slot, a spawn (the client may still be loading the layout), see hud/README.md.
/// </summary>
internal sealed class LayoutHud
{
    /// <summary>Full path of the layout <b>source</b>, extension included, or the client silently draws nothing.</summary>
    public const string LayoutPath = "panorama/layout/custom_game/strafe_hud.xml";
    public const int GaugeLevels = 50;  // tools/gen_hud_css.py
    public const int DotSlots = 10;     // hud/layout/strafe_hud.xml d0..d9
    public const int PosSteps = 16;     // tools/gen_hud_css.py x0..x15 / y0..y15

    private sealed class SlotMemo
    {
        public readonly Dictionary<string, string> Sent = new();
        /// <summary>Re-send everything on the next push, even values that look unchanged.</summary>
        public bool Force = true;
    }

    private readonly Action<string> _log;
    private readonly Dictionary<int, SlotMemo> _memo = new();
    private CCSCustomHudLayout? _entity;

    public LayoutHud(Action<string> log) => _log = log;

    /// <summary>
    /// Entities may be touched. Not before the first round start of a cold boot: an early entity-list call fails,
    /// and CounterStrikeSharp caches that failure for the life of the process.
    /// </summary>
    public bool WorldReady { get; set; }

    public bool HasEntity => _entity is not null && _entity.IsValid;

    // ── entity lifecycle ────────────────────────────────────────────────────────

    public void Spawn()
    {
        if (!WorldReady || HasEntity) return;
        try
        {
            // Leftovers from an earlier load or a crash: our layout, not referenced by us. Other plugins' are left alone.
            foreach (var old in Utilities.FindAllEntitiesByDesignerName<CCSCustomHudLayout>("custom_hud_layout"))
                if (old.IsValid && string.Equals(old.StrLayout, LayoutPath, StringComparison.OrdinalIgnoreCase))
                    old.Remove();

            var e = Utilities.CreateEntityByName<CCSCustomHudLayout>("custom_hud_layout");
            if (e is null || !e.IsValid)
            {
                _log("could not create custom_hud_layout");
                return;
            }
            e.StrLayout = LayoutPath;
            e.DispatchSpawn();
            _entity = e;
            _memo.Clear();
            _log($"hud entity {e.Index} spawned");
        }
        catch (Exception ex)
        {
            _log($"hud spawn failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Recreate the entity. Works around CS2 1.41.8.x clearing a slot's text "is set" flags when a player joins
    /// (texts stay blank until the entity is new; CounterStrikeSharp PR #1434).
    /// </summary>
    public void Rebuild()
    {
        Remove();
        Spawn();
    }

    public void Remove()
    {
        if (HasEntity) _entity!.Remove();
        Detach();
    }

    /// <summary>The map took the entity with it.</summary>
    public void Detach()
    {
        _entity = null;
        _memo.Clear();
    }

    public void ResetSlot(int slot)
    {
        if (_memo.TryGetValue(slot, out var m)) m.Force = true;
    }

    public void ForgetSlot(int slot) => _memo.Remove(slot);

    // ── primitives ──────────────────────────────────────────────────────────────

    private SlotMemo Memo(CCSPlayerController p)
    {
        if (!_memo.TryGetValue(p.Slot, out var m)) _memo[p.Slot] = m = new SlotMemo();
        return m;
    }

    private void Text(CCSPlayerController p, SlotMemo m, string panelId, string value)
    {
        string key = "t|" + panelId;
        if (!m.Force && m.Sent.TryGetValue(key, out var old) && old == value) return;
        m.Sent[key] = value;
        _entity!.SetDialogVariableStringForPlayer(p, panelId, "text", value);
    }

    private void Class(CCSPlayerController p, SlotMemo m, string panelId, string cls, bool on)
    {
        string key = "c|" + panelId + "|" + cls;
        string v = on ? "1" : "0";
        if (!m.Force && m.Sent.TryGetValue(key, out var old) && old == v) return;
        m.Sent[key] = v;
        _entity!.SetHasClassForPlayer(p, panelId, cls, on);
    }

    /// <summary>One class out of a group (<paramref name="prefix"/> + value) on a panel; null clears the group.</summary>
    private void Variant(CCSPlayerController p, SlotMemo m, string panelId, string prefix, string? value)
    {
        string key = "v|" + panelId + "|" + prefix;
        m.Sent.TryGetValue(key, out var old);
        if (!m.Force && old == value) return;
        if (old is not null && old != value) _entity!.SetHasClassForPlayer(p, panelId, prefix + old, false);
        if (value is null) m.Sent.Remove(key);
        else
        {
            m.Sent[key] = value;
            _entity!.SetHasClassForPlayer(p, panelId, prefix + value, true);
        }
    }

    // ── the HUD ─────────────────────────────────────────────────────────────────

    public void Hide(CCSPlayerController viewer)
    {
        if (!HasEntity) return;
        var m = Memo(viewer);
        Class(viewer, m, "strafe_keys", "shown", false);
        Class(viewer, m, "strafe_acc", "shown", false);
        // Force stays set: the next Push must still re-send everything else.
    }

    public void Push(CCSPlayerController viewer, PlayerButtons buttons, AccuracySnapshot s, IReadOnlyList<ShotRecord> shots,
                     bool showKeys, bool showAcc, float recoveringRatio, int keysX, int keysY, int accY)
    {
        if (!HasEntity) return;
        var m = Memo(viewer);

        Class(viewer, m, "strafe_keys", "shown", showKeys);
        Class(viewer, m, "strafe_acc", "shown", showAcc);

        if (showKeys)
        {
            Variant(viewer, m, "strafe_keys", "x", Pos(keysX));
            Variant(viewer, m, "strafe_keys", "y", Pos(keysY));
            Key(viewer, m, buttons, PlayerButtons.Forward, "k_w");
            Key(viewer, m, buttons, PlayerButtons.Moveleft, "k_a");
            Key(viewer, m, buttons, PlayerButtons.Back, "k_s");
            Key(viewer, m, buttons, PlayerButtons.Moveright, "k_d");
            Key(viewer, m, buttons, PlayerButtons.Speed, "k_shift");
            Key(viewer, m, buttons, PlayerButtons.Duck, "k_ctrl");
            Key(viewer, m, buttons, PlayerButtons.Jump, "k_space");
            Key(viewer, m, buttons, PlayerButtons.Attack, "k_m1");
            Key(viewer, m, buttons, PlayerButtons.Attack2, "k_m2");
        }

        if (showAcc)
        {
            Variant(viewer, m, "strafe_acc", "y", Pos(accY));
            Class(viewer, m, "strafe_acc", "nogun", !s.IsGun);

            var live = s.Verdict(recoveringRatio);
            if (s.IsGun)
            {
                Variant(viewer, m, "pill", "v-", VerdictKey(live));
                Text(viewer, m, "pill_text", HudRenderer.VerdictText(live));
            }

            Text(viewer, m, "speed", $"{s.Speed:0}");
            Variant(viewer, m, "speed", "c-", s.Speed > s.AccurateSpeed + 0.5f ? "over" : "ok");
            Text(viewer, m, "limit", s.IsGun ? $"/ {s.AccurateSpeed:0} u/s" : "u/s");
            Text(viewer, m, "quality", s.IsGun ? $"{s.Quality * 100f:0}%" : "");

            bool slowed = s.VelocityModifier < 0.995f;
            Class(viewer, m, "slow", "off", !slowed);
            if (slowed) Text(viewer, m, "slow", $"TAGGED -{(1f - s.VelocityModifier) * 100f:0}%");

            float max = Math.Max(1f, s.MaxSpeed);
            int level = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * GaugeLevels);
            Variant(viewer, m, "gauge", "g", level.ToString());

            // Oldest left, newest right; empty slots pad the left so the newest is always in the same place.
            int first = shots.Count - DotSlots;
            for (int i = 0; i < DotSlots; i++)
            {
                int idx = first + i;
                string id = "d" + i;
                if (idx < 0)
                {
                    Variant(viewer, m, id, "s-", null);
                    Class(viewer, m, id, "hit", false);
                }
                else
                {
                    var shot = shots[idx];
                    Variant(viewer, m, id, "s-", VerdictKey(shot.Verdict));
                    Class(viewer, m, id, "hit", shot.HasEngineData);
                }
            }

            if (shots.Count > 0)
            {
                var last = shots[^1];
                float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
                string t = $"LAST  {HudRenderer.VerdictText(last.Verdict)}   {last.State.Speed:0} u/s ({ratio:0.0}×)   bullet #{last.ShotInSpray}";
                if (last.HasEngineData)
                {
                    float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
                    t += punch > 0.01f ? $"   HIT · punch {punch:0.0}°" : "   HIT";
                }
                Text(viewer, m, "last", t);
                Variant(viewer, m, "last", "v-", VerdictKey(last.Verdict));
            }
            else
            {
                Text(viewer, m, "last", "no shots yet");
                Variant(viewer, m, "last", "v-", null);
            }
        }

        m.Force = false;
    }

    private void Key(CCSPlayerController p, SlotMemo m, PlayerButtons buttons, PlayerButtons flag, string id)
        => Class(p, m, id, "on", (buttons & flag) != 0);

    private static string Pos(int v) => Math.Clamp(v, 0, PosSteps - 1).ToString();

    private static string VerdictKey(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "a",
        ShotVerdict.Recovering => "r",
        ShotVerdict.Moving => "m",
        _ => "j",
    };
}
