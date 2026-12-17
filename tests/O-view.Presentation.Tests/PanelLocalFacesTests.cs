using OView.Core.Models;
using OView.Presentation.Panel;
using OView.Presentation.Samples;
using OView.Presentation.Text;

namespace OView.Presentation.Tests;

/// <summary>
/// The charts face and the breakdown face. Both are cut from one ranking of the models and one
/// set of statistics, so most of these tests are one claim: the two faces cannot disagree with
/// each other or with the statistics, for any sample state and either measure.
/// </summary>
public class PanelLocalFacesTests
{
    private static readonly PanelViewChoice Output = default;
    private static readonly PanelViewChoice Overall = new(PanelMeasure.Overall);

    private static SampleState State(string name) => SampleStates.All.Single(s => s.Name == name);

    public static TheoryData<string, bool> EveryStateInBothMeasures()
    {
        var data = new TheoryData<string, bool>();
        foreach (var state in SampleStates.All)
        {
            data.Add(state.Name, false);
            data.Add(state.Name, true);
        }

        return data;
    }

    private static PanelViewChoice ViewFor(bool overall) => overall ? Overall : Output;

    private static PanelChartsFaceView Charts(SampleState s, PanelViewChoice view) =>
        PanelLocalFaces.Charts(s.Stats, s.Snapshot, SampleStates.Zone, view);

    // ── the faces state what the statistics state ───────────────────────────────────

    [Theory]
    [MemberData(nameof(EveryStateInBothMeasures))]
    public void TheChartsFaceIsTheTotalsChartAndTheModelRings(string name, bool overall)
    {
        var state = State(name);
        var view = ViewFor(overall);
        var stats = state.Stats;

        var face = Charts(state, view);

        Assert.Equal(PanelText.LocalBlockTitle, face.Title);
        Assert.Equal(TokenText.LocalSubtitle(view.Measure, stats), face.Subtitle);
        Assert.Equal(TokenText.Caveat(stats), face.WindowCaveat);
        Assert.Equal(stats.DailySeries.Count, face.Chart.Columns.Count);
        Assert.Equal(
            stats.DailySeries.Select((d, i) => (d, i)).Where(t => t.d.Date.DayOfWeek == DayOfWeek.Monday).Select(t => t.i),
            face.Chart.WeekMarks.Select(m => m.Column));
        Assert.Equal(TokenText.ChartTodayLabel, face.Chart.TodayLabel);
        Assert.Equal(
            UsageFormatter.Tokens(overall ? stats.CompositionToday.Total : stats.TokensToday), face.Today.Total);
        Assert.Equal(
            UsageFormatter.Tokens(overall ? stats.Composition31Days.Total : stats.Tokens31Days), face.Window.Total);
        Assert.Equal(Math.Max(0, face.Legend.Count - 3), face.GreyCount);
        Assert.Equal("breakdown", face.FlipLabel);
    }

    [Theory]
    [MemberData(nameof(EveryStateInBothMeasures))]
    public void TheBreakdownFaceIsTheModelFacesTable(string name, bool overall)
    {
        var state = State(name);
        var view = ViewFor(overall);

        var face = PanelLocalFaces.Breakdown(state.Stats, view);

        Assert.Equal(TokenText.ModelFaceSubtitle(view.Measure), face.Subtitle);
        Assert.Equal(TokenText.Caveat(state.Stats), face.WindowCaveat);
        Assert.Equal(
            [TokenText.ModelColumnHeader, TokenText.ModelTokensHeader, TokenText.ModelTodayValueHeader(state.Stats.IsOffPlan),
                TokenText.ModelTokensHeader, TokenText.ModelValueHeader],
            face.Table.Headers);
        Assert.Equal(TokenText.TokenBreakdownTodayHeader, face.Table.TodayGroup);
        Assert.Equal(TokenText.TokenBreakdown31DaysHeader, face.Table.WindowGroup);
        Assert.Equal(
            state.Stats.Models31Days.Select(m => m.Model).Order(StringComparer.OrdinalIgnoreCase),
            face.Table.Rows.Select(r => r.Id).Order(StringComparer.OrdinalIgnoreCase));
        Assert.Equal(Math.Max(0, face.Table.Rows.Count - 3), face.GreyCount);
        Assert.Equal("charts", face.FlipLabel);
    }

    [Theory]
    [MemberData(nameof(EveryStateInBothMeasures))]
    public void TheLegendNamesEveryModelThatHasARowInTheTablesOrder(string name, bool overall)
    {
        var state = State(name);
        var view = ViewFor(overall);
        var rows = PanelLocalFaces.Breakdown(state.Stats, view).Table.Rows;

        var legend = Charts(state, view).Legend;

        Assert.Equal(
            rows.Select(r => (r.Name, r.Id, r.Slot, r.GreyStep)),
            legend.Select(e => (e.Name, e.Id, e.Slot, e.GreyStep)));
    }

    // ── the Total row ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The row is the doughnut centres' totals and the estimate the statistics state for the
    /// measure, in both measures and both windows.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryStateInBothMeasures))]
    public void TheTotalRowEqualsTheDoughnutCentresAndTheEstValueFigures(string name, bool overall)
    {
        var state = State(name);
        var view = ViewFor(overall);
        var rings = Charts(state, view);
        var stats = state.Stats;

        var total = PanelLocalFaces.Breakdown(state.Stats, view).Total;

        Assert.Equal(TokenText.TokenBreakdownTotalLabel, total.Label);
        Assert.Equal(rings.Today.Total, total.Today.Tokens);
        Assert.Equal(rings.Window.Total, total.Window.Tokens);
        Assert.Equal(UsageFormatter.Usd((overall ? stats.EstTodayValue : stats.EstTodayOutputValue).Value), total.Today.Value);
        Assert.Equal(UsageFormatter.Usd((overall ? stats.Est31DaysValue : stats.Est31DaysOutputValue).Value), total.Window.Value);
    }

    [Fact]
    public void WithAnUnpricedModelTheTotalIsThePricedFigureAndTheCaveatNamesWhatItLeavesOut()
    {
        var state = State("unpriced-model");

        var face = PanelLocalFaces.Breakdown(state.Stats, Overall);

        Assert.Equal(UsageFormatter.Usd(state.Stats.Est31DaysValue.Value), face.Total.Window.Value);
        Assert.True(face.Total.Window.ValueKnown);
        Assert.Contains("excludes", face.WindowCaveat);
        Assert.Contains("(no published rate)", face.WindowCaveat);
        var row = Assert.Single(face.Table.Rows, r => r.Id == "claude-brandnew-9");
        Assert.Equal(TokenText.UnpricedValue, row.Window.Value);
        Assert.False(row.Window.ValueKnown);
    }

    /// <summary>
    /// A real total is the sum of the priced rows, so the sample that has an unpriced model
    /// must add up the same way: its rows account for both windows' totals, in both measures.
    /// </summary>
    [Fact]
    public void TheUnpricedSamplesPricedRowsAddUpToTheTotal()
    {
        var stats = State("unpriced-model").Stats;

        Assert.Equal(stats.Est31DaysValue.Value, stats.Models31Days.Sum(m => m.EstUsdValue.Value ?? 0));
        Assert.Equal(stats.Est31DaysOutputValue.Value, stats.Models31Days.Sum(m => m.EstOutputUsdValue.Value ?? 0));
        Assert.Equal(stats.EstTodayValue.Value, stats.ModelsToday.Sum(m => m.EstUsdValue.Value ?? 0));
        Assert.Equal(stats.EstTodayOutputValue.Value, stats.ModelsToday.Sum(m => m.EstOutputUsdValue.Value ?? 0));
    }

    [Fact]
    public void WithNothingPricedTheTotalReadsUnknownNeverZero()
    {
        var stats = State("typical").Stats with
        {
            EstTodayValue = new(null, UsageValueStatus.Unavailable),
            Est31DaysValue = new(null, UsageValueStatus.Unavailable),
            EstTodayOutputValue = new(null, UsageValueStatus.Unavailable),
            Est31DaysOutputValue = new(null, UsageValueStatus.Unavailable),
        };

        foreach (var view in new[] { Output, Overall })
        {
            var total = PanelLocalFaces.Breakdown(stats, view).Total;

            Assert.Equal("unknown", total.Today.Value);
            Assert.Equal("unknown", total.Window.Value);
            Assert.False(total.Today.ValueKnown);
            Assert.False(total.Window.ValueKnown);
        }
    }

    // ── what each face holds ────────────────────────────────────────────────────────

    [Fact]
    public void TheKindTableIsOverallsAndHasNeitherATotalNorAValueRow()
    {
        var state = State("typical");

        Assert.Null(PanelLocalFaces.Breakdown(state.Stats, Output).KindTable);

        var kinds = PanelLocalFaces.Breakdown(state.Stats, Overall).KindTable;
        Assert.NotNull(kinds);
        Assert.Equal(["Kind", "Today", "Share", "31 days", "Share"], kinds.Headers);
        Assert.Equal(["output", "input", "cache write", "cache read"], kinds.Rows.Select(r => r.Label));
        Assert.All(kinds.Rows, r => Assert.Equal(4, r.Cells.Count));
    }

    [Fact]
    public void TheBreakdownTableListsEveryModelInTheStore()
    {
        var state = State("typical-models");

        var face = PanelLocalFaces.Breakdown(state.Stats, Output);

        Assert.Equal(7, face.Table.Rows.Count);
        Assert.Equal(["Model", "Tokens", "Est. value", "Tokens", "Est. value"], face.Table.Headers);
        Assert.Equal("by model · output tokens", face.Subtitle);
        Assert.Equal("by model · all tokens", PanelLocalFaces.Breakdown(state.Stats, Overall).Subtitle);
    }

    // ── the bar's shade ─────────────────────────────────────────────────────────────

    /// <summary>
    /// Ten recorded days. In Output the heaviest is the last and the fourth recorded one is a
    /// recorded day with no usage; in Overall the heaviest is the first, so the two measures
    /// shade different bars and a test of one cannot pass for the other.
    /// </summary>
    private static PanelStatistics ShadedStats()
    {
        var series = State("typical").Stats.DailySeries;
        var k = 0;
        return State("typical").Stats with
        {
            DailySeries =
            [
                .. series.Select(d =>
                {
                    if (d.PreInstall)
                    {
                        return d;
                    }

                    var day = k++;
                    return day == 3
                        ? d with { OutputTokens = 0, BilledTokens = 0 }
                        : d with { OutputTokens = (day + 1) * 1000, BilledTokens = (10 - day) * 1000 };
                }),
            ],
        };
    }

    private static IReadOnlyList<PanelGraphColumnView> Columns(PanelViewChoice view)
    {
        var state = State("typical");
        return PanelLocalFaces.Charts(ShadedStats(), state.Snapshot, SampleStates.Zone, view).Chart.Columns;
    }

    [Fact]
    public void InOutputAShadeIsTheSquareRootOfTheDayOverTheBusiestDay()
    {
        var recorded = Columns(Output).Where(c => c.Recorded).ToList();

        Assert.Equal(10, recorded.Count);
        Assert.Equal(1.0, recorded[9].Shade);
        Assert.Equal(Math.Sqrt(0.1), recorded[0].Shade, 10);
        Assert.Equal(Math.Sqrt(0.5), recorded[4].Shade, 10);
        Assert.All(recorded.Where(c => c.HasBar), c => Assert.Equal(Math.Sqrt(c.Height), c.Shade, 10));
    }

    [Fact]
    public void InOverallTheShadeFollowsTheBilledTokensInstead()
    {
        var recorded = Columns(Overall).Where(c => c.Recorded).ToList();

        Assert.Equal(1.0, recorded[0].Shade);
        Assert.Equal(Math.Sqrt(0.1), recorded[9].Shade, 10);
        Assert.Equal(Math.Sqrt(0.6), recorded[4].Shade, 10);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ADayBeforeInstallAndARecordedDayWithNoUsageHaveNoShade(bool overall)
    {
        var columns = Columns(ViewFor(overall));

        Assert.All(columns.Where(c => !c.Recorded), c => Assert.Equal(0, c.Shade));
        Assert.All(columns.Where(c => !c.Recorded), c => Assert.False(c.HasBar));

        var idle = columns.Where(c => c.Recorded).ElementAt(3);
        Assert.False(idle.HasBar);
        Assert.Equal(0, idle.Shade);
    }

    [Fact]
    public void EveryShadedBarKeepsItsHoverCard()
    {
        var columns = Columns(Output);

        Assert.All(columns.Where(c => c.Shade > 0), c => Assert.NotEmpty(c.CardFigure));
    }

    private sealed class DoughnutComparer : IEqualityComparer<PanelModelDoughnutView>
    {
        public bool Equals(PanelModelDoughnutView? x, PanelModelDoughnutView? y) =>
            x is not null && y is not null
            && x.Total == y.Total && x.Unit == y.Unit && x.Caption == y.Caption
            && x.Sections.SequenceEqual(y.Sections);

        public int GetHashCode(PanelModelDoughnutView obj) => obj.Total.GetHashCode();
    }
}
