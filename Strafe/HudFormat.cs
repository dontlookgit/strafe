using CounterStrikeSharp.API;

namespace Strafe;

/// <summary>Shared, allocation-free HUD formatting primitives that do not initialize the text fragment cache.</summary>
internal static class HudFormat
{
    internal const string Accurate = "#3ddc84";
    internal const string Recovering = "#ffc83d";
    internal const string Moving = "#ff5c5c";
    internal const string Air = "#b48cff";
    internal const string Dim = "#4a4a4a";
    internal const string On = "#ffffff";
    internal const string Label = "#9aa4b2";

    internal static string VerdictColor(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => Accurate,
        ShotVerdict.Recovering => Recovering,
        ShotVerdict.Moving => Moving,
        _ => Air,
    };

    internal static string VerdictText(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "ACCURATE",
        ShotVerdict.Recovering => "RECOIL",
        ShotVerdict.Moving => "MOVING",
        _ => "AIRBORNE",
    };

    internal static string VerdictKey(ShotVerdict v) => v switch
    {
        ShotVerdict.Accurate => "a",
        ShotVerdict.Recovering => "r",
        ShotVerdict.Moving => "m",
        _ => "j",
    };

    internal static uint DisplayedButtonMask(PlayerButtons buttons)
    {
        // Gather the nine displayed source bits from PlayerButtons into a compact 9-bit mask.
        uint b = (uint)buttons;
        return ((b >> 3) & 1u) | ((b >> 8) & 2u) | ((b >> 2) & 4u) |
               ((b >> 7) & 8u) | ((b >> 12) & 16u) | ((b << 3) & 32u) |
               ((b << 5) & 64u) | ((b << 7) & 128u) | ((b >> 3) & 256u);
    }
}
