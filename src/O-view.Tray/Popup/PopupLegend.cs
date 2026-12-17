using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using OView.App.Rendering;
using OView.Presentation.Panel;
using Brush = System.Windows.Media.Brush;
using Brushes = System.Windows.Media.Brushes;
using Panel = System.Windows.Controls.Panel;
using Point = System.Windows.Point;
using Size = System.Windows.Size;
using ToolTip = System.Windows.Controls.ToolTip;

namespace OView.Tray.Popup;

/// <summary>
/// The model legend under the doughnuts: a colour chip and a name for every model, wrapping onto
/// as many lines as it takes.
///
/// <para>A panel of its own because each line is centred by itself. A <c>WrapPanel</c> can only
/// centre the whole block, which leaves a short last line hanging at the left of it.</para>
/// </summary>
internal sealed class PopupLegend : Panel
{
    /// <summary>The entries line by line, as the last measure broke them.</summary>
    private readonly List<List<UIElement>> _lines = [];

    /// <param name="owner">Where the palette and the cards resolve from.</param>
    /// <param name="entries">The models, in the order the rings run.</param>
    public void Populate(FrameworkElement owner, IReadOnlyList<PanelModelLegendEntryView> entries)
    {
        Children.Clear();

        // Gone rather than empty with no model to name, so its gap goes too.
        Visibility = entries.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var entry in entries)
        {
            var chip = HoverCard.Chip(PopupDoughnut.Swatch(owner, entry.Slot, entry.GreyStep));
            chip.VerticalAlignment = VerticalAlignment.Center;
            chip.Margin = new Thickness(0, 0, PanelMetrics.LegendChipGapDip, 0);
            DockPanel.SetDock(chip, Dock.Left);

            // The fill is what lets the pointer find the gap between the chip and the name.
            var cell = new DockPanel { Background = Brushes.Transparent, ToolTip = HoverCard.Text(owner, entry.Id) };
            HoverCard.ApplyTiming(cell);
            cell.Children.Add(chip);
            cell.Children.Add(new TextBlock
            {
                Text = entry.Name,
                FontSize = PanelMetrics.LegendFontSize,
                Foreground = (Brush)owner.FindResource("TextSecondary"),
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
            Children.Add(cell);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        _lines.Clear();
        double used = 0, widest = 0;
        foreach (UIElement entry in InternalChildren)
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
                PlaceCard((FrameworkElement)entry, finalSize.Width - x);
                x += entry.DesiredSize.Width + PanelMetrics.LegendEntryGapDip;
            }

            y += LineHeight(line) + PanelMetrics.LegendLineGapDip;
        }

        return finalSize;
    }

    private static double LineHeight(List<UIElement> line) => line.Max(e => e.DesiredSize.Height);

    /// <summary>The card opens under its entry, moved left by what would otherwise leave the panel.</summary>
    private static void PlaceCard(FrameworkElement entry, double roomDip)
    {
        var card = (ToolTip)entry.ToolTip;
        card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        ToolTipService.SetPlacement(entry, PlacementMode.Bottom);
        ToolTipService.SetHorizontalOffset(entry, Math.Min(0, roomDip - card.DesiredSize.Width));
        ToolTipService.SetVerticalOffset(entry, 0);
    }
}
