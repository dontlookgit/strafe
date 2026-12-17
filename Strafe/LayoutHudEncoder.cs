using System.Globalization;
using System.Runtime.CompilerServices;
using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;

namespace Strafe;

/// <summary>The two engine writes used by the layout HUD, expressed without panel-key dictionaries.</summary>
internal interface ILayoutHudSink
{
    void SetText(int slot, CCSPlayerController player, string panelId, string value);
    void SetHasClass(int slot, CCSPlayerController player, string panelId, string className, bool on);
}

/// <summary>
/// Pure managed delta encoder for the layout HUD. Each displayed field has a typed slot in <see cref="SlotMemo"/>;
/// static enum/class strings avoid per-tick key construction, and text is formatted only when its displayed
/// rounded value changes.
/// </summary>
internal sealed class LayoutHudEncoder<TSink>
    where TSink : struct, ILayoutHudSink
{
    private const int GaugeLevels = 50;
    private const int DotSlots = 10;
    private const int PosSteps = 16;
    private const int MaxFastSlots = 64;

    private const string PanelKeys = "strafe_keys";
    private const string PanelAcc = "strafe_acc";
    private const string PanelPill = "pill";
    private const string PanelPillText = "pill_text";
    private const string PanelSpeed = "speed";
    private const string PanelLimit = "limit";
    private const string PanelQuality = "quality";
    private const string PanelSlow = "slow";
    private const string PanelGauge = "gauge";
    private const string PanelLast = "last";

    private static readonly string[] KeyPanels = ["k_w", "k_a", "k_s", "k_d", "k_shift", "k_ctrl", "k_space", "k_m1", "k_m2"];
    private static readonly PlayerButtons[] KeyFlags =
    [
        PlayerButtons.Forward, PlayerButtons.Moveleft, PlayerButtons.Back, PlayerButtons.Moveright,
        PlayerButtons.Speed, PlayerButtons.Duck, PlayerButtons.Jump, PlayerButtons.Attack, PlayerButtons.Attack2,
    ];
    private static readonly string[] DotPanels = BuildNames("d", DotSlots);
    private static readonly string[] PosXClasses = BuildNames("x", PosSteps);
    private static readonly string[] PosYClasses = BuildNames("y", PosSteps);
    private static readonly string[] GaugeClasses = BuildNames("g", GaugeLevels + 1);
    private static readonly string?[] VerdictClasses = [null, "s-a", "s-r", "s-m", "s-j"];
    private static readonly string[] LastVerdictClasses = ["v-a", "v-r", "v-m", "v-j"];
    private static readonly string[] SpeedToneClasses = ["c-ok", "c-over"];
    private static readonly string[] VerdictTexts = ["ACCURATE", "RECOIL", "MOVING", "AIRBORNE"];
    private const int FastTextMax = 1024;
    private static readonly string[] NumberTexts = BuildNumberTexts();
    private static readonly string[] LimitTexts = BuildLimitTexts();
    private static readonly string[] QualityTexts = BuildQualityTexts();
    private static readonly string[] SlowTexts = BuildSlowTexts();

    private TSink _sink;
    private SlotMemo?[] _memo = new SlotMemo?[MaxFastSlots + 1];

    public LayoutHudEncoder(TSink sink) => _sink = sink;

    public TSink Sink => _sink;

    /// <summary>Number of allocated slot states; exposed internally for lifecycle/leak checks.</summary>
    public int MemoCount
    {
        get
        {
            int count = 0;
            foreach (var memo in _memo) if (memo is not null) count++;
            return count;
        }
    }

    public void Clear() => Array.Clear(_memo);

    public void ResetSlot(int slot)
    {
        if ((uint)slot < (uint)_memo.Length && _memo[slot] is { } memo) memo.Force = true;
    }

    public void ForgetSlot(int slot)
    {
        if ((uint)slot < (uint)_memo.Length) _memo[slot] = null;
    }

    public void InvalidateShots(int slot)
    {
        if ((uint)slot < (uint)_memo.Length && _memo[slot] is { } memo) memo.ShotsDirty = true;
    }

    public void Hide(int slot, CCSPlayerController player)
    {
        var memo = Memo(slot);
        SetClass(player, slot, memo, PanelKeys, "shown", false, ref memo.KeysShown);
        SetClass(player, slot, memo, PanelAcc, "shown", false, ref memo.AccShown);
    }

    public void Push(int slot, CCSPlayerController player, PlayerButtons buttons, AccuracySnapshot s,
                     List<ShotRecord> shots, bool showKeys, bool showAcc, float recoveringRatio,
                     int keysX, int keysY, int accY)
    {
        var memo = Memo(slot);
        bool force = memo.Force;

        SetClass(player, slot, memo, PanelKeys, "shown", showKeys, ref memo.KeysShown);
        SetClass(player, slot, memo, PanelAcc, "shown", showAcc, ref memo.AccShown);

        if (showKeys) PushKeys(slot, player, memo, buttons, keysX, keysY, force);
        if (showAcc) PushAccuracy(slot, player, memo, s, shots, recoveringRatio, accY, force);

        memo.Force = false;
    }

    private void PushKeys(int slot, CCSPlayerController player, SlotMemo memo, PlayerButtons buttons,
                          int keysX, int keysY, bool force)
    {
        Variant(slot, player, force, PanelKeys, ref memo.PosX, Math.Clamp(keysX, 0, PosSteps - 1), PosXClasses);
        Variant(slot, player, force, PanelKeys, ref memo.PosY, Math.Clamp(keysY, 0, PosSteps - 1), PosYClasses);

        if (!force && memo.ButtonsKnown && buttons == memo.LastButtons) return;
        memo.ButtonsKnown = true;
        memo.LastButtons = buttons;

        uint newMask = HudFormat.DisplayedButtonMask(buttons);

        uint changed = memo.KeyMask ^ newMask;
        if (force) changed = (1u << KeyFlags.Length) - 1;
        memo.KeyMask = newMask;
        if (changed == 0) return;

        for (int i = 0; i < KeyFlags.Length; i++)
        {
            uint bit = 1u << i;
            if ((changed & bit) != 0)
                _sink.SetHasClass(slot, player, KeyPanels[i], "on", (newMask & bit) != 0);
        }
    }

    private void PushAccuracy(int slot, CCSPlayerController player, SlotMemo memo, AccuracySnapshot s,
                              List<ShotRecord> shots, float recoveringRatio, int accY, bool force)
    {
        Variant(slot, player, force, PanelAcc, ref memo.PosAccY, Math.Clamp(accY, 0, PosSteps - 1), PosYClasses);
        SetClass(player, slot, memo, PanelAcc, "nogun", !s.IsGun, ref memo.NoGun);

        if (!force && !memo.ShotsDirty && memo.RawValid && DisplayInputsUnchanged(s, recoveringRatio, memo)) return;
        memo.RawValid = true;
        memo.RawSpeed = s.Speed;
        memo.RawMaxSpeed = s.MaxSpeed;
        memo.RawAccurateSpeed = s.AccurateSpeed;
        memo.RawVelocityModifier = s.VelocityModifier;
        memo.RawBaseInaccuracy = s.BaseInaccuracy;
        memo.RawPenaltyInaccuracy = s.PenaltyInaccuracy;
        memo.RawMoveInaccuracy = s.MoveInaccuracy;
        memo.RawAirInaccuracy = s.AirInaccuracy;
        memo.RawRecoveringRatio = recoveringRatio;
        memo.RawFlags = (s.IsGun ? 1 : 0) | (s.OnGround ? 2 : 0) | (s.IncludeRecoil ? 4 : 0);

        if (s.IsGun)
        {
            int verdict = (int)s.Verdict(recoveringRatio);
            if (force || memo.PillVerdict != verdict)
            {
                memo.PillVerdict = (sbyte)verdict;
                Variant(slot, player, force, PanelPill, ref memo.PillClass, verdict, LastVerdictClasses);
                Text(slot, player, force, PanelPillText, VerdictText(verdict));
            }
        }

        int speed = Rounded(s.Speed);
        if (force || memo.SpeedValue != speed)
        {
            memo.SpeedValue = speed;
            _sink.SetText(slot, player, PanelSpeed,
                !float.IsNegative(s.Speed) && (uint)speed < (uint)NumberTexts.Length
                    ? NumberTexts[speed]
                    : FormatSpeedFallback(s.Speed));
        }

        int speedTone = s.Speed > s.AccurateSpeed + 0.5f ? 1 : 0;
        Variant(slot, player, force, PanelSpeed, ref memo.SpeedTone, speedTone, SpeedToneClasses);

        int limit = s.IsGun ? Rounded(s.AccurateSpeed) : -1;
        if (force || memo.LimitValue != limit)
        {
            memo.LimitValue = limit;
            _sink.SetText(slot, player, PanelLimit, s.IsGun
                ? (!float.IsNegative(s.AccurateSpeed) && (uint)limit < (uint)LimitTexts.Length
                    ? LimitTexts[limit]
                    : FormatLimitFallback(s.AccurateSpeed))
                : "u/s");
        }

        float quality = s.Quality * 100f;
        int qualityBucket = s.IsGun ? Rounded(quality) : -1;
        if (force || memo.QualityValue != qualityBucket)
        {
            memo.QualityValue = qualityBucket;
            _sink.SetText(slot, player, PanelQuality, s.IsGun
                ? ((uint)qualityBucket < (uint)QualityTexts.Length
                    ? QualityTexts[qualityBucket]
                    : FormatQualityFallback(quality))
                : "");
        }

        bool slowed = s.VelocityModifier < 0.995f;
        SetClass(player, slot, memo, PanelSlow, "off", !slowed, ref memo.SlowOff);
        if (slowed)
        {
            float slowPercent = (1f - s.VelocityModifier) * 100f;
            int slowBucket = Rounded(slowPercent);
            if (force || memo.SlowValue != slowBucket)
            {
                memo.SlowValue = slowBucket;
                _sink.SetText(slot, player, PanelSlow,
                    !float.IsNegative(slowPercent) && (uint)slowBucket < (uint)SlowTexts.Length
                        ? SlowTexts[slowBucket]
                        : FormatSlowFallback(s.VelocityModifier));
            }
        }

        float max = Math.Max(1f, s.MaxSpeed);
        int level = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * GaugeLevels);
        int oldGauge = memo.GaugeValue;
        if (force || oldGauge != level)
        {
            if (oldGauge >= 0 && oldGauge != level) _sink.SetHasClass(slot, player, PanelGauge, GaugeClasses[oldGauge], false);
            memo.GaugeValue = level;
            _sink.SetHasClass(slot, player, PanelGauge, GaugeClasses[level], true);
        }

        if (force || memo.ShotsDirty) SyncDotsAndLast(slot, player, memo, shots, force);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static bool DisplayInputsUnchanged(AccuracySnapshot s, float recoveringRatio, SlotMemo memo)
        => s.Speed == memo.RawSpeed &&
           s.AccurateSpeed == memo.RawAccurateSpeed &&
           s.MaxSpeed == memo.RawMaxSpeed &&
           s.VelocityModifier == memo.RawVelocityModifier &&
           s.MoveInaccuracy == memo.RawMoveInaccuracy &&
           s.PenaltyInaccuracy == memo.RawPenaltyInaccuracy &&
           s.AirInaccuracy == memo.RawAirInaccuracy &&
           s.BaseInaccuracy == memo.RawBaseInaccuracy &&
           recoveringRatio == memo.RawRecoveringRatio &&
           ((s.IsGun ? 1 : 0) | (s.OnGround ? 2 : 0) | (s.IncludeRecoil ? 4 : 0)) == memo.RawFlags;

    private void SyncDotsAndLast(int slot, CCSPlayerController player, SlotMemo memo, List<ShotRecord> shots, bool force)
    {
        if (!force && !memo.ShotsDirty) return;

        uint codes = 0;
        uint hits = 0;
        int first = shots.Count - DotSlots;
        for (int i = 0; i < DotSlots; i++)
        {
            int idx = first + i;
            if (idx < 0) continue;
            var shot = shots[idx];
            codes |= (uint)VerdictCode(shot.Verdict) << (i * 3);
            if (shot.HasEngineData) hits |= 1u << i;
        }

        uint oldCodes = memo.DotVerdicts;
        uint oldHits = memo.DotHits;
        if (force || codes != oldCodes || hits != oldHits)
        {
            for (int i = 0; i < DotSlots; i++)
            {
                int oldState = (int)((oldCodes >> (i * 3)) & 7u) - 1;
                int newState = (int)((codes >> (i * 3)) & 7u) - 1;
                if (oldState != newState || force)
                {
                    if (oldState >= 0 && oldState != newState)
                        _sink.SetHasClass(slot, player, DotPanels[i], VerdictClasses[oldState + 1]!, false);
                    if (newState >= 0)
                        _sink.SetHasClass(slot, player, DotPanels[i], VerdictClasses[newState + 1]!, true);
                }

                bool oldHit = ((oldHits >> i) & 1u) != 0;
                bool newHit = ((hits >> i) & 1u) != 0;
                if (force || oldHit != newHit)
                    _sink.SetHasClass(slot, player, DotPanels[i], "hit", newHit);
            }
            memo.DotVerdicts = codes;
            memo.DotHits = hits;
        }

        ShotRecord? last = shots.Count > 0 ? shots[^1] : null;
        if (!force && ReferenceEquals(last, memo.LastRecord) &&
            (last is null ||
             (last.HasEngineData == memo.LastHadEngine &&
              (!last.HasEngineData || (last.AimPunchPitch == memo.LastPunchPitch && last.AimPunchYaw == memo.LastPunchYaw)))))
            return;

        int lastState = last is null ? -1 : VerdictCode(last.Verdict) - 1;
        string text = last is null ? "no shots yet" : BuildLastText(last);
        if (force || !string.Equals(memo.LastText, text, StringComparison.Ordinal))
        {
            memo.LastText = text;
            _sink.SetText(slot, player, PanelLast, text);
        }

        Variant(slot, player, force, PanelLast, ref memo.LastVerdict, lastState, LastVerdictClasses);
        memo.LastRecord = last;
        memo.LastHadEngine = last?.HasEngineData ?? false;
        memo.LastPunchPitch = last?.AimPunchPitch ?? 0;
        memo.LastPunchYaw = last?.AimPunchYaw ?? 0;
        memo.ShotsDirty = false;
    }

    private static string BuildLastText(ShotRecord last)
    {
        float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
        string text = string.Create(CultureInfo.CurrentCulture,
            $"LAST  {VerdictText((int)last.Verdict)}   {last.State.Speed:0} u/s ({ratio:0.0}×)   bullet #{last.ShotInSpray}");
        if (!last.HasEngineData) return text;

        float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
        return punch > 0.01f
            ? text + string.Create(CultureInfo.CurrentCulture, $"   HIT · punch {punch:0.0}°")
            : text + "   HIT";
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void SetClass(CCSPlayerController player, int slot, SlotMemo memo, string panelId, string className,
                          bool value, ref bool stored)
    {
        if (!memo.Force && stored == value) return;
        stored = value;
        _sink.SetHasClass(slot, player, panelId, className, value);
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private void Variant(int slot, CCSPlayerController player, bool force, string panelId, ref sbyte state,
                         int value, string[] classes)
    {
        if (!force && state == value) return;
        int old = state;
        if (old >= 0 && old != value) _sink.SetHasClass(slot, player, panelId, classes[old], false);
        state = (sbyte)value;
        if (value >= 0) _sink.SetHasClass(slot, player, panelId, classes[value], true);
    }

    private void Text(int slot, CCSPlayerController player, bool force, string panelId, string value)
    {
        // Only called after the typed enum/state comparison decided the displayed text changed (or Force is set).
        _ = force;
        _sink.SetText(slot, player, panelId, value);
    }

    private SlotMemo Memo(int slot)
    {
        if ((uint)slot >= (uint)_memo.Length)
            Array.Resize(ref _memo, Math.Max(slot + 1, _memo.Length * 2));
        return _memo[slot] ??= new SlotMemo();
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    internal static int Rounded(float value)
        => value >= 0f ? (int)(value + 0.5f) : (int)(value - 0.5f);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string FormatSpeedFallback(float value) => value.ToString("0", CultureInfo.CurrentCulture);

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string FormatLimitFallback(float value)
        => string.Create(CultureInfo.CurrentCulture, $"/ {value:0} u/s");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string FormatQualityFallback(float value)
        => string.Create(CultureInfo.CurrentCulture, $"{value:0}%");

    [MethodImpl(MethodImplOptions.NoInlining)]
    private static string FormatSlowFallback(float velocityModifier)
        => string.Create(CultureInfo.CurrentCulture, $"TAGGED -{(1f - velocityModifier) * 100f:0}%");

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static int VerdictCode(ShotVerdict verdict) => verdict switch
    {
        ShotVerdict.Accurate => 1,
        ShotVerdict.Recovering => 2,
        ShotVerdict.Moving => 3,
        _ => 4,
    };

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private static string VerdictText(int verdict) => VerdictTexts[verdict];

    private static string[] BuildNames(string prefix, int count)
    {
        var names = new string[count];
        for (int i = 0; i < names.Length; i++) names[i] = prefix + i.ToString(CultureInfo.InvariantCulture);
        return names;
    }

    private static string[] BuildNumberTexts()
    {
        var values = new string[FastTextMax + 1];
        for (int i = 0; i < values.Length; i++) values[i] = i.ToString(CultureInfo.CurrentCulture);
        return values;
    }

    private static string[] BuildLimitTexts()
    {
        var values = new string[FastTextMax + 1];
        for (int i = 0; i < values.Length; i++) values[i] = string.Create(CultureInfo.CurrentCulture, $"/ {i} u/s");
        return values;
    }

    private static string[] BuildQualityTexts()
    {
        var values = new string[101];
        for (int i = 0; i < values.Length; i++) values[i] = string.Create(CultureInfo.CurrentCulture, $"{i}%");
        return values;
    }

    private static string[] BuildSlowTexts()
    {
        var values = new string[101];
        for (int i = 0; i < values.Length; i++) values[i] = string.Create(CultureInfo.CurrentCulture, $"TAGGED -{i}%");
        return values;
    }

    private sealed class SlotMemo
    {
        public bool Force = true;
        public bool KeysShown;
        public bool AccShown;
        public sbyte PosX = -1;
        public sbyte PosY = -1;
        public sbyte PosAccY = -1;
        public PlayerButtons LastButtons;
        public bool ButtonsKnown;
        public uint KeyMask;
        public bool NoGun;
        public sbyte PillVerdict = -1;
        public sbyte PillClass = -1;
        public int SpeedValue = int.MinValue;
        public sbyte SpeedTone = -1;
        public int LimitValue = int.MinValue;
        public int QualityValue = int.MinValue;
        public bool SlowOff;
        public int SlowValue = int.MinValue;
        public int GaugeValue = -1;
        public uint DotVerdicts;
        public uint DotHits;
        public sbyte LastVerdict = -1;
        public ShotRecord? LastRecord;
        public bool LastHadEngine;
        public float LastPunchPitch;
        public float LastPunchYaw;
        public string? LastText;
        public bool ShotsDirty = true;
        public bool RawValid;
        public float RawSpeed;
        public float RawMaxSpeed;
        public float RawAccurateSpeed;
        public float RawVelocityModifier;
        public float RawBaseInaccuracy;
        public float RawPenaltyInaccuracy;
        public float RawMoveInaccuracy;
        public float RawAirInaccuracy;
        public float RawRecoveringRatio;
        public int RawFlags;
    }
}
