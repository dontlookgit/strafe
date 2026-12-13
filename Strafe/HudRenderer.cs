using System.Text;
using CounterStrikeSharp.API;

namespace Strafe;

/// <summary>Builds the center-screen HTML panel (CS2's Panorama center-html supports font color/size + br).</summary>
public static class HudRenderer
{
    public const string ColAccurate = "#3ddc84";
    public const string ColRecovering = "#ffc83d";
    public const string ColMoving = "#ff5c5c";
    public const string ColAir = "#b48cff";
    public const string ColDim = "#4a4a4a";
    public const string ColOn = "#ffffff";
    public const string ColLabel = "#9aa4b2";

    public static string VerdictColor(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => ColAccurate,
        ShotVerdict.Recovering => ColRecovering,
        ShotVerdict.Moving => ColMoving,
        _ => ColAir,
    };

    public static string VerdictText(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "ACCURATE",
        ShotVerdict.Recovering => "RECOIL",
        ShotVerdict.Moving => "MOVING",
        _ => "AIRBORNE",
    };

    private static string F(string color, string text) => $"<font color='{color}'>{text}</font>";

    private static string Key(PlayerButtons buttons, PlayerButtons flag, string label)
        => F((buttons & flag) != 0 ? ColOn : ColDim, label);

    public static string Build(PlayerButtons buttons, AccuracySnapshot s, IReadOnlyList<ShotRecord> shots,
                               bool showKeys, bool showAccuracy, float recoveringRatio)
    {
        var sb = new StringBuilder(1024);

        if (showKeys)
        {
            // The center panel centers every line on its own, so W is alone on its line and A S D is
            // symmetric around S: that keeps W directly above S.
            //        W
            //      A S D
            //  SHIFT CTRL JUMP  M1 M2
            sb.Append("<font class='fontSize-l'>");
            sb.Append(Key(buttons, PlayerButtons.Forward, "W"));
            sb.Append("<br>");
            sb.Append(Key(buttons, PlayerButtons.Moveleft, "A")).Append("&nbsp;&nbsp;");
            sb.Append(Key(buttons, PlayerButtons.Back, "S")).Append("&nbsp;&nbsp;");
            sb.Append(Key(buttons, PlayerButtons.Moveright, "D"));
            sb.Append("</font><br><font class='fontSize-m'>");
            sb.Append(Key(buttons, PlayerButtons.Speed, "SHIFT")).Append("&nbsp;");
            sb.Append(Key(buttons, PlayerButtons.Duck, "CTRL")).Append("&nbsp;");
            sb.Append(Key(buttons, PlayerButtons.Jump, "JUMP")).Append("&nbsp;&nbsp;&nbsp;");
            sb.Append(Key(buttons, PlayerButtons.Attack, "M1")).Append("&nbsp;").Append(Key(buttons, PlayerButtons.Attack2, "M2"));
            sb.Append("</font><br>");
        }

        if (showAccuracy && s.IsGun)
        {
            var live = s.Verdict(recoveringRatio);
            string liveCol = VerdictColor(live);

            // Speed vs accurate threshold, with a bar: green cells up to the threshold, red past it.
            sb.Append("<font class='fontSize-m'>");
            sb.Append(F(liveCol, $"{s.Speed:0}")).Append(F(ColLabel, $" / {s.AccurateSpeed:0} u/s&nbsp;&nbsp;"));
            sb.Append(SpeedBar(s));
            if (s.VelocityModifier < 0.995f)
                sb.Append(F(ColMoving, $"&nbsp;&nbsp;SLOWED {s.VelocityModifier * 100f:0}%"));
            sb.Append("<br>");

            // Live verdict + inaccuracy budget.
            sb.Append(F(liveCol, VerdictText(live)));
            sb.Append(F(ColLabel, $"&nbsp;&nbsp;{s.Quality * 100f:0}% of best&nbsp;&nbsp;"));
            // Inaccuracy values are tiny (radians-ish, e.g. 0.005), so show them ×1000.
            sb.Append(F(ColLabel, $"inacc {s.TotalInaccuracy * 1000f:0.0} (base {s.BaseInaccuracy * 1000f:0.0}"));
            if (s.PenaltyInaccuracy * 1000f > 0.05f) sb.Append(F(ColRecovering, $" +recoil {s.PenaltyInaccuracy * 1000f:0.0}"));
            if (s.MoveInaccuracy * 1000f > 0.05f) sb.Append(F(ColMoving, $" +move {s.MoveInaccuracy * 1000f:0.0}"));
            if (s.AirInaccuracy * 1000f > 0.05f) sb.Append(F(ColAir, $" +air {s.AirInaccuracy * 1000f:0.0}"));
            sb.Append(F(ColLabel, ")"));
            sb.Append("</font><br>");
        }

        if (showAccuracy && shots.Count > 0)
        {
            // Shot strip: newest on the right, one dot per bullet, colored by verdict — the "graph".
            sb.Append("<font class='fontSize-l'>");
            foreach (var shot in shots)
                sb.Append(F(VerdictColor(shot.Verdict), shot.HasEngineData ? "◆" : "●")).Append("&nbsp;");
            sb.Append("</font><br>");

            var last = shots[^1];
            sb.Append("<font class='fontSize-s'>");
            sb.Append(F(ColLabel, "last: ")).Append(F(VerdictColor(last.Verdict), VerdictText(last.Verdict)));
            float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
            sb.Append(F(ColLabel, $"&nbsp;{last.State.Speed:0} u/s ({ratio:0.0}× limit) · {last.State.Quality * 100f:0}% · #{last.ShotInSpray}"));
            if (last.HasEngineData)
            {
                sb.Append(F(ColLabel, $" · engine inacc {last.EngineTotal * 1000f:0.0} vs est {last.State.TotalInaccuracy * 1000f:0.0}"));
                float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
                if (punch > 0.01f) sb.Append(F(ColRecovering, $" · punch {punch:0.00}°"));
            }
            sb.Append("</font>");
        }

        return sb.ToString();
    }

    private static string SpeedBar(AccuracySnapshot s)
    {
        const int cells = 16;
        float max = Math.Max(1f, s.MaxSpeed);
        int filled = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * cells);
        int thresholdCell = Math.Max(1, (int)MathF.Round(s.AccurateSpeed / max * cells));

        var sb = new StringBuilder();
        for (int i = 0; i < cells; i++)
        {
            if (i == thresholdCell) sb.Append(F(ColOn, "|"));
            string col = i >= filled ? ColDim : (i < thresholdCell ? ColAccurate : ColMoving);
            sb.Append(F(col, "▮"));
        }
        return sb.ToString();
    }
}
