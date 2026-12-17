using System.Windows;
using System.Windows.Controls;
using OView.App.Rendering;
using OView.Presentation.Panel;

namespace OView.Tray.Popup;

/// <summary>
/// The local block's first face: the two doughnuts, the legend that names their colours, a
/// dividing line and the 31-day chart. Everything is read from <see cref="PanelChartsFaceView"/>,
/// so the rings, the legend and the bars are always one measure's.
/// </summary>
internal sealed class PopupChartsFace(
    FrameworkElement owner, Grid doughnuts, PopupLegend legend, FrameworkElement divider, Canvas chartHost)
{
    private const double DoughnutsGapAboveDip = 10;

    private const double DoughnutColumnGapDip = 12;

    private readonly PopupDoughnut _today = new(owner, cardOpensLeft: false);
    private readonly PopupDoughnut _window = new(owner, cardOpensLeft: true);
    private readonly PopupGraph _graph = new(owner, chartHost);

    private PanelLocalChartView? _chart;

    public void Start()
    {
        doughnuts.ColumnDefinitions.Add(new ColumnDefinition());
        doughnuts.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(DoughnutColumnGapDip) });
        doughnuts.ColumnDefinitions.Add(new ColumnDefinition());
        doughnuts.Children.Add(_today.Build());

        var window = _window.Build();
        Grid.SetColumn(window, 2);
        doughnuts.Children.Add(window);
    }

    /// <summary>Fills the face at rest. The chart waits for <see cref="DrawChart"/>, having no width before layout.</summary>
    public void Populate(PanelChartsFaceView view)
    {
        _today.Populate(view.Today, view.Legend);
        _window.Populate(view.Window, view.Legend);
        legend.Populate(owner, view.Legend);
        _chart = view.Chart;
    }

    /// <summary>
    /// The other measure: the rings' sections and the bars move to it together, and the totals and
    /// the legend change at once.
    /// </summary>
    public void SwitchTo(PanelChartsFaceView view)
    {
        _today.MoveTo(view.Today, view.Legend);
        _window.MoveTo(view.Window, view.Legend);
        legend.Populate(owner, view.Legend);
        _chart = view.Chart;
        _graph.MoveTo(view.Chart);
    }

    /// <summary>A frame of <see cref="SwitchTo"/>, <paramref name="atMs"/> after the press, for a verification render.</summary>
    public void ApplyPartialSwitch(PanelChartsFaceView view, double atMs)
    {
        _today.ApplyPartialMove(view.Today, view.Legend, atMs);
        _window.ApplyPartialMove(view.Window, view.Legend, atMs);
        legend.Populate(owner, view.Legend);
        _graph.ApplyPartialMove(view.Chart, atMs);
    }

    /// <summary>What the face shows now, mid-move included, for <c>--motion-check</c>.</summary>
    public Shown Readout => new(_today.Readout.Total, _window.Readout.Total, _window.Readout.Sections, _graph.Bars);

    /// <summary>See <see cref="Readout"/>.</summary>
    public sealed record Shown(
        string TodayTotal, string WindowTotal,
        IReadOnlyDictionary<string, (double Start, double Length)> Sections,
        IReadOnlyList<(double Height, System.Windows.Media.Color Shade)> Bars);

    /// <summary>Draws the chart against its laid-out width and the height the density gave it.</summary>
    public void DrawChart()
    {
        if (_chart is { } chart)
        {
            _graph.Draw(chart);
        }
    }

    /// <summary>The doughnuts sweep and the bars rise.</summary>
    /// <param name="sweepDelayMs">When the sweep starts.</param>
    /// <param name="barStartMs">When bar <c>i</c> starts rising.</param>
    /// <returns>When the last of it ends, in milliseconds.</returns>
    public double FillIn(double sweepDelayMs, Func<int, double> barStartMs)
    {
        _today.Sweep(sweepDelayMs);
        _window.Sweep(sweepDelayMs);
        return Math.Max(sweepDelayMs + PanelMotion.Ms(PanelMotion.DoughnutSweepBaseMs), _graph.Rise(barStartMs));
    }

    /// <summary>Tightens the gaps and the chart with the rest of the panel; the rings and the type stay put.</summary>
    public void ApplyDensity(PanelDensity density)
    {
        var scale = density.SpacingScale;
        doughnuts.Margin = new Thickness(0, DoughnutsGapAboveDip * scale, 0, 0);
        legend.Margin = new Thickness(0, PanelMetrics.LegendGapAboveDip * scale, 0, 0);
        divider.Margin = new Thickness(
            0, PanelMetrics.GraphicsDividerGapAboveDip * scale, 0, PanelMetrics.GraphicsDividerGapBelowDip * scale);
        chartHost.Height = PanelMetrics.ChartHeightDip * density.GraphScale + PanelMetrics.ChartAxisBandDip;
    }
}
