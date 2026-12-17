using OView.Core.Models;
using OView.Presentation.Text;

namespace OView.Presentation.Panel;

/// <summary>
/// The local block's charts face: the two doughnuts, the legend that names their colours, and
/// the 31-day chart. Output and Overall differ in the figures, never in the shape.
///
/// <para>The model table is not drawn here, so a legend takes over naming the colours. Every
/// figure is one the breakdown face also states, from the same ranking of the models, so the
/// two faces cannot disagree.</para>
/// </summary>
/// <param name="Title">The block's title, as words.</param>
/// <param name="Subtitle">The window and the total behind the figures: <c>last 31 days · 24.5M output</c>.</param>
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
/// The local block's breakdown face: the tables, no doughnut and no chart. Output and Overall
/// differ in the figures, never in the shape.
/// </summary>
/// <param name="Title">The block's title, as words.</param>
/// <param name="Subtitle">The unit behind the figures: <c>by model · output tokens</c>.</param>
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
/// <para>Its tokens are the doughnut centres' totals and its value is the figure the
/// tiles' estimate states. <b>With a model that has no rate the value is still that
/// figure, the sum of the priced ones</b>, and the caveat under the tables names what it leaves
/// out; with nothing priced at all it reads <c>unknown</c>, never <c>$0.00</c> (rule 6).</para>
/// </summary>
/// <param name="Label">The row's label.</param>
/// <param name="Today">Today's tokens and value.</param>
/// <param name="Window">The window's tokens and value.</param>
public sealed record PanelModelTotalView(string Label, PanelModelFigureView Today, PanelModelFigureView Window);

/// <summary>
/// Builds the local block's two faces, once, for both heads. Output and Overall are decided
/// here and nowhere else, so neither head can pick its own and disagree:
/// <list type="bullet">
/// <item><b>Which total:</b> Output counts output tokens, Overall everything billed.</item>
/// <item><b>Which estimate:</b> Output prices the output alone, Overall prices everything,
/// which is what "Est. value" has always meant.</item>
/// <item><b>Which series:</b> the chart's bars and the rings follow the total.</item>
/// <item><b>Which wording:</b> value reads "spend" while the window is off-plan (F19).</item>
/// </list>
/// An unpriced figure reads unknown, never zero (rule 6), exactly as the tiles read it.
///
/// <para><b>Both faces are cut from one ranking of the models,</b> so a model wears one colour
/// on both rings, in the legend and in the table, and the rings' sections and the table's rows
/// are the same models in the same order.</para>
/// </summary>
public static class PanelLocalFaces
{
    /// <summary>The charts face for the chosen measure.</summary>
    public static PanelChartsFaceView Charts(
        PanelStatistics stats, UsageSnapshot snapshot, TimeZoneInfo zone, PanelViewChoice view)
    {
        var measure = view.Measure;
        var (ranked, rows) = PanelSections.RankModels(stats, measure);
        var graph = PanelSections.Graph(stats, snapshot, zone, measure);

        // Mondays, whatever the plan's own week is: this chart draws calendar weeks, and the
        // graph keeps the true reset lines.
        var weekMarks = stats.DailySeries
            .Select((day, column) => (day, column))
            .Where(t => t.day.Date.DayOfWeek == DayOfWeek.Monday)
            .Select(t => new PanelLocalWeekMarkView(t.column, graph.Columns[t.column].DateLabel))
            .ToList();

        return new PanelChartsFaceView(
            PanelText.LocalBlockTitle,
            TokenText.LocalSubtitle(measure, stats),
            TokenText.BreakdownFlipLabel,
            PanelSections.Doughnut(
                measure == PanelMeasure.Output ? stats.TokensToday : stats.CompositionToday.Total,
                TokenText.ModelTodayCaption, TokenText.TokenWindowToday, ranked.Select(m => m.Today).ToList(),
                rows, measure, stats.IsOffPlan),
            PanelSections.Doughnut(
                measure == PanelMeasure.Output ? stats.Tokens31Days : stats.Composition31Days.Total,
                TokenText.ModelWindowCaption(stats.WindowDays), TokenText.ModelWindowWords(stats.WindowDays),
                ranked.Select(m => m.Window).ToList(), rows, measure),
            [.. rows.Select(r => new PanelModelLegendEntryView(r.Name, r.Id, r.Slot, r.GreyStep))],
            Math.Max(0, rows.Count - PanelSections.ChromaticSlots),
            new PanelLocalChartView(graph.Columns, weekMarks, TokenText.ChartTodayLabel),
            TokenText.Caveat(stats));
    }

    /// <summary>
    /// The breakdown face for the chosen measure: a row per model in the store, closed by a
    /// total, and in Overall the token kinds under it.
    ///
    /// <para><b>Every model is a row.</b> The tiles fold the fourth into "other" because their
    /// bar has three colours to spend; this face has a table to list them in. Rows are ordered
    /// by the 31-day measure, largest first, and that order is the rings' order too.</para>
    ///
    /// <para>A model's value is unknown when it has no rate, and is worded as such. A model
    /// that did nothing today but is priced in the window reads as a known zero, not as unknown.</para>
    /// </summary>
    public static PanelBreakdownFaceView Breakdown(PanelStatistics stats, PanelViewChoice view)
    {
        var measure = view.Measure;
        var output = measure == PanelMeasure.Output;
        var (_, rows) = PanelSections.RankModels(stats, measure);

        return new PanelBreakdownFaceView(
            PanelText.LocalBlockTitle,
            TokenText.ModelFaceSubtitle(measure),
            TokenText.ChartsFlipLabel,
            new PanelModelTableView(
                [TokenText.ModelColumnHeader, TokenText.ModelTokensHeader, TokenText.ModelTodayValueHeader(stats.IsOffPlan),
                    TokenText.ModelTokensHeader, TokenText.ModelValueHeader],
                TokenText.TokenBreakdownTodayHeader,
                TokenText.TokenBreakdown31DaysHeader,
                rows),
            new PanelModelTotalView(
                TokenText.TokenBreakdownTotalLabel,
                Total(output ? stats.TokensToday : stats.CompositionToday.Total,
                    output ? stats.EstTodayOutputValue : stats.EstTodayValue),
                Total(output ? stats.Tokens31Days : stats.Composition31Days.Total,
                    output ? stats.Est31DaysOutputValue : stats.Est31DaysValue)),
            output ? null : PanelSections.KindTable(stats),
            Math.Max(0, rows.Count - PanelSections.ChromaticSlots),
            TokenText.Caveat(stats));
    }

    private static PanelModelFigureView Total(long tokens, EstimatedUsd value) =>
        new(UsageFormatter.Tokens(tokens), UsageFormatter.Usd(value.Value), value.Value is not null);
}
