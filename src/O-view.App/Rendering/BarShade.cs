using System.Globalization;

namespace OView.App.Rendering;

/// <summary>
/// The colour of one bar in the 31-day chart: the busier the day, the further from the panel
/// its shade. Stated once so a day is the same blue on both heads.
///
/// <para>Today's bar is not shaded: it keeps <c>AccentBg</c>, which says which day it is. A day
/// with no bar has no shade either, so neither belongs here.</para>
/// </summary>
public static class BarShade
{
    /// <summary>
    /// The hex for a bar at <paramref name="fraction"/> of the ramp, 0 the low end and 1 the
    /// high end, held to that range. A straight line per channel between the palette's two
    /// ends: the fraction already carries the curve that keeps one large day from flattening
    /// the rest, so a second curve here would undo it.
    /// </summary>
    public static string Hex(double fraction, bool light)
    {
        // Written so that a fraction that is not a number lands on the low end too.
        var t = fraction > 0 ? Math.Min(fraction, 1) : 0;
        var low = PanelPalette.Get("ChartShadeLow", light);
        var high = PanelPalette.Get("ChartShadeHigh", light);

        return $"#{Blend(low, high, 1, t):X2}{Blend(low, high, 3, t):X2}{Blend(low, high, 5, t):X2}";
    }

    /// <summary>One channel, its two hex digits starting at <paramref name="at"/>.</summary>
    private static int Blend(string low, string high, int at, double t)
    {
        var from = Channel(low, at);
        return (int)Math.Round(from + (Channel(high, at) - from) * t, MidpointRounding.AwayFromZero);
    }

    private static int Channel(string hex, int at) =>
        int.Parse(hex.AsSpan(at, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
}
