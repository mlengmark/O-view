using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using OView.App.Rendering;
using OView.Presentation.Panel;
using static OView.Linux.Panel.PanelPrimitives;

namespace OView.Linux.Panel;

/// <summary>
/// The local block's second face, tables only: every model with its closing <c>Total</c> row and,
/// in Overall, the token kinds under it.
///
/// <para>Everything is read from <see cref="PanelBreakdownFaceView"/>. Which models, in which
/// order and in which colour was decided there, so the rows and the doughnuts' sections cannot
/// disagree; what is left here is the table's grammar, which is the kind table's with a group
/// heading added.</para>
/// </summary>
internal sealed class PanelModelFace(LinuxPanelTheme theme)
{
    /// <summary>Space above the kind table, under the model table's <c>Total</c>.</summary>
    private const double KindTableGapDip = 10;

    /// <summary>Space above and below the text in a row, before the density.</summary>
    private const double RowPaddingDip = 4;

    private const double HeaderGapBelowDip = 4;

    private const double GroupGapBelowDip = 2;

    /// <summary>
    /// The four data columns' headings, one size down from the kind table's, as on the Windows
    /// panel: the columns are narrow enough that <c>EST. VALUE</c> would fill its cell at theirs.
    /// </summary>
    private const double DataHeaderFontSize = 9;

    /// <summary>The line's own pixel, which a cell's text keeps clear of.</summary>
    private const double LineDip = 1;

    private const int DataColumns = 4;

    private readonly PanelHoverCard _cards = new(theme);

    private readonly PanelTotalsTable _kinds = new(theme);

    /// <summary>
    /// The face's tables, one under the other, and their rows from the top. Tightens the rows with
    /// the rest of the panel; the type stays put.
    /// </summary>
    public (StackPanel Tables, IReadOnlyList<Grid> Grids) Build(PanelBreakdownFaceView view, double spacingScale)
    {
        List<Grid> grids = [Table(view.Table, view.Total, spacingScale)];
        if (view.KindTable is { } kindTable)
        {
            var kinds = _kinds.Build(kindTable, spacingScale);
            kinds.Margin = new Thickness(0, KindTableGapDip * spacingScale, 0, 0);
            grids.Add(kinds);
        }

        var tables = new StackPanel();
        tables.Children.AddRange(grids);
        return (tables, grids);
    }

    private Grid Table(PanelModelTableView view, PanelModelTotalView total, double scale)
    {
        // The name is the star, so a wider compact panel only gives the names more room.
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star));
        for (var i = 0; i < DataColumns; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition(PanelMetrics.ModelColumnDip, GridUnitType.Pixel));
        }

        var rowCount = view.Rows.Count + 3;
        for (var i = 0; i < rowCount; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        }

        AddHeading(grid, view.TodayGroup, PanelMetrics.TableHeaderFontSize, 0, 1, 2, GroupGapBelowDip * scale);
        AddHeading(grid, view.WindowGroup, PanelMetrics.TableHeaderFontSize, 0, 3, 2, GroupGapBelowDip * scale);
        for (var i = 0; i < view.Headers.Count; i++)
        {
            AddHeading(
                grid, view.Headers[i], i == 0 ? PanelMetrics.TableHeaderFontSize : DataHeaderFontSize,
                1, i, 1, HeaderGapBelowDip * scale);
        }

        for (var i = 0; i < view.Rows.Count; i++)
        {
            var row = view.Rows[i];
            var swatch = PanelDoughnut.Swatch(theme, row.Slot, row.GreyStep);
            AddRow(
                grid, _cards.ModelName(row.Name, row.Id, swatch, PanelMetrics.ModelTokensFontSize),
                row.Today, row.Window, i + 2, scale);
        }

        var label = Text(total.Label, PanelMetrics.ModelTokensFontSize, theme["TextPrimary"], FontWeight.SemiBold);
        label.VerticalAlignment = VerticalAlignment.Center;
        AddRow(grid, label, total.Today, total.Window, rowCount - 1, scale, closing: true);

        // Last, so they stand over the row lines they cross. Those between a pair start under the
        // group heading, which runs across them.
        for (var i = 0; i < DataColumns; i++)
        {
            var line = ColumnLine(theme);
            Grid.SetRowSpan(line, rowCount - i % 2);
            PanelTotalsTable.Place(grid, line, i % 2, 1 + i);
        }

        return grid;
    }

    private void AddHeading(Grid grid, string text, double fontSize, int row, int column, int span, double gapBelow)
    {
        var heading = Caption(text, fontSize, theme["TextMuted"]);

        // The whole column, without the padding the kind table's cells keep: the wider Linux font needs
        // it, and the padding is equal on both sides, so the centre does not move.
        heading.HorizontalAlignment = column > 0 ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        heading.Margin = new Thickness(heading.Margin.Left, 0, 0, gapBelow);
        Grid.SetColumnSpan(heading, span);
        PanelTotalsTable.Place(grid, heading, row, column);
    }

    /// <param name="closing">The <c>Total</c> row, whose values are as bold as its tokens.</param>
    private void AddRow(
        Grid grid, Control name, PanelModelFigureView today, PanelModelFigureView window, int gridRow, double scale,
        bool closing = false)
    {
        var above = LineDip + RowPaddingDip * scale;
        var below = RowPaddingDip * scale;

        var line = SoftLine(theme);
        line.VerticalAlignment = VerticalAlignment.Top;
        Grid.SetColumnSpan(line, grid.ColumnDefinitions.Count);
        PanelTotalsTable.Place(grid, line, gridRow, 0);

        name.Margin = new Thickness(0, above, PanelMetrics.TableCellPadRightDip, below);
        PanelTotalsTable.Place(grid, name, gridRow, 0);

        PanelModelFigureView[] windows = [today, window];
        for (var i = 0; i < windows.Length; i++)
        {
            var tokens = Figure(windows[i].Tokens, PanelMetrics.ModelTokensFontSize, FontWeight.SemiBold, "TextPrimary", above, below);
            PanelTotalsTable.Place(grid, tokens, gridRow, 1 + 2 * i);

            var value = Figure(
                windows[i].Value, PanelMetrics.ModelValueFontSize, closing ? FontWeight.SemiBold : FontWeight.Normal,
                !windows[i].ValueKnown ? "TextMuted" : closing ? "TextPrimary" : "TextSecondary", above, below);
            PanelTotalsTable.Place(grid, value, gridRow, 2 + 2 * i);
        }
    }

    private TextBlock Figure(string text, double fontSize, FontWeight weight, string brush, double above, double below)
    {
        var figure = Text(text, fontSize, theme[brush], weight);
        figure.FontFeatures = [new FontFeature { Tag = "tnum" }];
        figure.HorizontalAlignment = HorizontalAlignment.Center;
        figure.VerticalAlignment = VerticalAlignment.Center;

        // The whole column but the line's pixel, as the headings have: the wider Linux font needs it
        // for a total, and the same inset on both sides leaves the centre where the padding puts it.
        figure.Margin = new Thickness(LineDip, above, LineDip, below);
        return figure;
    }
}
