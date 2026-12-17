using OView.Core.Models;
using OView.Presentation.Panel;
using OView.Presentation.Samples;
using OView.Presentation.Text;

namespace OView.Presentation.Tests;

/// <summary>
/// The local block's figures and footer, as the charts face and the breakdown face state them.
/// Each test pins one of the four decisions the Output | Overall switch turns on, which total,
/// which estimate, which chart series and which wording, so a head that picked its own would
/// have nothing here to agree with.
/// </summary>
public class PanelLocalTotalsTests
{
    private static readonly PanelViewChoice Output = default;
    private static readonly PanelViewChoice Overall = new(PanelMeasure.Overall);

    private static SampleState State(string name) => SampleStates.All.Single(s => s.Name == name);

    private static PanelChartsFaceView Charts(string name, PanelViewChoice view) =>
        Charts(State(name).Stats, State(name).Snapshot, view);

    private static PanelChartsFaceView Charts(PanelStatistics stats, UsageSnapshot snapshot, PanelViewChoice view) =>
        PanelLocalFaces.Charts(stats, snapshot, SampleStates.Zone, view);

    private static PanelBreakdownFaceView Breakdown(string name, PanelViewChoice view) =>
        PanelLocalFaces.Breakdown(State(name).Stats, view);

    private static EstimatedUsd Priced(decimal? usd) =>
        new(usd, usd is null ? UsageValueStatus.Unavailable : UsageValueStatus.Estimated);

    // ── which total ─────────────────────────────────────────────────────────────────

    [Fact]
    public void OutputCountsOutputTokensAlone()
    {
        var charts = Charts("typical", Output);
        var breakdown = Breakdown("typical", Output);

        Assert.Equal("last 31 days · 6.8M output", charts.Subtitle);
        Assert.Equal("output", charts.Window.Unit);
        Assert.Equal(["128.6K", "6.8M"], [breakdown.Total.Today.Tokens, breakdown.Total.Window.Tokens]);
        Assert.Equal(["128.6K", "6.8M"], [charts.Today.Total, charts.Window.Total]);
        Assert.Null(breakdown.KindTable);
    }

    [Fact]
    public void OverallCountsEverythingBilledWithAShareForEachWindow()
    {
        var charts = Charts("typical", Overall);
        var kinds = Breakdown("typical", Overall).KindTable!;

        Assert.Equal("last 31 days · 684.6M tokens", charts.Subtitle);
        Assert.Equal("tokens", charts.Window.Unit);
        Assert.Equal(["Kind", "Today", "Share", "31 days", "Share"], kinds.Headers);
        Assert.Equal(["output", "input", "cache write", "cache read"], kinds.Rows.Select(r => r.Label));

        var output = kinds.Rows[0];
        Assert.Equal(TokenKind.Output, output.Kind);
        Assert.Equal(4, output.Cells.Count);
        Assert.Equal("128.6K", output.Cells[0]);
        Assert.Equal("6.8M", output.Cells[2]);
    }

    [Fact]
    public void TheOverallTotalRowIsOneHundredPercentOfEachWindow()
    {
        var breakdown = Breakdown("typical", Overall);

        // The Total row is the whole of each window, so it is the rings' centres and the kinds
        // above it are shares of it.
        Assert.Equal(["12.7M", "684.6M"], [breakdown.Total.Today.Tokens, breakdown.Total.Window.Tokens]);
        Assert.Equal(
            [Charts("typical", Overall).Today.Total, Charts("typical", Overall).Window.Total],
            [breakdown.Total.Today.Tokens, breakdown.Total.Window.Tokens]);
        Assert.DoesNotContain(breakdown.KindTable!.Rows, r => r.Label == breakdown.Total.Label);
    }

    // ── which estimate ──────────────────────────────────────────────────────────────

    [Fact]
    public void OutputPricesTheOutputAloneAndOverallPricesEverything()
    {
        var stats = State("typical").Stats;

        var output = Breakdown("typical", Output).Total;
        var overall = Breakdown("typical", Overall).Total;

        Assert.Equal(["$3.22", "$169.28"], [output.Today.Value, output.Window.Value]);
        Assert.Equal(["$9.36", "$492.52"], [overall.Today.Value, overall.Window.Value]);
        Assert.Equal(UsageFormatter.Usd(stats.EstTodayOutputValue.Value), output.Today.Value);
        Assert.Equal(UsageFormatter.Usd(stats.EstTodayValue.Value), overall.Today.Value);
    }

    [Fact]
    public void TheOverallValueIsOnePillAcrossEachPairOfColumns()
    {
        // No pill is left: the estimate stands once for each window in the Total row, and the
        // kind table under it has four figures to a row and no value row to span them.
        var breakdown = Breakdown("typical", Overall);

        Assert.True(breakdown.Total.Today.ValueKnown);
        Assert.True(breakdown.Total.Window.ValueKnown);
        Assert.All(breakdown.KindTable!.Rows, r => Assert.Equal(4, r.Cells.Count));
        Assert.DoesNotContain(breakdown.KindTable.Rows, r => r.Label.StartsWith("Est.", StringComparison.Ordinal));
    }

    [Fact]
    public void AnUnpricedFigureReadsUnknownAndNeverZero()
    {
        var stats = State("typical").Stats with
        {
            EstTodayOutputValue = Priced(null),
            Est31DaysOutputValue = Priced(null),
            EstTodayValue = Priced(null),
            Est31DaysValue = Priced(null),
        };

        foreach (var view in new[] { Output, Overall })
        {
            var total = PanelLocalFaces.Breakdown(stats, view).Total;

            Assert.Equal(["unknown", "unknown"], [total.Today.Value, total.Window.Value]);
        }
    }

    // ── which wording ───────────────────────────────────────────────────────────────

    [Fact]
    public void ValueReadsEstValueWhileOnPlanInBothViews()
    {
        Assert.Equal("Est. value", ValueHeading("typical", Output));
        Assert.Equal("Est. value", ValueHeading("typical", Overall));
    }

    [Fact]
    public void ValueReadsEstSpendWhileOffPlanInBothViews()
    {
        // F19: the relabel the tiles make while the window is off-plan follows the figure
        // into the table, or the same money would be a value in one place and spend in another.
        // Only today is off-plan, so only today's heading changes.
        Assert.Equal("Est. spend", ValueHeading("offplan-on", Output));
        Assert.Equal("Est. spend", ValueHeading("offplan-on", Overall));
        Assert.Equal("Est. value", Breakdown("offplan-on", Overall).Table.Headers[4]);
    }

    private static string ValueHeading(string state, PanelViewChoice view) =>
        Breakdown(state, view).Table.Headers[2];

    [Fact]
    public void TheSwitchLabelsAreOutputAndOverall()
    {
        Assert.Equal("Output", TokenText.MeasureLabel(PanelMeasure.Output));
        Assert.Equal("Overall", TokenText.MeasureLabel(PanelMeasure.Overall));
    }

    // ── which chart series ──────────────────────────────────────────────────────────

    private static PanelStatistics TwoDays() => State("typical").Stats with
    {
        DailySeries =
        [
            new DayUsage(new DateOnly(2026, 7, 27), 10, PreInstall: false, BilledTokens: 100),
            new DayUsage(new DateOnly(2026, 7, 28), 40, PreInstall: false, BilledTokens: 50),
        ],
    };

    [Fact]
    public void TheChartBarsFollowTheMeasure()
    {
        var snapshot = State("typical").Snapshot;

        var output = Charts(TwoDays(), snapshot, Output).Chart.Columns;
        var overall = Charts(TwoDays(), snapshot, Overall).Chart.Columns;

        Assert.Equal([0.25, 1.0], output.Select(c => c.Height));
        Assert.Equal([1.0, 0.5], overall.Select(c => c.Height));
    }

    [Fact]
    public void TheHoverFigureCountsWhatTheBarCounts()
    {
        var snapshot = State("typical").Snapshot;

        Assert.Equal("10 tokens", Charts(TwoDays(), snapshot, Output).Chart.Columns[0].CardFigure);
        Assert.Equal("100 tokens", Charts(TwoDays(), snapshot, Overall).Chart.Columns[0].CardFigure);
    }

    [Fact]
    public void DaysBeforeInstallDrawNoBarInEitherView()
    {
        foreach (var view in new[] { Output, Overall })
        {
            var columns = Charts("typical", view).Chart.Columns;

            Assert.Equal(21, columns.Count(c => !c.Recorded));
            Assert.All(columns.Where(c => !c.Recorded), c => Assert.False(c.HasBar));
        }
    }

    [Fact]
    public void WeekMarksStandOnEveryMondayWithTheDateOfItsColumn()
    {
        var s = State("typical");
        var graph = PanelSections.Graph(s.Stats, s.Snapshot, SampleStates.Zone);
        var chart = Charts("typical", Output).Chart;

        var mondays = s.Stats.DailySeries
            .Select((d, i) => (d, i)).Where(t => t.d.Date.DayOfWeek == DayOfWeek.Monday).Select(t => t.i);

        Assert.NotEmpty(chart.WeekMarks);
        Assert.Equal(mondays, chart.WeekMarks.Select(m => m.Column));
        Assert.All(chart.WeekMarks, m => Assert.Equal(graph.Columns[m.Column].DateLabel, m.DateLabel));
        Assert.Equal("today", chart.TodayLabel);
    }

    [Fact]
    public void WeekMarksStayOnMondaysWhenThePlansWeeklyResetIsNotOne()
    {
        // The sample's reset is a Tuesday morning: the graph draws its lines there, this
        // chart still draws calendar weeks.
        var s = State("typical");
        Assert.NotEqual(DayOfWeek.Monday, s.Snapshot.WeeklyResetAtUtcValue.Value!.Value.DayOfWeek);
        Assert.NotEmpty(PanelSections.Graph(s.Stats, s.Snapshot, SampleStates.Zone).Boundaries);

        var chart = Charts("typical", Output).Chart;

        Assert.All(chart.WeekMarks, m =>
            Assert.Equal(DayOfWeek.Monday, s.Stats.DailySeries[m.Column].Date.DayOfWeek));
        Assert.Equal(
            s.Stats.DailySeries.Count(d => d.Date.DayOfWeek == DayOfWeek.Monday), chart.WeekMarks.Count);
    }

    [Fact]
    public void TheNoDataStatesReadZeroAndUnknownInTheOutputRows()
    {
        Assert.Equal(["$0.00", "$0.00"], OutputValue("no-local-transcripts"));
        Assert.Equal(["unknown", "unknown"], OutputValue("no-data"));
    }

    private static string[] OutputValue(string state)
    {
        var total = Breakdown(state, Output).Total;
        return [total.Today.Value, total.Window.Value];
    }

    [Fact]
    public void TheChartKeepsItsWeekLinesWhateverTheMeasure()
    {
        Assert.Equal(
            Charts("typical", Output).Chart.WeekMarks,
            Charts("typical", Overall).Chart.WeekMarks);
    }

    [Fact]
    public void TheOutputViewOfTheChartIsTheGraphThePanelAlreadyDraws()
    {
        var s = State("typical");

        Assert.Equal(
            PanelSections.Graph(s.Stats, s.Snapshot, SampleStates.Zone).Columns,
            Charts("typical", Output).Chart.Columns);
    }

    // ── caveats ─────────────────────────────────────────────────────────────────────

    [Fact]
    public void ThePartialHistoryCaveatIsTheWindowsAndIsTheSameInBothViews()
    {
        Assert.Equal("10 of 31 days recorded", Charts("typical", Output).WindowCaveat);
        Assert.Equal("10 of 31 days recorded", Charts("typical", Overall).WindowCaveat);
    }

    // ── the footer ──────────────────────────────────────────────────────────────────

    [Fact]
    public void TheFooterNamesTheSurfacesTheScanFound()
    {
        Assert.Equal(
            "Claude Code transcripts only; chat, cloud and Cowork sessions not counted.",
            PanelSections.LocalFooter(State("cli-only").Scope, Output).Caveat);

        Assert.Equal(
            "Claude Code and Cowork transcripts only; chat and cloud sessions not counted.",
            PanelSections.LocalFooter(State("typical").Scope, Output).Caveat);
    }

    [Fact]
    public void TheFooterClaimsNothingAboutSourcesItNeverFound()
    {
        Assert.Equal(
            "Chat and cloud sessions not counted.",
            PanelSections.LocalFooter(State("no-local-transcripts").Scope, Output).Caveat);
        Assert.Equal("Chat and cloud sessions not counted.", PanelSections.LocalFooter(null, Output).Caveat);
    }

    [Fact]
    public void TheSwitchMarksTheCurrentMeasureAndGivesBackTheRestOfTheView()
    {
        var current = new PanelViewChoice(PanelMeasure.Output, PanelFace.Breakdown, BannerHidden: true);

        var options = PanelSections.LocalFooter(null, current).Options;

        Assert.Equal(["Output", "Overall"], options.Select(o => o.Label));
        Assert.Equal([true, false], options.Select(o => o.Selected));
        Assert.Equal(
            new PanelViewChoice(PanelMeasure.Overall, PanelFace.Breakdown, BannerHidden: true),
            options[1].Choice);
    }

    [Fact]
    public void AFreshInstallOpensOnOutputTotalsWithTheBannerShown()
    {
        var fresh = default(PanelViewChoice);

        Assert.Equal(PanelMeasure.Output, fresh.Measure);
        Assert.Equal(PanelFace.Charts, fresh.Face);
        Assert.False(fresh.BannerHidden);
    }
}
