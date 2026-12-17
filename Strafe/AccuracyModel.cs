using CounterStrikeSharp.API;
using CounterStrikeSharp.API.Core;
using CounterStrikeSharp.API.Modules.Utils;
using System.Runtime.CompilerServices;

namespace Strafe;

/// <summary>Why a shot was (or wasn't) as accurate as the weapon allows.</summary>
public enum ShotVerdict
{
    Accurate,    // on ground, at/below the accurate-speed threshold, recoil recovered
    Recovering,  // standing still enough, but recoil/fire penalty still high (spraying / tapping too fast)
    Moving,      // 2D speed above the weapon's accurate threshold
    Airborne,    // feet off the ground
}

/// <summary>Live accuracy state of one player for the weapon they're holding, sampled each tick.</summary>
public sealed class AccuracySnapshot
{
    public string Weapon = "";
    public bool IsGun;
    public float Speed;              // 2D velocity, units/s
    public float MaxSpeed;           // weapon (mode-aware) max run speed
    public float AccurateSpeed;      // speed at/below which movement adds no inaccuracy (34% of MaxSpeed)
    public float FullMoveSpeed;      // speed at which movement inaccuracy is maxed (95% of MaxSpeed)
    public float VelocityModifier;   // 1.0 = not slowed; 0.5 = tagged to 50% speed
    public bool OnGround;
    public bool Ducked;
    public bool Scoped;

    public float BaseInaccuracy;     // stand or crouch inaccuracy: the best this weapon can do
    public float PenaltyInaccuracy;  // recoil/landing penalty still decaying: m_fAccuracyPenalty minus base (it rests AT base, not 0)
    public float MoveInaccuracy;     // estimated extra inaccuracy from movement
    public float AirInaccuracy;      // estimated extra inaccuracy from being airborne
    public float RecoilIndex;        // how far into the spray pattern

    /// <summary>Count leftover recoil (RECOIL verdict, lower quality). Off by default; toggled per player with !recoil.</summary>
    public bool IncludeRecoil;

    public float TotalInaccuracy
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get => BaseInaccuracy + (IncludeRecoil ? PenaltyInaccuracy : 0f) + MoveInaccuracy + AirInaccuracy;
    }

    /// <summary>0..1, 1 = shooting as accurately as this weapon can right now.</summary>
    public float Quality
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        get
        {
            float total = BaseInaccuracy + (IncludeRecoil ? PenaltyInaccuracy : 0f) + MoveInaccuracy + AirInaccuracy;
            return total <= 0.0001f ? 1f : Math.Clamp(BaseInaccuracy / total, 0f, 1f);
        }
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    public ShotVerdict Verdict(float recoveringRatio)
    {
        if (!OnGround) return ShotVerdict.Airborne;
        if (Speed > AccurateSpeed + 0.5f) return ShotVerdict.Moving;
        if (IncludeRecoil && BaseInaccuracy > 0 && PenaltyInaccuracy > BaseInaccuracy * recoveringRatio) return ShotVerdict.Recovering;
        return ShotVerdict.Accurate;
    }
}

/// <summary>A fired shot, frozen at the moment of weapon_fire, optionally enriched by bullet_damage.</summary>
public sealed class ShotRecord
{
    public required AccuracySnapshot State;
    public required ShotVerdict Verdict;
    public required int Tick;
    public int ShotInSpray;          // m_iShotsFired at time of shot

    // Ground truth from the engine, only present when the bullet damaged someone (bullet_damage event).
    public bool HasEngineData;
    public float EngineTotal, EngineMove, EngineAir, EngineRecoilIndex;
    public float AimPunchPitch, AimPunchYaw;
    public bool EngineInAir;
    public string? HitVictim;
}

public static class AccuracyModel
{
    // CS movement-accuracy ramp. Below 34% of max speed movement adds nothing; at 95% it adds the full
    // InaccuracyMove. (Same constants as CS:GO's CS_PLAYER_SPEED_DUCK_MODIFIER / 0.95 ramp; CS2 behaves
    // the same in community testing. Engine values from bullet_damage are shown alongside so you can verify.)
    public const float AccurateFraction = 0.34f;
    public const float FullMoveFraction = 0.95f;
    private const string WeaponPrefix = "weapon_";

    public static bool TryGetActiveGun(CCSPlayerPawn pawn, out CCSWeaponBase weapon, out CCSWeaponBaseVData vdata)
    {
        weapon = null!;
        vdata = null!;
        var handle = pawn.WeaponServices?.ActiveWeapon;
        if (handle == null || !handle.IsValid) return false;
        var basic = handle.Value;
        if (basic == null || !basic.IsValid) return false;

        weapon = basic.As<CCSWeaponBase>();
        var vd = weapon.GetVData<CCSWeaponBaseVData>();
        if (vd == null) return false;
        vdata = vd;

        return vdata.WeaponType is CSWeaponType.WEAPONTYPE_PISTOL
            or CSWeaponType.WEAPONTYPE_SUBMACHINEGUN
            or CSWeaponType.WEAPONTYPE_RIFLE
            or CSWeaponType.WEAPONTYPE_SHOTGUN
            or CSWeaponType.WEAPONTYPE_SNIPER_RIFLE
            or CSWeaponType.WEAPONTYPE_MACHINEGUN;
    }

    private static float Mode(CFiringModeFloat v, int mode)
    {
        var span = v.Values;
        if (span.Length == 0) return 0f;
        return span[Math.Clamp(mode, 0, span.Length - 1)];
    }

    public static void Sample(CCSPlayerPawn pawn, AccuracySnapshot s)
    {
        var vel = pawn.AbsVelocity;
        s.Speed = MathF.Sqrt(vel.X * vel.X + vel.Y * vel.Y);
        s.OnGround = (pawn.Flags & (uint)PlayerFlags.FL_ONGROUND) != 0;
        s.VelocityModifier = pawn.VelocityModifier;
        s.Scoped = pawn.IsScoped;
        var move = pawn.MovementServices?.As<CCSPlayer_MovementServices>();
        s.Ducked = move != null && (move.Ducked || move.DuckAmount > 0.9f);

        if (!TryGetActiveGun(pawn, out var weapon, out var vd))
        {
            s.IsGun = false;
            s.Weapon = "";
            s.MaxSpeed = 250f;
            s.AccurateSpeed = s.MaxSpeed * AccurateFraction;
            s.FullMoveSpeed = s.MaxSpeed * FullMoveFraction;
            s.BaseInaccuracy = s.PenaltyInaccuracy = s.MoveInaccuracy = s.AirInaccuracy = s.RecoilIndex = 0;
            return;
        }

        // Secondary mode = scoped (snipers, AUG/SG) or silencer/burst variants.
        int mode = (int)weapon.WeaponMode;

        s.IsGun = true;
        s.Weapon = NormalizeWeaponName(vd.Name, s.Weapon);
        s.MaxSpeed = Mode(vd.MaxSpeed, mode);
        if (s.MaxSpeed <= 1f) s.MaxSpeed = 250f;
        s.AccurateSpeed = s.MaxSpeed * AccurateFraction;
        s.FullMoveSpeed = s.MaxSpeed * FullMoveFraction;

        s.BaseInaccuracy = s.Ducked ? Mode(vd.InaccuracyCrouch, mode) : Mode(vd.InaccuracyStand, mode);
        // CS2's m_fAccuracyPenalty decays toward the weapon's base inaccuracy, not toward zero (logged: a
        // fully recovered USP-S reads 0.005 = InaccuracyStand). Only the part above base is recoil.
        s.PenaltyInaccuracy = Math.Max(0f, weapon.AccuracyPenalty - s.BaseInaccuracy);
        s.RecoilIndex = weapon.FlRecoilIndex;

        float moveScale = Math.Clamp((s.Speed - s.AccurateSpeed) / Math.Max(1f, s.FullMoveSpeed - s.AccurateSpeed), 0f, 1f);
        s.MoveInaccuracy = s.OnGround ? moveScale * Mode(vd.InaccuracyMove, mode) : 0f;
        s.AirInaccuracy = s.OnGround ? 0f : Mode(vd.InaccuracyJump, mode);
    }

    /// <summary>Equivalent to <c>raw.Replace("weapon_", "")</c> but reuses the existing string while unchanged.</summary>
    internal static string NormalizeWeaponName(string raw, string current)
    {
        int prefix = raw.IndexOf(WeaponPrefix, StringComparison.Ordinal);
        if (prefix < 0) return string.Equals(raw, current, StringComparison.Ordinal) ? current : raw;

        if (prefix == 0)
        {
            var suffix = raw.AsSpan(WeaponPrefix.Length);
            if (!suffix.Contains(WeaponPrefix.AsSpan(), StringComparison.Ordinal) &&
                suffix.SequenceEqual(current.AsSpan()))
                return current;
        }

        return raw.Replace(WeaponPrefix, "", StringComparison.Ordinal);
    }

    public static AccuracySnapshot Clone(AccuracySnapshot s) => new()
    {
        Weapon = s.Weapon, IsGun = s.IsGun, Speed = s.Speed, MaxSpeed = s.MaxSpeed,
        AccurateSpeed = s.AccurateSpeed, FullMoveSpeed = s.FullMoveSpeed, VelocityModifier = s.VelocityModifier,
        OnGround = s.OnGround, Ducked = s.Ducked, Scoped = s.Scoped,
        BaseInaccuracy = s.BaseInaccuracy, PenaltyInaccuracy = s.PenaltyInaccuracy,
        MoveInaccuracy = s.MoveInaccuracy, AirInaccuracy = s.AirInaccuracy, RecoilIndex = s.RecoilIndex,
        IncludeRecoil = s.IncludeRecoil,
    };
}
