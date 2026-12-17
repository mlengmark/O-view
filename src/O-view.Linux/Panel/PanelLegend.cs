using Avalonia;
using Avalonia.Controls;
using OView.App.Rendering;
using OView.Presentation.Panel;

namespace OView.Linux.Panel;

/// <summary>
/// The model legend under the doughnuts: a colour chip and a name for every model, wrapping onto
/// as many lines as it takes.
///
/// <para>A panel of its own because each line is centred by itself. A <see cref="WrapPanel"/>
/// centres only the whole block, which leaves a short last line hanging at the left of it.</para>
/// </summary>
internal sealed class PanelLegend : Avalonia.Controls.Panel
{
    /// <summary>Space between an entry and the card that opens under it.</summary>
    private const double CardGapDip = 4;

    /// <summary>The entries line by line, as the last measure broke them.</summary>
    private readonly List<List<Control>> _lines = [];

    /// <param name="entries">The models, in the order the rings run.</param>
    public PanelLegend(LinuxPanelTheme theme, IReadOnlyList<PanelModelLegendEntryView> entries)
    {
        var cards = new PanelHoverCard(theme);
        foreach (var entry in entries)
        {
            var swatch = PanelDoughnut.Swatch(theme, entry.Slot, entry.GreyStep);
            Children.Add(cards.ModelName(entry.Name, entry.Id, swatch, PanelMetrics.LegendFontSize));
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _lines.Clear();
        double used = 0, widest = 0;
        foreach (var entry in Children)
        {
            entry.Measure(availableSize);
            var width = entry.DesiredSize.Width;
            if (_lines.Count == 0 || used + PanelMetrics.LegendEntryGapDip + width > availableSize.Width)
            {
                _lines.Add([]);
                used = width;
            }
            else
            {
                used += PanelMetrics.LegendEntryGapDip + width;
            }

            _lines[^1].Add(entry);
            widest = Math.Max(widest, used);
        }

        return new Size(widest, _lines.Sum(LineHeight) + PanelMetrics.LegendLineGapDip * Math.Max(0, _lines.Count - 1));
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        double y = 0;
        foreach (var line in _lines)
        {
            var width = line.Sum(e => e.DesiredSize.Width) + PanelMetrics.LegendEntryGapDip * (line.Count - 1);
            var x = Math.Max(0, (finalSize.Width - width) / 2);
            foreach (var entry in line)
            {
                entry.Arrange(new Rect(new Point(x, y), entry.DesiredSize));
                PlaceCard(entry, finalSize.Width - x);
                x += entry.DesiredSize.Width + PanelMetrics.LegendEntryGapDip;
            }

            y += LineHeight(line) + PanelMetrics.LegendLineGapDip;
        }

        return finalSize;
    }

    private static double LineHeight(List<Control> line) => line.Max(e => e.DesiredSize.Height);

    /// <summary>
    /// The card opens under its entry, moved left by what would otherwise leave the panel: an
    /// entry can stand anywhere across it, and a long one leaves no room on either side.
    /// </summary>
    private static void PlaceCard(Control entry, double roomDip)
    {
        ToolTip.SetPlacement(entry, PlacementMode.BottomEdgeAlignedLeft);
        ToolTip.SetHorizontalOffset(entry, Math.Min(0, roomDip - PanelHoverCard.NaturalWidth((Control)ToolTip.GetTip(entry)!)));
        ToolTip.SetVerticalOffset(entry, CardGapDip);
    }
}
