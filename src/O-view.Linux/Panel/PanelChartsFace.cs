using Avalonia;
using Avalonia.Controls;
using OView.App.Rendering;
using OView.Presentation.Panel;
using static OView.Linux.Panel.PanelPrimitives;

namespace OView.Linux.Panel;

/// <summary>
/// The local block's first face: the two doughnuts, the legend that names their colours, a
/// dividing line and the 31-day chart. Everything is read from <see cref="PanelChartsFaceView"/>,
/// so the rings, the legend and the bars are always one measure's.
/// </summary>
internal sealed class PanelChartsFace(LinuxPanelTheme theme)
{
    private const double DoughnutsGapAboveDip = 10;

    private const double DoughnutColumnGapDip = 12;

    private readonly PanelDoughnut _doughnut = new(theme);
    private readonly PanelGraph _graph = new(theme);

    private LinuxMotion _motion = null!;

    /// <summary>The doughnuts last built, which <see cref="FillIn"/> sweeps.</summary>
    private PanelDoughnut.Ring[] _rings = [];

    /// <summary>Moves the bars and the rings on <paramref name="motion"/> from the next build on.</summary>
    public void Use(LinuxMotion motion)
    {
        _motion = motion;
        _graph.Use(motion);
    }

    /// <summary>The doughnuts sweep in together after <paramref name="sweepDelayMs"/>, and bar <c>i</c> rises from <paramref name="barStartMs"/>.</summary>
    public void FillIn(double sweepDelayMs, Func<int, double> barStartMs)
    {
        foreach (var ring in _rings)
        {
            _doughnut.Sweep(ring, _motion, sweepDelayMs);
        }

        _graph.Rise(barStartMs);
    }

    /// <summary>Tightens the gaps and the chart with the rest of the panel; the rings and the type stay put.</summary>
    /// <param name="switching">The other measure on this same face: the rings and the legend change at once, and the bars move on from the old ones.</param>
    public void AddTo(StackPanel block, PanelChartsFaceView view, PanelDensity density, bool switching)
    {
        var scale = density.SpacingScale;

        var today = _doughnut.Build(view.Today, view.Legend, cardOpensLeft: false, out var todayRing);
        var window = _doughnut.Build(view.Window, view.Legend, cardOpensLeft: true, out var windowRing);
        Grid.SetColumn(window, 2);
        _rings = [todayRing, windowRing];

        var doughnuts = new Grid
        {
            ColumnDefinitions = new ColumnDefinitions($"*,{DoughnutColumnGapDip},*"),
            Margin = new Thickness(0, DoughnutsGapAboveDip * scale, 0, 0),
        };
        doughnuts.Children.Add(today);
        doughnuts.Children.Add(window);
        block.Children.Add(doughnuts);

        // Not there rather than empty with no model to name, so its gap goes too.
        if (view.Legend.Count > 0)
        {
            block.Children.Add(new PanelLegend(theme, view.Legend)
            {
                Margin = new Thickness(0, PanelMetrics.LegendGapAboveDip * scale, 0, 0),
            });
        }

        if (_graph.Chart(view.Chart, density, moveFromShown: switching) is { } chart)
        {
            var divider = SoftLine(theme);
            divider.Margin = new Thickness(
                0, PanelMetrics.GraphicsDividerGapAboveDip * scale, 0, PanelMetrics.GraphicsDividerGapBelowDip * scale);
            block.Children.Add(divider);
            block.Children.Add(chart);
        }
    }
}
