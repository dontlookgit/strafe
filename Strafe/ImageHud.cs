using CounterStrikeSharp.API;

namespace Strafe;

/// <summary>
/// Center-panel HUD built from PNGs served over HTTP (see assets/, tools/gen_assets.py, tools/resize_assets.ps1).
/// CS2's center panel draws &lt;img&gt; at native pixel size (width/height are ignored) inside a fixed box of
/// roughly 320×190 px, so every image is exported at its final size and the layout is budgeted to fit:
///   keys 3×30 · gauge 14 · verdict+speed 27 · shot dots 14 · last-shot text ≈ 175 px.
/// </summary>
public static class ImageHud
{
    private const int GaugeLevels = 40;  // must match tools/gen_assets.py

    // Bump when asset files change: the game caches images by URL for the whole session.
    private const string AssetVersion = "2";

    private static void AppendBase(ref HtmlBuffer b, string baseUrl)
    {
        b.Append(baseUrl);
        if (!baseUrl.EndsWith('/')) b.Append('/');
    }

    private static void AppendImg(ref HtmlBuffer b, string baseUrl, string name)
    {
        b.Append("<img src='");
        AppendBase(ref b, baseUrl);
        b.Append(name);
        b.Append(".png?v=");
        b.Append(AssetVersion);
        b.Append("'>");
    }

    private static void AppendKey(ref HtmlBuffer b, string baseUrl, PlayerButtons buttons, PlayerButtons flag, string name)
    {
        b.Append("<img src='");
        AppendBase(ref b, baseUrl);
        b.Append("k_");
        b.Append(name);
        b.Append((buttons & flag) != 0 ? '1' : '0');
        b.Append(".png?v=");
        b.Append(AssetVersion);
        b.Append("'>");
    }

    private static string VerdictKey(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "a",
        ShotVerdict.Recovering => "r",
        ShotVerdict.Moving => "m",
        _ => "j",
    };

    private static void OpenFont(ref HtmlBuffer b, string color)
    {
        b.Append("<font color='");
        b.Append(color);
        b.Append("'>");
    }

    private static void CloseFont(ref HtmlBuffer b) => b.Append("</font>");

    private static void RowStart(ref HtmlBuffer b, int px)
    {
        b.Append("<span style='font-size:");
        b.Append(px);
        b.Append("px;'>");
    }

    private static void RowEnd(ref HtmlBuffer b) => b.Append("&nbsp;</span><br>");

    private static void SmallStart(ref HtmlBuffer b) => b.Append("<span style='font-size:16px;'>");

    private static void SmallEnd(ref HtmlBuffer b) => b.Append("</span>");

    public static string Build(string baseUrl, PlayerButtons buttons, AccuracySnapshot s, IReadOnlyList<ShotRecord> shots,
                               int shotSlots, bool showKeys, bool showAccuracy, float recoveringRatio)
    {
        var b = new HtmlBuffer(2048);
        try
        {
            if (showKeys)
            {
                //        [W]
                //     [A][S][D]
                // [SHIFT][CTRL][SPACE] [M1][M2]
                RowStart(ref b, 32);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Forward, "w");
                RowEnd(ref b);
                RowStart(ref b, 32);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Moveleft, "a");
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Back, "s");
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Moveright, "d");
                RowEnd(ref b);
                RowStart(ref b, 32);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Speed, "shift");
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Duck, "ctrl");
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Jump, "space");
                b.Append("&nbsp;");
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Attack, "m1");
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Attack2, "m2");
                RowEnd(ref b);
            }

            if (!showAccuracy) return b.ToString();

            // Speed gauge: scaled to the weapon's max speed, white tick = accuracy limit (34%).
            float max = Math.Max(1f, s.MaxSpeed);
            int level = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * GaugeLevels);
            RowStart(ref b, 16);
            b.Append("<img src='");
            AppendBase(ref b, baseUrl);
            b.Append('g');
            if (level < 10) b.Append('0');
            b.Append(level);
            b.Append(".png?v=");
            b.Append(AssetVersion);
            b.Append("'>");
            RowEnd(ref b);

            // Verdict pill + numbers on one line (numbers stay small so the line doesn't wrap).
            RowStart(ref b, s.IsGun ? 30 : 18);
            if (s.IsGun)
            {
                var live = s.Verdict(recoveringRatio);
                b.Append("<img src='");
                AppendBase(ref b, baseUrl);
                b.Append("v_");
                b.Append(VerdictKey(live));
                b.Append(".png?v=");
                b.Append(AssetVersion);
                b.Append("'>");
                b.Append("&nbsp;");
                SmallStart(ref b);
                OpenFont(ref b, HudRenderer.VerdictColor(live));
                b.AppendFormatted(s.Speed, "0");
                CloseFont(ref b);
                OpenFont(ref b, HudRenderer.ColLabel);
                b.Append('/');
                b.AppendFormatted(s.AccurateSpeed, "0");
                b.Append(" · ");
                b.AppendFormatted(s.Quality * 100f, "0");
                b.Append('%');
                CloseFont(ref b);
                SmallEnd(ref b);
            }
            else
            {
                SmallStart(ref b);
                OpenFont(ref b, HudRenderer.ColLabel);
                b.AppendFormatted(s.Speed, "0");
                b.Append(" u/s");
                CloseFont(ref b);
                SmallEnd(ref b);
            }
            if (s.VelocityModifier < 0.995f)
            {
                SmallStart(ref b);
                OpenFont(ref b, HudRenderer.ColMoving);
                b.Append(" · slow ");
                b.AppendFormatted(s.VelocityModifier * 100f, "0");
                b.Append('%');
                CloseFont(ref b);
                SmallEnd(ref b);
            }
            RowEnd(ref b);

            // Shot graph: oldest → newest, empty slots padded so the strip doesn't jump around.
            RowStart(ref b, 16);
            for (int i = 0; i < shotSlots - shots.Count; i++) AppendImg(ref b, baseUrl, "de");
            for (int i = Math.Max(0, shots.Count - shotSlots); i < shots.Count; i++)
            {
                var shot = shots[i];
                b.Append("<img src='");
                AppendBase(ref b, baseUrl);
                b.Append(shot.HasEngineData ? 'h' : 'd');
                b.Append(VerdictKey(shot.Verdict));
                b.Append(".png?v=");
                b.Append(AssetVersion);
                b.Append("'>");
            }
            RowEnd(ref b);

            if (shots.Count > 0)
            {
                var last = shots[^1];
                float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
                SmallStart(ref b);
                OpenFont(ref b, HudRenderer.VerdictColor(last.Verdict));
                b.Append("last ");
                b.Append(HudRenderer.VerdictText(last.Verdict));
                CloseFont(ref b);
                OpenFont(ref b, HudRenderer.ColLabel);
                b.Append(' ');
                b.AppendFormatted(last.State.Speed, "0");
                b.Append("u/s ");
                b.AppendFormatted(ratio, "0.0");
                b.Append("× #");
                b.Append(last.ShotInSpray);
                CloseFont(ref b);
                if (last.HasEngineData)
                {
                    float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
                    if (punch > 0.01f)
                    {
                        OpenFont(ref b, HudRenderer.ColRecovering);
                        b.Append(" punch ");
                        b.AppendFormatted(punch, "0.0");
                        b.Append('°');
                        CloseFont(ref b);
                    }
                }
                SmallEnd(ref b);
            }

            return b.ToString();
        }
        finally
        {
            b.Dispose();
        }
    }
}
