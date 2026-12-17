using OView.App.Rendering;

namespace OView.App.Tests;

/// <summary>
/// The 31-day chart's usage ramp: that it is the blend it claims to be, and that more usage is
/// more prominent on either panel. The contrast figures noted in <see cref="PanelPalette"/> are
/// measured again here, so editing a colour without re-measuring it fails.
/// </summary>
public class BarShadeTests
{
    [Theory]
    [InlineData(false, 0, "#264A7A")]
    [InlineData(false, 1, "#4E9AF2")]
    [InlineData(true, 0, "#8CB6E9")]
    [InlineData(true, 1, "#2364B4")]
    public void TheEndsOfTheRampAreThePalettesTwoColours(bool light, double fraction, string hex)
    {
        Assert.Equal(hex, BarShade.Hex(fraction, light));
        Assert.Equal(PanelPalette.Get(fraction == 0 ? "ChartShadeLow" : "ChartShadeHigh", light), hex);
    }

    [Theory]
    [InlineData(false, 0.5, "#3A72B6")]
    [InlineData(false, 0.25, "#305E98")]
    [InlineData(true, 0.5, "#588DCF")]
    public void TheBlendIsAStraightLinePerChannel(bool light, double fraction, string hex)
    {
        Assert.Equal(hex, BarShade.Hex(fraction, light));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void AFractionOutsideTheRampIsHeldToItsEnds(bool light)
    {
        Assert.Equal(BarShade.Hex(0, light), BarShade.Hex(-0.5, light));
        Assert.Equal(BarShade.Hex(0, light), BarShade.Hex(double.NaN, light));
        Assert.Equal(BarShade.Hex(1, light), BarShade.Hex(1.5, light));
        Assert.Equal(BarShade.Hex(1, light), BarShade.Hex(double.PositiveInfinity, light));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void MoreUsageStandsOutMoreFromThePanel(bool light)
    {
        var previous = AgainstPanel(0, light);

        for (var i = 1; i <= 20; i++)
        {
            var contrast = AgainstPanel(i / 20.0, light);
            Assert.True(contrast > previous, $"step {i}: {contrast:F2} after {previous:F2}");
            previous = contrast;
        }
    }

    [Theory]
    [InlineData(false, 0, 1.82)]
    [InlineData(false, 1, 5.61)]
    [InlineData(true, 0, 2.00)]
    [InlineData(true, 1, 5.61)]
    public void TheMeasuredContrastIsWhatThePaletteRecords(bool light, double fraction, double recorded)
    {
        Assert.InRange(AgainstPanel(fraction, light), recorded - 0.01, recorded + 0.01);
    }

    [Fact]
    public void TheFaintestLightBarIsAtLeastAsVisibleAsTheFaintestDarkOne()
    {
        Assert.True(AgainstPanel(0, light: true) >= AgainstPanel(0, light: false));
    }

    private static double AgainstPanel(double fraction, bool light)
    {
        var bar = Luminance(BarShade.Hex(fraction, light));
        var panel = Luminance(PanelPalette.Get("PanelBg", light));
        return (Math.Max(bar, panel) + 0.05) / (Math.Min(bar, panel) + 0.05);
    }

    /// <summary>WCAG relative luminance.</summary>
    private static double Luminance(string hex)
    {
        double Linear(int at)
        {
            var c = Convert.ToInt32(hex.Substring(at, 2), 16) / 255.0;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Linear(1) + 0.7152 * Linear(3) + 0.0722 * Linear(5);
    }
}
