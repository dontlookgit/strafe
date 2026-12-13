using System.Text;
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

    private static string Img(string b, string name) => $"<img src='{b}{name}.png?v={AssetVersion}'>";

    private static string Key(string b, PlayerButtons buttons, PlayerButtons flag, string name)
        => Img(b, $"k_{name}{((buttons & flag) != 0 ? 1 : 0)}");

    private static string VerdictKey(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "a",
        ShotVerdict.Recovering => "r",
        ShotVerdict.Moving => "m",
        _ => "j",
    };

    private static string F(string color, string text) => $"<font color='{color}'>{text}</font>";

    /// <summary>
    /// The center panel sizes each line from its text, not its images, so an image taller than the line
    /// overflows and gets clipped. Each image row carries a &amp;nbsp; at a font size matching the image
    /// height so the line (and the panel) reserves the right room. Tested in game: inline style works,
    /// the fontSize-xl/xxl classes over-reserve.
    /// </summary>
    private static void Row(StringBuilder sb, string content, int px)
        => sb.Append("<span style='font-size:").Append(px).Append("px;'>").Append(content).Append("&nbsp;</span><br>");

    private static string Small(string content) => $"<span style='font-size:16px;'>{content}</span>";

    public static string Build(string baseUrl, PlayerButtons buttons, AccuracySnapshot s, IReadOnlyList<ShotRecord> shots,
                               int shotSlots, bool showKeys, bool showAccuracy, float recoveringRatio)
    {
        string b = baseUrl.EndsWith('/') ? baseUrl : baseUrl + "/";
        var sb = new StringBuilder(2048);

        if (showKeys)
        {
            //        [W]
            //     [A][S][D]
            // [SHIFT][CTRL][SPACE] [M1][M2]
            Row(sb, Key(b, buttons, PlayerButtons.Forward, "w"), 32);
            Row(sb, Key(b, buttons, PlayerButtons.Moveleft, "a")
                  + Key(b, buttons, PlayerButtons.Back, "s")
                  + Key(b, buttons, PlayerButtons.Moveright, "d"), 32);
            Row(sb, Key(b, buttons, PlayerButtons.Speed, "shift")
                  + Key(b, buttons, PlayerButtons.Duck, "ctrl")
                  + Key(b, buttons, PlayerButtons.Jump, "space")
                  + "&nbsp;"
                  + Key(b, buttons, PlayerButtons.Attack, "m1")
                  + Key(b, buttons, PlayerButtons.Attack2, "m2"), 32);
        }

        if (!showAccuracy) return sb.ToString();

        // Speed gauge: scaled to the weapon's max speed, white tick = accuracy limit (34%).
        float max = Math.Max(1f, s.MaxSpeed);
        int level = (int)MathF.Round(Math.Clamp(s.Speed / max, 0f, 1f) * GaugeLevels);
        Row(sb, Img(b, $"g{level:00}"), 16);

        // Verdict pill + numbers on one line (numbers stay small so the line doesn't wrap).
        var line = new StringBuilder();
        if (s.IsGun)
        {
            var live = s.Verdict(recoveringRatio);
            line.Append(Img(b, $"v_{VerdictKey(live)}")).Append("&nbsp;");
            line.Append(Small(F(HudRenderer.VerdictColor(live), $"{s.Speed:0}") + F(HudRenderer.ColLabel, $"/{s.AccurateSpeed:0} · {s.Quality * 100f:0}%")));
        }
        else
        {
            line.Append(Small(F(HudRenderer.ColLabel, $"{s.Speed:0} u/s")));
        }
        if (s.VelocityModifier < 0.995f)
            line.Append(Small(F(HudRenderer.ColMoving, $" · slow {s.VelocityModifier * 100f:0}%")));
        Row(sb, line.ToString(), s.IsGun ? 30 : 18);

        // Shot graph: oldest → newest, empty slots padded so the strip doesn't jump around.
        var dots = new StringBuilder();
        for (int i = 0; i < shotSlots - shots.Count; i++) dots.Append(Img(b, "de"));
        foreach (var shot in shots.Skip(Math.Max(0, shots.Count - shotSlots)))
            dots.Append(Img(b, $"{(shot.HasEngineData ? "h" : "d")}{VerdictKey(shot.Verdict)}"));
        Row(sb, dots.ToString(), 16);

        if (shots.Count > 0)
        {
            var last = shots[^1];
            float ratio = last.State.AccurateSpeed > 0 ? last.State.Speed / last.State.AccurateSpeed : 0;
            var t = F(HudRenderer.VerdictColor(last.Verdict), $"last {HudRenderer.VerdictText(last.Verdict)}")
                  + F(HudRenderer.ColLabel, $" {last.State.Speed:0}u/s {ratio:0.0}× #{last.ShotInSpray}");
            if (last.HasEngineData)
            {
                float punch = MathF.Sqrt(last.AimPunchPitch * last.AimPunchPitch + last.AimPunchYaw * last.AimPunchYaw);
                if (punch > 0.01f) t += F(HudRenderer.ColRecovering, $" punch {punch:0.0}°");
            }
            sb.Append(Small(t));
        }

        return sb.ToString();
    }
}
