using OView.Core.Models;
using OView.Presentation.Text;

namespace OView.Presentation.Panel;

/// <summary>
/// The local block's charts face: the two doughnuts, the legend that names their colours, and
/// the 31-day chart. Output and Overall differ in the figures, never in the shape.
///
/// <para><b>Nothing here is computed afresh.</b> The rings and the chart are cut from the
/// views <see cref="PanelSections.ModelFace"/> and <see cref="PanelSections.LocalTotals"/>
/// already build, so this face and the two older ones cannot state different figures. What is
/// new is only what is left out and what is added: the model table is not drawn here, so a
/// legend takes over naming the colours.</para>
/// </summary>
/// <param name="Title">The block's title, as words.</param>
/// <param name="Subtitle">The window and the total behind the figures, as the totals face words it.</param>
/// <param name="FlipLabel">What the flip tag reads while this face shows: <c>breakdown</c>.</param>
/// <param name="Today">Today's doughnut.</param>
/// <param name="Window">The 31-day doughnut.</param>
/// <param name="Legend">
/// One entry for every model that has a row, in the order the rings run. A section's
/// <see cref="PanelModelSectionView.Row"/> is an index into this list on this face.
/// </param>
/// <param name="GreyCount">How many greys the models after the third need, as on the breakdown face.</param>
/// <param name="Chart">The 31-day bars, each column carrying its <see cref="PanelGraphColumnView.Shade"/>.</param>
/// <param name="WindowCaveat">What qualifies the 31-day figures, empty when nothing does.</param>
public sealed record PanelChartsFaceView(
    string Title,
    string Subtitle,
    string FlipLabel,
    PanelModelDoughnutView Today,
    PanelModelDoughnutView Window,
    IReadOnlyList<PanelModelLegendEntryView> Legend,
    int GreyCount,
    PanelLocalChartView Chart,
    string WindowCaveat);

/// <summary>One legend entry: a model's colour and its name.</summary>
/// <param name="Name">The model's published name, or its raw id when it is not recognised.</param>
/// <param name="Id">The raw model id as recorded, for the tooltip a trimmed name needs.</param>
/// <param name="Slot">0–2 for a chromatic model, or -1 for a grey, as on <see cref="PanelModelRowView.Slot"/>.</param>
/// <param name="GreyStep">0 for the first grey, counting up; -1 for a chromatic model.</param>
public sealed record PanelModelLegendEntryView(string Name, string Id, int Slot, int GreyStep);

/// <summary>
/// The local block's breakdown face: the tables, no doughnut and no chart.
/// </summary>
/// <param name="Title">The block's title, as words.</param>
/// <param name="Subtitle">The unit behind the figures, as the model face words it.</param>
/// <param name="FlipLabel">What the flip tag reads while this face shows: <c>charts</c>.</param>
/// <param name="Table">A row for every model in the store, nothing folded into "other".</param>
/// <param name="Total">The row that closes the model table.</param>
/// <param name="KindTable">
/// The token kinds, in Overall only, with neither a total nor a value row: those are
/// <paramref name="Total"/>. Null in Output, which has no kinds to name.
/// </param>
/// <param name="GreyCount">How many greys the models after the third need.</param>
/// <param name="WindowCaveat">What qualifies the 31-day figures, empty when nothing does.</param>
public sealed record PanelBreakdownFaceView(
    string Title,
    string Subtitle,
    string FlipLabel,
    PanelModelTableView Table,
    PanelModelTotalView Total,
    PanelLocalTableView? KindTable,
    int GreyCount,
    string WindowCaveat);

/// <summary>
/// The model table's closing row: both windows' tokens and estimated value.
///
/// <para>Its tokens are the doughnut centres' totals and its value is the figure the totals
/// face's value row has always shown. <b>With a model that has no rate the value is still that
/// figure, the sum of the priced ones</b>, and the caveat under the tables names what it leaves
/// out; with nothing priced at all it reads <c>unknown</c>, never <c>$0.00</c> (rule 6).</para>
/// </summary>
/// <param name="Label">The row's label.</param>
/// <param name="Today">Today's tokens and value.</param>
/// <param name="Window">The window's tokens and value.</param>
public sealed record PanelModelTotalView(string Label, PanelModelFigureView Today, PanelModelFigureView Window);

/// <summary>
/// Builds the local block's two faces. They sit beside <see cref="PanelSections.LocalTotals"/>
/// and <see cref="PanelSections.ModelFace"/>, which stay as they are, and read the figures from
/// them.
/// </summary>
public static class PanelLocalFaces
{
    /// <summary>The charts face for the chosen measure.</summary>
    public static PanelChartsFaceView Charts(
        PanelStatistics stats, UsageSnapshot snapshot, TimeZoneInfo zone, PanelViewChoice view)
    {
        var totals = PanelSections.LocalTotals(stats, snapshot, zone, view);
        var models = PanelSections.ModelFace(stats, view);

        return new PanelChartsFaceView(
            totals.Title,
            totals.Subtitle,
            TokenText.BreakdownFlipLabel,
            models.Today,
            models.Window,
            [.. models.Table.Rows.Select(r => new PanelModelLegendEntryView(r.Name, r.Id, r.Slot, r.GreyStep))],
            models.GreyCount,
            totals.Chart,
            totals.WindowCaveat);
    }

    /// <summary>The breakdown face for the chosen measure.</summary>
    public static PanelBreakdownFaceView Breakdown(PanelStatistics stats, PanelViewChoice view)
    {
        var models = PanelSections.ModelFace(stats, view);
        var output = view.Measure == PanelMeasure.Output;

        // The kind rows are the totals face's own, minus the two rows that now live in Total.
        PanelLocalTableView? kinds = null;
        if (!output)
        {
            var overall = PanelSections.OverallTable(stats);
            kinds = new PanelLocalTableView(
                overall.Headers, [.. overall.Rows.Where(r => r.RowKind == PanelLocalRowKind.Figure)]);
        }

        return new PanelBreakdownFaceView(
            PanelText.LocalBlockTitle,
            models.Subtitle,
            TokenText.ChartsFlipLabel,
            models.Table,
            new PanelModelTotalView(
                TokenText.TokenBreakdownTotalLabel,
                Total(output ? stats.TokensToday : stats.CompositionToday.Total,
                    output ? stats.EstTodayOutputValue : stats.EstTodayValue),
                Total(output ? stats.Tokens31Days : stats.Composition31Days.Total,
                    output ? stats.Est31DaysOutputValue : stats.Est31DaysValue)),
            kinds,
            models.GreyCount,
            models.WindowCaveat);
    }

    private static PanelModelFigureView Total(long tokens, EstimatedUsd value) =>
        new(UsageFormatter.Tokens(tokens), UsageFormatter.Usd(value.Value), value.Value is not null);
}
