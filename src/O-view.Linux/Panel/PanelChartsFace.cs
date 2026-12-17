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

    private readonly PanelDoughnut _today = new(theme, cardOpensLeft: false);
    private readonly PanelDoughnut _window = new(theme, cardOpensLeft: true);
    private readonly PanelGraph _graph = new(theme);

    /// <summary>Moves the bars and the rings on <paramref name="motion"/>, from rest.</summary>
    public void Use(LinuxMotion motion)
    {
        _today.Use(motion);
        _window.Use(motion);
        _graph.Use(motion);
    }

    /// <summary>Puts the bars and the rings at rest at once.</summary>
    public void Settle()
    {
        _today.Settle();
        _window.Settle();
        _graph.Settle();
    }

    /// <summary>The doughnuts sweep in together after <paramref name="sweepDelayMs"/>, and bar <c>i</c> rises from <paramref name="barStartMs"/>.</summary>
    public void FillIn(double sweepDelayMs, Func<int, double> barStartMs)
    {
        _today.Sweep(sweepDelayMs);
        _window.Sweep(sweepDelayMs);
        _graph.Rise(barStartMs);
    }

    /// <summary>Tightens the gaps and the chart with the rest of the panel; the rings and the type stay put.</summary>
    /// <param name="moveFromShown">The other measure on this same face: the totals and the legend change at once, and the rings' sections and the bars move on from the old ones.</param>
    public void AddTo(StackPanel block, PanelChartsFaceView view, PanelDensity density, bool moveFromShown)
    {
        var scale = density.SpacingScale;

        var today = _today.Build(view.Today, view.Legend, moveFromShown);
        var window = _window.Build(view.Window, view.Legend, moveFromShown);
        Grid.SetColumn(window, 2);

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

        if (_graph.Chart(view.Chart, density, moveFromShown) is { } chart)
        {
            var divider = SoftLine(theme);
            divider.Margin = new Thickness(
                0, PanelMetrics.GraphicsDividerGapAboveDip * scale, 0, PanelMetrics.GraphicsDividerGapBelowDip * scale);
            block.Children.Add(divider);
            block.Children.Add(chart);
        }
    }
}
