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
    private static readonly string[] KeySuffixW = BuildKeySuffixes("w");
    private static readonly string[] KeySuffixA = BuildKeySuffixes("a");
    private static readonly string[] KeySuffixS = BuildKeySuffixes("s");
    private static readonly string[] KeySuffixD = BuildKeySuffixes("d");
    private static readonly string[] KeySuffixShift = BuildKeySuffixes("shift");
    private static readonly string[] KeySuffixCtrl = BuildKeySuffixes("ctrl");
    private static readonly string[] KeySuffixSpace = BuildKeySuffixes("space");
    private static readonly string[] KeySuffixM1 = BuildKeySuffixes("m1");
    private static readonly string[] KeySuffixM2 = BuildKeySuffixes("m2");
    private static readonly string[] GaugeSuffixes = BuildGaugeSuffixes();
    private static readonly string[] VerdictSuffixes = ["v_a.png?v=2'>", "v_r.png?v=2'>", "v_m.png?v=2'>", "v_j.png?v=2'>"];
    private static readonly string[] DotSuffixes = BuildDotSuffixes();

    private static string[] BuildKeySuffixes(string name)
        => [$"k_{name}0.png?v={AssetVersion}'>", $"k_{name}1.png?v={AssetVersion}'>"];

    private static string[] BuildGaugeSuffixes()
    {
        var values = new string[GaugeLevels + 1];
        for (int i = 0; i < values.Length; i++) values[i] = $"g{i:00}.png?v={AssetVersion}'>";
        return values;
    }

    private static string[] BuildDotSuffixes()
    {
        var values = new string[8];
        for (int v = 0; v < 4; v++)
        {
            char key = "armj"[v];
            values[v * 2] = $"d{key}.png?v={AssetVersion}'>";
            values[v * 2 + 1] = $"h{key}.png?v={AssetVersion}'>";
        }
        return values;
    }

    private static void AppendBase(ref HtmlBuffer b, string baseUrl)
    {
        b.Append(baseUrl);
        if (!baseUrl.EndsWith('/')) b.Append('/');
    }

    private static void AppendImage(ref HtmlBuffer b, string baseUrl, string suffix)
    {
        b.Append("<img src='");
        AppendBase(ref b, baseUrl);
        b.Append(suffix);
    }

    private static void AppendKey(ref HtmlBuffer b, string baseUrl, PlayerButtons buttons, PlayerButtons flag, string[] suffixes)
    {
        AppendImage(ref b, baseUrl, suffixes[(buttons & flag) != 0 ? 1 : 0]);
    }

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
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Forward, KeySuffixW);
                RowEnd(ref b);
                RowStart(ref b, 32);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Moveleft, KeySuffixA);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Back, KeySuffixS);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Moveright, KeySuffixD);
                RowEnd(ref b);
                RowStart(ref b, 32);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Speed, KeySuffixShift);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Duck, KeySuffixCtrl);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Jump, KeySuffixSpace);
                b.Append("&nbsp;");
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Attack, KeySuffixM1);
                AppendKey(ref b, baseUrl, buttons, PlayerButtons.Attack2, KeySuffixM2);
                RowEnd(ref b);
            }

            if (!showAccuracy) return b.ToString();

            // Speed gauge: scaled to the weapon's max speed, white tick = accuracy limit (34%).
            float max = Math.Max(1f, s.MaxSpeed);
            int level = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * GaugeLevels);
            RowStart(ref b, 16);
            AppendImage(ref b, baseUrl, GaugeSuffixes[level]);
            RowEnd(ref b);

            // Verdict pill + numbers on one line (numbers stay small so the line doesn't wrap).
            RowStart(ref b, s.IsGun ? 30 : 18);
            if (s.IsGun)
            {
                var live = s.Verdict(recoveringRatio);
                AppendImage(ref b, baseUrl, VerdictSuffixes[(int)live]);
                b.Append("&nbsp;");
                SmallStart(ref b);
                OpenFont(ref b, HudFormat.VerdictColor(live));
                b.AppendFormatted(s.Speed, "0");
                CloseFont(ref b);
                OpenFont(ref b, HudFormat.Label);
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
                OpenFont(ref b, HudFormat.Label);
                b.AppendFormatted(s.Speed, "0");
                b.Append(" u/s");
                CloseFont(ref b);
                SmallEnd(ref b);
            }
            if (s.VelocityModifier < 0.995f)
            {
                SmallStart(ref b);
                OpenFont(ref b, HudFormat.Moving);
                b.Append(" · slow ");
                b.AppendFormatted(s.VelocityModifier * 100f, "0");
                b.Append('%');
                CloseFont(ref b);
                SmallEnd(ref b);
            }
            RowEnd(ref b);

            // Shot graph: oldest → newest, empty slots padded so the strip doesn't jump around.
            RowStart(ref b, 16);
            for (int i = 0; i < shotSlots - shots.Count; i++) AppendImage(ref b, baseUrl, "de.png?v=2'>");
            for (int i = Math.Max(0, shots.Count - shotSlots); i < shots.Count; i++)
            {
                var shot = shots[i];
                AppendImage(ref b, baseUrl, DotSuffixes[(int)shot.Verdict * 2 + (shot.HasEngineData ? 1 : 0)]);
            }
            RowEnd(ref b);

            if (shots.Count > 0)
            {
                var last = shots[^1];
                float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
                SmallStart(ref b);
                OpenFont(ref b, HudFormat.VerdictColor(last.Verdict));
                b.Append("last ");
                b.Append(HudFormat.VerdictText(last.Verdict));
                CloseFont(ref b);
                OpenFont(ref b, HudFormat.Label);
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
                        OpenFont(ref b, HudFormat.Recovering);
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
