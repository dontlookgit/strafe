using System.Globalization;
using CounterStrikeSharp.API;
using Strafe;

namespace Strafe.GoldenTests;

/// <summary>
/// Frozen copy of LayoutHud's managed memo/format logic from v0.3.0. This is used only to generate
/// the layout event golden once; normal test runs compare the production encoder to hud-golden.json.
/// </summary>
internal sealed class ReferenceLayoutEncoder
{
    private sealed class SlotMemo
    {
        public readonly Dictionary<string, string> Sent = new();
        public bool Force = true;
    }

    private readonly Dictionary<int, SlotMemo> _memo = new();
    public readonly List<string> Events = new();

    public void ResetSlot(int slot)
    {
        if (_memo.TryGetValue(slot, out var m)) m.Force = true;
    }

    public void ForgetSlot(int slot) => _memo.Remove(slot);

    private SlotMemo Memo(int slot)
    {
        if (!_memo.TryGetValue(slot, out var m)) _memo[slot] = m = new SlotMemo();
        return m;
    }

    public void Hide(int slot)
    {
        var m = Memo(slot);
        Class(slot, m, "strafe_keys", "shown", false);
        Class(slot, m, "strafe_acc", "shown", false);
    }

    public void Push(int slot, PlayerButtons buttons, AccuracySnapshot s, IReadOnlyList<ShotRecord> shots,
                     bool showKeys, bool showAcc, float recoveringRatio, int keysX, int keysY, int accY)
    {
        var m = Memo(slot);
        Class(slot, m, "strafe_keys", "shown", showKeys);
        Class(slot, m, "strafe_acc", "shown", showAcc);

        if (showKeys)
        {
            Variant(slot, m, "strafe_keys", "x", Pos(keysX));
            Variant(slot, m, "strafe_keys", "y", Pos(keysY));
            Key(slot, m, buttons, PlayerButtons.Forward, "k_w");
            Key(slot, m, buttons, PlayerButtons.Moveleft, "k_a");
            Key(slot, m, buttons, PlayerButtons.Back, "k_s");
            Key(slot, m, buttons, PlayerButtons.Moveright, "k_d");
            Key(slot, m, buttons, PlayerButtons.Speed, "k_shift");
            Key(slot, m, buttons, PlayerButtons.Duck, "k_ctrl");
            Key(slot, m, buttons, PlayerButtons.Jump, "k_space");
            Key(slot, m, buttons, PlayerButtons.Attack, "k_m1");
            Key(slot, m, buttons, PlayerButtons.Attack2, "k_m2");
        }

        if (showAcc)
        {
            Variant(slot, m, "strafe_acc", "y", Pos(accY));
            Class(slot, m, "strafe_acc", "nogun", !s.IsGun);
            var live = s.Verdict(recoveringRatio);
            if (s.IsGun)
            {
                Variant(slot, m, "pill", "v-", VerdictKey(live));
                Text(slot, m, "pill_text", VerdictText(live));
            }
            Text(slot, m, "speed", s.Speed.ToString("0", CultureInfo.CurrentCulture));
            Variant(slot, m, "speed", "c-", s.Speed > s.AccurateSpeed + 0.5f ? "over" : "ok");
            Text(slot, m, "limit", s.IsGun ? string.Create(CultureInfo.CurrentCulture, $"/ {s.AccurateSpeed:0} u/s") : "u/s");
            Text(slot, m, "quality", s.IsGun ? string.Create(CultureInfo.CurrentCulture, $"{s.Quality * 100f:0}%") : "");
            bool slowed = s.VelocityModifier < 0.995f;
            Class(slot, m, "slow", "off", !slowed);
            if (slowed) Text(slot, m, "slow", string.Create(CultureInfo.CurrentCulture, $"TAGGED -{(1f - s.VelocityModifier) * 100f:0}%"));

            float max = Math.Max(1f, s.MaxSpeed);
            int level = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * 50);
            Variant(slot, m, "gauge", "g", level.ToString());

            int first = shots.Count - 10;
            for (int i = 0; i < 10; i++)
            {
                int idx = first + i;
                string id = "d" + i;
                if (idx < 0)
                {
                    Variant(slot, m, id, "s-", null);
                    Class(slot, m, id, "hit", false);
                }
                else
                {
                    var shot = shots[idx];
                    Variant(slot, m, id, "s-", VerdictKey(shot.Verdict));
                    Class(slot, m, id, "hit", shot.HasEngineData);
                }
            }

            if (shots.Count > 0)
            {
                var last = shots[^1];
                float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
                string t = string.Create(CultureInfo.CurrentCulture, $"LAST  {VerdictText(last.Verdict)}   {last.State.Speed:0} u/s ({ratio:0.0}×)   bullet #{last.ShotInSpray}");
                if (last.HasEngineData)
                {
                    float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
                    t += punch > 0.01f ? string.Create(CultureInfo.CurrentCulture, $"   HIT · punch {punch:0.0}°") : "   HIT";
                }
                Text(slot, m, "last", t);
                Variant(slot, m, "last", "v-", VerdictKey(last.Verdict));
            }
            else
            {
                Text(slot, m, "last", "no shots yet");
                Variant(slot, m, "last", "v-", null);
            }
        }
        m.Force = false;
    }

    private void Text(int slot, SlotMemo m, string panelId, string value)
    {
        string key = "t|" + panelId;
        if (!m.Force && m.Sent.TryGetValue(key, out var old) && old == value) return;
        m.Sent[key] = value;
        Events.Add($"T\t{slot}\t{panelId}\t{value}");
    }

    private void Class(int slot, SlotMemo m, string panelId, string cls, bool on)
    {
        string key = "c|" + panelId + "|" + cls;
        string v = on ? "1" : "0";
        if (!m.Force && m.Sent.TryGetValue(key, out var old) && old == v) return;
        m.Sent[key] = v;
        Events.Add($"C\t{slot}\t{panelId}\t{cls}\t{v}");
    }

    private void Variant(int slot, SlotMemo m, string panelId, string prefix, string? value)
    {
        string key = "v|" + panelId + "|" + prefix;
        m.Sent.TryGetValue(key, out var old);
        if (!m.Force && old == value) return;
        if (old is not null && old != value) Events.Add($"C\t{slot}\t{panelId}\t{prefix + old}\t0");
        if (value is null) m.Sent.Remove(key);
        else
        {
            m.Sent[key] = value;
            Events.Add($"C\t{slot}\t{panelId}\t{prefix + value}\t1");
        }
    }

    private void Key(int slot, SlotMemo m, PlayerButtons buttons, PlayerButtons flag, string id)
        => Class(slot, m, id, "on", (buttons & flag) != 0);

    private static string Pos(int v) => Math.Clamp(v, 0, 15).ToString();

    private static string VerdictKey(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "a",
        ShotVerdict.Recovering => "r",
        ShotVerdict.Moving => "m",
        _ => "j",
    };

    private static string VerdictText(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "ACCURATE",
        ShotVerdict.Recovering => "RECOIL",
        ShotVerdict.Moving => "MOVING",
        _ => "AIRBORNE",
    };
}
