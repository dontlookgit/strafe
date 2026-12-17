using CounterStrikeSharp.API;

namespace Strafe;

/// <summary>Builds the center-screen HTML panel (CS2's Panorama center-html supports font color/size + br).</summary>
public static class HudRenderer
{
    public const string ColAccurate = HudFormat.Accurate;
    public const string ColRecovering = HudFormat.Recovering;
    public const string ColMoving = HudFormat.Moving;
    public const string ColAir = HudFormat.Air;
    public const string ColDim = HudFormat.Dim;
    public const string ColOn = HudFormat.On;
    public const string ColLabel = HudFormat.Label;

    private static readonly string[] KeyW = KeyVariants("W");
    private static readonly string[] KeyA = KeyVariants("A");
    private static readonly string[] KeyS = KeyVariants("S");
    private static readonly string[] KeyD = KeyVariants("D");
    private static readonly string[] KeyShift = KeyVariants("SHIFT");
    private static readonly string[] KeyCtrl = KeyVariants("CTRL");
    private static readonly string[] KeyJump = KeyVariants("JUMP");
    private static readonly string[] KeyM1 = KeyVariants("M1");
    private static readonly string[] KeyM2 = KeyVariants("M2");
    private static readonly string[] KeyBlocks = CreateKeyBlocks();
    private static readonly string[] SpeedBarBlocks = CreateSpeedBarBlocks();
    private static readonly string[] ShotDotBlocks = CreateShotDotBlocks();

    public static string VerdictColor(ShotVerdict v) => HudFormat.VerdictColor(v);

    public static string VerdictText(ShotVerdict v) => HudFormat.VerdictText(v);

    private static string F(string color, string text) => $"<font color='{color}'>{text}</font>";

    private static string[] KeyVariants(string label) => [F(ColDim, label), F(ColOn, label)];

    private static void Key(ref HtmlBuffer b, PlayerButtons buttons, PlayerButtons flag, string[] variants)
        => b.Append(variants[(buttons & flag) != 0 ? 1 : 0]);

    private static void OpenFont(ref HtmlBuffer b, string color)
    {
        b.Append("<font color='");
        b.Append(color);
        b.Append("'>");
    }

    private static void CloseFont(ref HtmlBuffer b) => b.Append("</font>");

    public static string Build(PlayerButtons buttons, AccuracySnapshot s, IReadOnlyList<ShotRecord> shots,
                               bool showKeys, bool showAccuracy, float recoveringRatio)
    {
        var b = new HtmlBuffer(2048);
        try
        {
            if (showKeys)
            {
                b.Append(KeyBlocks[HudFormat.DisplayedButtonMask(buttons)]);
            }

            if (showAccuracy && s.IsGun)
            {
                var live = s.Verdict(recoveringRatio);
                string liveCol = VerdictColor(live);

                // Speed vs accurate threshold, with a bar: green cells up to the threshold, red past it.
                b.Append("<font class='fontSize-m'>");
                OpenFont(ref b, liveCol);
                b.AppendFormatted(s.Speed, "0");
                CloseFont(ref b);
                OpenFont(ref b, ColLabel);
                b.Append(" / ");
                b.AppendFormatted(s.AccurateSpeed, "0");
                b.Append(" u/s&nbsp;&nbsp;");
                CloseFont(ref b);
                float max = Math.Max(1f, s.MaxSpeed);
                int filled = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * 16);
                int thresholdCell = Math.Max(1, Math.Min(16, (int)MathF.Round(s.AccurateSpeed / max * 16)));
                b.Append(SpeedBarBlocks[filled * 17 + thresholdCell]);
                if (s.VelocityModifier < 0.995f)
                {
                    OpenFont(ref b, ColMoving);
                    b.Append("&nbsp;&nbsp;SLOWED ");
                    b.AppendFormatted(s.VelocityModifier * 100f, "0");
                    b.Append('%');
                    CloseFont(ref b);
                }
                b.Append("<br>");

                // Live verdict + inaccuracy budget.
                OpenFont(ref b, liveCol);
                b.Append(VerdictText(live));
                CloseFont(ref b);
                OpenFont(ref b, ColLabel);
                b.Append("&nbsp;&nbsp;");
                b.AppendFormatted(s.Quality * 100f, "0");
                b.Append("% of best&nbsp;&nbsp;");
                CloseFont(ref b);
                // Inaccuracy values are tiny (radians-ish, e.g. 0.005), so show them ×1000.
                OpenFont(ref b, ColLabel);
                b.Append("inacc ");
                b.AppendFormatted(s.TotalInaccuracy * 1000f, "0.0");
                b.Append(" (base ");
                b.AppendFormatted(s.BaseInaccuracy * 1000f, "0.0");
                CloseFont(ref b);
                if (s.PenaltyInaccuracy * 1000f > 0.05f)
                {
                    OpenFont(ref b, ColRecovering);
                    b.Append(" +recoil ");
                    b.AppendFormatted(s.PenaltyInaccuracy * 1000f, "0.0");
                    CloseFont(ref b);
                }
                if (s.MoveInaccuracy * 1000f > 0.05f)
                {
                    OpenFont(ref b, ColMoving);
                    b.Append(" +move ");
                    b.AppendFormatted(s.MoveInaccuracy * 1000f, "0.0");
                    CloseFont(ref b);
                }
                if (s.AirInaccuracy * 1000f > 0.05f)
                {
                    OpenFont(ref b, ColAir);
                    b.Append(" +air ");
                    b.AppendFormatted(s.AirInaccuracy * 1000f, "0.0");
                    CloseFont(ref b);
                }
                OpenFont(ref b, ColLabel);
                b.Append(')');
                CloseFont(ref b);
                b.Append("</font><br>");
            }

            if (showAccuracy && shots.Count > 0)
            {
                // Shot strip: newest on the right, one dot per bullet, colored by verdict — the "graph".
                b.Append("<font class='fontSize-l'>");
                foreach (var shot in shots) b.Append(ShotDotBlocks[(int)shot.Verdict * 2 + (shot.HasEngineData ? 1 : 0)]);
                b.Append("</font><br>");

                var last = shots[^1];
                b.Append("<font class='fontSize-s'>");
                OpenFont(ref b, ColLabel);
                b.Append("last: ");
                CloseFont(ref b);
                OpenFont(ref b, VerdictColor(last.Verdict));
                b.Append(VerdictText(last.Verdict));
                CloseFont(ref b);
                float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
                OpenFont(ref b, ColLabel);
                b.Append("&nbsp;");
                b.AppendFormatted(last.State.Speed, "0");
                b.Append(" u/s (");
                b.AppendFormatted(ratio, "0.0");
                b.Append("× limit) · ");
                b.AppendFormatted(last.State.Quality * 100f, "0");
                b.Append("% · #");
                b.Append(last.ShotInSpray);
                CloseFont(ref b);
                if (last.HasEngineData)
                {
                    OpenFont(ref b, ColLabel);
                    b.Append(" · engine inacc ");
                    b.AppendFormatted(last.EngineTotal * 1000f, "0.0");
                    b.Append(" vs est ");
                    b.AppendFormatted(last.State.TotalInaccuracy * 1000f, "0.0");
                    CloseFont(ref b);
                    float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
                    if (punch > 0.01f)
                    {
                        OpenFont(ref b, ColRecovering);
                        b.Append(" · punch ");
                        b.AppendFormatted(punch, "0.00");
                        b.Append('°');
                        CloseFont(ref b);
                    }
                }
                b.Append("</font>");
            }

            return b.ToString();
        }
        finally
        {
            b.Dispose();
        }
    }

    private static string[] CreateKeyBlocks()
    {
        var blocks = new string[512];
        for (int mask = 0; mask < blocks.Length; mask++)
        {
            var b = new HtmlBuffer(512);
            try
            {
                // The center panel centers every line on its own, so W is alone on its line and A S D is
                // symmetric around S: that keeps W directly above S.
                b.Append("<font class='fontSize-l'>");
                b.Append(KeyW[(mask >> 0) & 1]);
                b.Append("<br>");
                b.Append(KeyA[(mask >> 1) & 1]);
                b.Append("&nbsp;&nbsp;");
                b.Append(KeyS[(mask >> 2) & 1]);
                b.Append("&nbsp;&nbsp;");
                b.Append(KeyD[(mask >> 3) & 1]);
                b.Append("</font><br><font class='fontSize-m'>");
                b.Append(KeyShift[(mask >> 4) & 1]);
                b.Append("&nbsp;");
                b.Append(KeyCtrl[(mask >> 5) & 1]);
                b.Append("&nbsp;");
                b.Append(KeyJump[(mask >> 6) & 1]);
                b.Append("&nbsp;&nbsp;&nbsp;");
                b.Append(KeyM1[(mask >> 7) & 1]);
                b.Append("&nbsp;");
                b.Append(KeyM2[(mask >> 8) & 1]);
                b.Append("</font><br>");
                blocks[mask] = b.ToString();
            }
            finally
            {
                b.Dispose();
            }
        }
        return blocks;
    }

    private static string[] CreateSpeedBarBlocks()
    {
        const int cells = 16;
        var blocks = new string[17 * 17];
        for (int filled = 0; filled <= cells; filled++)
        {
            for (int thresholdCell = 0; thresholdCell <= cells; thresholdCell++)
            {
                var b = new HtmlBuffer(512);
                try
                {
                    for (int i = 0; i < cells; i++)
                    {
                        if (i == thresholdCell)
                        {
                            OpenFont(ref b, ColOn);
                            b.Append('|');
                            CloseFont(ref b);
                        }
                        string col = i >= filled ? ColDim : (i < thresholdCell ? ColAccurate : ColMoving);
                        OpenFont(ref b, col);
                        b.Append('▮');
                        CloseFont(ref b);
                    }
                    blocks[filled * 17 + thresholdCell] = b.ToString();
                }
                finally
                {
                    b.Dispose();
                }
            }
        }
        return blocks;
    }

    private static string[] CreateShotDotBlocks()
    {
        var verdicts = new[] { ShotVerdict.Accurate, ShotVerdict.Recovering, ShotVerdict.Moving, ShotVerdict.Airborne };
        var blocks = new string[8];
        for (int v = 0; v < verdicts.Length; v++)
        {
            for (int hit = 0; hit < 2; hit++)
            {
                var b = new HtmlBuffer(128);
                try
                {
                    OpenFont(ref b, VerdictColor(verdicts[v]));
                    b.Append(hit == 0 ? "●" : "◆");
                    CloseFont(ref b);
                    b.Append("&nbsp;");
                    blocks[v * 2 + hit] = b.ToString();
                }
                finally
                {
                    b.Dispose();
                }
            }
        }
        return blocks;
    }
}
