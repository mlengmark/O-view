using System.Reflection;

using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using OView.App.Rendering;
using OView.Core.Models;
using OView.Linux.Panel;
using OView.Presentation.Panel;
using OView.Presentation.Samples;
using OView.Presentation.Text;

namespace OView.Linux.Tests;

/// <summary>
/// The "On this machine" block as this head lays it out: that every measurement is the shared one,
/// that every word and figure is the one Presentation built, and that nothing crosses the panel's
/// edge or is trimmed at either density.
///
/// <para>The trees are real and laid out with a real font, for the reason
/// <see cref="PanelShortScreenTests"/> gives, and by hand, as the verification renders are.</para>
/// </summary>
public class PanelLocalBlockTests
{
    private const string Typical = "typical";

    private const string Breakdown = "typical-models-overall";

    private const string OffPlan = "offplan-on";

    private const string NoTranscripts = "no-local-transcripts";

    public static TheoryData<string> EveryState()
    {
        var data = new TheoryData<string>();
        foreach (var state in SampleStates.All)
        {
            data.Add(state.Name);
        }

        return data;
    }

    public static TheoryData<string, bool, bool> EveryStateThemeAndDensity()
    {
        var data = new TheoryData<string, bool, bool>();
        foreach (var state in SampleStates.All)
        {
            foreach (var light in new[] { false, true })
            {
                data.Add(state.Name, light, false);
                data.Add(state.Name, light, true);
            }
        }

        return data;
    }

    // ── the block ───────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheTitleAndTheLineUnderItAreTheSharedOnes(bool light)
    {
        var panel = Laid(Typical, light);
        var totals = Charts(Typical);
        var title = Words(panel, totals.Title.ToUpperInvariant());
        var subtitle = Words(panel, totals.Subtitle);

        Assert.Equal(PanelMetrics.BlockTitleFontSize, title.FontSize);
        Assert.Equal(FontWeight.SemiBold, title.FontWeight);
        Assert.Equal(Hex("TextSecondary", light), Colour(title.Foreground));
        Assert.Equal(PanelMetrics.BlockTitleFontSize * PanelMetrics.LetterSpacingEm, title.LetterSpacing, 6);
        Assert.Equal(totals.Title, AutomationProperties.GetName(title));

        Assert.Equal(PanelMetrics.BlockSubtitleFontSize, subtitle.FontSize);
        Assert.Equal(Hex("TextMuted", light), Colour(subtitle.Foreground));
    }

    /// <summary>
    /// The charts face's parts in the design's order, each at its gap, at both densities: the
    /// doughnuts, the legend, the dividing line, the chart, and the caveat under it.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ThePartsStandInOrderAtTheDensitysGaps(bool compact)
    {
        var density = compact ? PanelDensity.Compact : PanelDensity.Normal;
        var scale = density.SpacingScale;
        var panel = Laid(Typical, false, density);
        var view = Charts(Typical);
        var block = BlockOf(panel);
        var parts = block.Children;

        Assert.Equal(7, parts.Count);

        var words = Assert.IsType<StackPanel>(Words(panel, view.Title.ToUpperInvariant()).GetVisualParent());
        Assert.Same(words, Assert.IsType<Grid>(parts[0]).Children[0]);
        Assert.Same(Words(panel, view.Title.ToUpperInvariant()), words.Children[0]);
        Assert.Same(Words(panel, view.Subtitle), words.Children[1]);
        Assert.Equal(2, parts[1].GetVisualDescendants().OfType<Canvas>().Count());
        Assert.Equal(view.Legend.Select(e => e.Name), parts[2].GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        Assert.Same(PanelGraphLayoutTests.ChartOf(panel), parts[4]);
        Assert.Same(Words(block, view.WindowCaveat), parts[5]);
        Assert.Same(Words(block, Footer(Typical).Caveat).GetVisualParent(), parts[6]);

        Assert.Equal(10 * scale, parts[1].Margin.Top, 6);
        Assert.Equal(PanelMetrics.LegendGapAboveDip * scale, parts[2].Margin.Top, 6);
        Assert.Equal(PanelMetrics.GraphicsDividerGapAboveDip * scale, parts[3].Margin.Top, 6);
        Assert.Equal(PanelMetrics.GraphicsDividerGapBelowDip * scale, parts[3].Margin.Bottom, 6);
        Assert.Equal(8 * scale, parts[6].Margin.Top, 6);

        var line = Assert.IsType<Border>(parts[3]);
        Assert.Equal(1, line.Bounds.Height);
        Assert.Equal(block.Bounds.Width, line.Bounds.Width);
        Assert.Equal(PanelMetrics.SoftLineOpacity, line.Opacity);
    }

    /// <summary>
    /// The breakdown face is tables only, the kinds under the models in Overall and not there in
    /// Output: no doughnut, no legend and no chart.
    /// </summary>
    [Theory]
    [InlineData("typical-models", 1)]
    [InlineData(Breakdown, 2)]
    public void TheBreakdownFaceIsTablesAlone(string state, int tables)
    {
        var panel = Laid(state, false);
        var parts = BlockOf(panel).Children;

        Assert.Equal(4, parts.Count);
        var stack = Assert.IsType<StackPanel>(parts[1]);
        Assert.Equal(10, stack.Margin.Top);
        Assert.Equal(tables, stack.Children.Count);
        Assert.All(stack.Children, t => Assert.IsType<Grid>(t));
        Assert.Equal(tables, Tables(panel).Count);
        Assert.Equal(tables - 1, stack.Children.Count(t => t.Margin.Top == 10));
        Assert.Same(Words(BlockOf(panel), BreakdownOf(state).WindowCaveat), parts[2]);

        Assert.Empty(parts[1].GetVisualDescendants().OfType<Canvas>());
        Assert.DoesNotContain(panel.GetVisualDescendants(), v => v.GetType().Name is "ChartSurface" or "PanelLegend");
    }

    /// <summary>Each line of the legend is centred by itself, so a short last line does not hang at the left.</summary>
    [Theory]
    [InlineData(Typical)]
    [InlineData("longest-figures")]
    public void EveryLineOfTheLegendIsCentred(string state)
    {
        var legend = Assert.IsAssignableFrom<Avalonia.Controls.Panel>(BlockOf(Laid(state, false)).Children[2]);
        var lines = legend.Children.GroupBy(e => e.Bounds.Y).ToList();

        Assert.True(lines.Count > 1, "the legend is on one line, so this proves nothing");
        foreach (var line in lines)
        {
            Assert.Equal(legend.Bounds.Width / 2, (line.First().Bounds.X + line.Last().Bounds.Right) / 2, 1.0);
            foreach (var (entry, next) in line.Zip(line.Skip(1)))
            {
                Assert.Equal(PanelMetrics.LegendEntryGapDip, next.Bounds.X - entry.Bounds.Right, 1.0);
            }
        }
    }

    /// <summary>
    /// Space below the plan block's line and above this block's title: the panel's spacing and the
    /// block's own margin together make up one block padding, at both densities, within the pixel
    /// layout rounding leaves.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheLineBetweenTheBlocksHasTheBlocksPaddingBelowIt(bool compact)
    {
        var density = compact ? PanelDensity.Compact : PanelDensity.Normal;
        var panel = Laid(Typical, false, density);
        var block = BlockOf(panel);
        var root = Assert.IsType<StackPanel>(block.GetVisualParent());
        var above = root.Children[root.Children.IndexOf(block) - 1];

        Assert.Equal(
            PanelMetrics.BlockPaddingYDip * density.SpacingScale,
            block.Bounds.Y + block.Margin.Top - above.Bounds.Bottom,
            1.0);
        Assert.Equal(PanelMetrics.BlockPaddingYDip * density.SpacingScale, block.Margin.Bottom, 6);
    }

    // ── the table ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// The data columns keep the widths the figures were measured against and the label column has
    /// what they leave, whichever width the density gives the panel's column.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheDataColumnsAreTheSharedWidthsAndTheLabelColumnTakesTheRest(bool compact)
    {
        var density = compact ? PanelDensity.Compact : PanelDensity.Normal;
        var panel = Laid(Breakdown, false, density);
        var table = KindTable(panel);

        Assert.Equal(panel.Bounds.Width - 2 * (panel.BorderThickness.Left + panel.Padding.Left), table.Bounds.Width);
        Assert.Equal(5, table.ColumnDefinitions.Count);
        Assert.All(table.ColumnDefinitions.Skip(1), c => Assert.Equal(PanelMetrics.OverallColumnDip, c.ActualWidth));
        Assert.Equal(table.Bounds.Width - 4 * PanelMetrics.OverallColumnDip, table.ColumnDefinitions[0].ActualWidth);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheHeadingsAreLetterSpacedCaptionsCentredInTheirColumns(bool light)
    {
        var table = KindTable(Laid(Breakdown, light));
        var headers = BreakdownOf(Breakdown).KindTable!.Headers;

        for (var column = 1; column <= 4; column++)
        {
            var heading = Cell(table, 0, column);

            Assert.Equal(headers[column].ToUpperInvariant(), heading.Text);
            Assert.Equal(headers[column], AutomationProperties.GetName(heading));
            Assert.Equal(PanelMetrics.TableHeaderFontSize, heading.FontSize);
            Assert.Equal(PanelMetrics.TableHeaderFontSize * PanelMetrics.LetterSpacingEm, heading.LetterSpacing, 6);
            Assert.Equal(Hex("TextMuted", light), Colour(heading.Foreground));
            Assert.Equal(CentreOf(table, column), heading.Bounds.Center.X, 0.51);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFiguresAreCentredSemiboldAndTabular(bool light)
    {
        var table = KindTable(Laid(Breakdown, light));
        var rows = BreakdownOf(Breakdown).KindTable!.Rows;

        for (var row = 1; row <= rows.Count; row++)
        {
            foreach (var column in new[] { 1, 3 })
            {
                var figure = Cell(table, row, column);

                Assert.Equal(PanelMetrics.TableFigureFontSize, figure.FontSize);
                Assert.Equal(FontWeight.SemiBold, figure.FontWeight);
                Assert.Equal(Hex("TextPrimary", light), Colour(figure.Foreground));
                Assert.Equal("tnum", Assert.Single(figure.FontFeatures!).Tag);
                Assert.Equal(CentreOf(table, column), figure.Bounds.Center.X, 0.51);
            }

            var label = Words(table, rows[row - 1].Label);
            Assert.Equal(PanelMetrics.TableLabelFontSize, label.FontSize);
            Assert.Equal(Hex("TextSecondary", light), Colour(label.Foreground));
        }
    }

    /// <summary>A soft line above every row, across the table, and a softer one at the left of every data column.</summary>
    [Fact]
    public void EveryRowHasASoftLineAndEveryDataColumnASofterOne()
    {
        var table = KindTable(Laid(Breakdown, false));
        var lines = table.Children.OfType<Border>().ToList();

        var rows = lines.Where(l => l.Opacity == PanelMetrics.SoftLineOpacity).ToList();
        Assert.Equal([1, 2, 3, 4], rows.Select(Grid.GetRow));
        Assert.All(rows, line =>
        {
            Assert.Equal(1, line.Bounds.Height);
            Assert.Equal(table.Bounds.Width, line.Bounds.Width);
        });

        var columns = lines.Where(l => l.Opacity == PanelMetrics.ColumnLineOpacity).ToList();
        Assert.Equal([1, 2, 3, 4], columns.Select(Grid.GetColumn));
        Assert.All(columns, line =>
        {
            Assert.Equal(1, line.Bounds.Width);
            Assert.Equal(table.Bounds.Height, line.Bounds.Height);
        });

        Assert.Equal(lines.Count, rows.Count + columns.Count);
    }

    /// <summary>Tightens the rows and leaves the type alone, so a short display loses space and not legibility.</summary>
    [Fact]
    public void TheCompactDensityTightensTheRowsAndLeavesTheType()
    {
        var normal = Cell(KindTable(Laid(Breakdown, false)), 1, 1);
        var compact = Cell(KindTable(Laid(Breakdown, false, PanelDensity.Compact)), 1, 1);

        Assert.True(compact.Margin.Top < normal.Margin.Top);
        Assert.True(compact.Margin.Bottom < normal.Margin.Bottom);
        Assert.Equal(normal.FontSize, compact.FontSize);
    }

    // ── the words ───────────────────────────────────────────────────────────────────

    /// <summary>
    /// Every word and figure of the closing row and the kind table is the view model's, cell for
    /// cell, with every state turned to the breakdown face in both measures.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryState))]
    public void TheTableShowsExactlyWhatPresentationBuilt(string state)
    {
        foreach (var measure in new[] { PanelMeasure.Output, PanelMeasure.Overall })
        {
            var choice = new PanelViewChoice(measure, PanelFace.Breakdown);
            var panel = Laid(state, false, view: choice);
            var view = PanelLocalFaces.Breakdown(State(state).Stats, choice);

            var models = Tables(panel)[0];
            var last = models.RowDefinitions.Count - 1;
            Assert.Equal(
                [view.Total.Label, view.Total.Today.Tokens, view.Total.Today.Value, view.Total.Window.Tokens, view.Total.Window.Value],
                Enumerable.Range(0, 5).Select(c => Cell(models, last, c).Text));

            if (view.KindTable is not { } kinds)
            {
                Assert.Single(Tables(panel));
                continue;
            }

            var table = KindTable(panel);
            Assert.Equal(kinds.Headers.Select(h => h.ToUpperInvariant()), Enumerable.Range(0, 5).Select(c => Cell(table, 0, c).Text));
            Assert.Equal(kinds.Rows.Count + 1, table.RowDefinitions.Count);

            for (var row = 0; row < kinds.Rows.Count; row++)
            {
                Assert.Equal(kinds.Rows[row].Label, Words(table, kinds.Rows[row].Label).Text);
                Assert.Equal(kinds.Rows[row].Cells, Enumerable.Range(1, 4).Select(c => Cell(table, row + 1, c).Text));
            }
        }
    }

    /// <summary>Off-plan, the value column for today says spend, and the 31-day one, which is not all off-plan, says value.</summary>
    [Fact]
    public void WhileOffPlanTodaysValueColumnSaysSpend() => AssertTodaysValuesSaySpend(PanelMeasure.Output);

    /// <summary>In Overall too, and the estimates stand in the Total row: no pill is left to say it in.</summary>
    [Fact]
    public void WhileOffPlanTheOverallTotalRowSaysSpendWithNoPill()
    {
        var table = AssertTodaysValuesSaySpend(PanelMeasure.Overall);

        Assert.DoesNotContain(table.Children.OfType<Border>(), b => b.Child is not null);
    }

    private static Grid AssertTodaysValuesSaySpend(PanelMeasure measure)
    {
        var choice = new PanelViewChoice(measure, PanelFace.Breakdown);
        var table = Tables(Laid(OffPlan, false, view: choice))[0];
        var total = PanelLocalFaces.Breakdown(State(OffPlan).Stats, choice).Total;
        var last = table.RowDefinitions.Count - 1;

        Assert.Equal(TokenText.ModelTodayValueHeader(true).ToUpperInvariant(), Cell(table, 1, 2).Text);
        Assert.Equal(TokenText.ModelValueHeader.ToUpperInvariant(), Cell(table, 1, 4).Text);
        Assert.Equal(total.Today.Value, Cell(table, last, 2).Text);
        Assert.Equal(total.Window.Value, Cell(table, last, 4).Text);
        return table;
    }

    /// <summary>
    /// What qualifies the 31-day figures is said once, under the chart or the tables and flush right.
    /// Only the off-plan row's own caveat may repeat the words: that one qualifies a different figure.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryState))]
    public void TheCoverageCaveatIsSaidOnceBesideTheFiguresItQualifies(string state)
    {
        var panel = Laid(state, false);
        var block = BlockOf(panel);
        var caveat = CaveatOf(state);
        var texts = block.GetVisualDescendants().OfType<TextBlock>();
        var face = State(state).View.Face == PanelFace.Breakdown
            ? Tables(panel)[0].GetVisualParent<StackPanel>()!
            : PanelGraphLayoutTests.ChartOf(panel);
        var under = block.Children.IndexOf(face) + 1;

        if (caveat.Length == 0)
        {
            Assert.Equal(under + (HasNote(state) ? 1 : 0), block.Children.Count - 1);
            return;
        }

        var line = Assert.Single(texts, t => t.Text == caveat);
        Assert.Equal(TextAlignment.Right, line.TextAlignment);
        Assert.Equal(PanelMetrics.OffPlanCaveatFontSize, line.FontSize);
        Assert.Equal(Hex("WarnText", false), Colour(line.Foreground));
        Assert.Equal(under, block.Children.IndexOf(line));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheFooterIsTheOneCaveatInTheFooterSize(bool light)
    {
        var footer = Words(Laid(Typical, light), Footer(Typical).Caveat);

        Assert.Equal(PanelMetrics.FooterFontSize, footer.FontSize);
        Assert.Equal(VerticalAlignment.Center, footer.VerticalAlignment);
        Assert.Equal(Hex("TextMuted", light), Colour(footer.Foreground));
    }

    /// <summary>The note that explains a zero stands with the figures it is about, above the footer.</summary>
    [Fact]
    public void TheNoteExplainingAZeroStandsAboveTheFooter()
    {
        var panel = Laid(NoTranscripts, false);
        var block = BlockOf(panel);
        var state = SampleStates.All.Single(s => s.Name == NoTranscripts);
        var note = Assert.IsType<string>(PanelSections.ScopeNote(state.Stats, state.Snapshot, state.Scope!));
        var line = Words(panel, note);

        Assert.Equal(block.Children.Count - 2, block.Children.IndexOf(line));
        Assert.Same(Words(panel, Footer(NoTranscripts).Caveat).GetVisualParent(), block.Children[^1]);
    }

    /// <summary>The figures follow the stored measure: an Overall view turned to its tables has the kind rows, and an Output one has none.</summary>
    [Fact]
    public void AnOverallStateShowsTheOverallTable()
    {
        var state = SampleStates.All.First(s => s.View.Measure == PanelMeasure.Overall);
        var turned = state.View with { Face = PanelFace.Breakdown };
        var view = PanelLocalFaces.Breakdown(state.Stats, turned);

        Assert.Equal(Charts(state.Name).Subtitle, Words(Laid(state.Name, false), Charts(state.Name).Subtitle).Text);

        var panel = Laid(state.Name, false, view: turned);
        Assert.Equal(view.Subtitle, Words(panel, view.Subtitle).Text);
        Assert.Equal(5, KindTable(panel).ColumnDefinitions.Count);
        Assert.Equal(view.KindTable!.Rows.Count + 1, KindTable(panel).RowDefinitions.Count);
        Assert.Single(Tables(Laid(state.Name, false, view: turned with { Measure = PanelMeasure.Output })));
    }

    /// <summary>The tiles, the tokens-used bars and the chart's old heading have all left the panel.</summary>
    [Theory]
    [MemberData(nameof(EveryState))]
    public void TheTilesTheBarsAndTheOldHeadingHaveLeftThePanel(string name)
    {
        var state = SampleStates.All.Single(s => s.Name == name);
        var panel = Laid(name, false);
        var words = panel.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).ToList();

        Assert.DoesNotContain(PanelText.UsageWindowHeading(state.Stats.WindowDays), words);
        Assert.DoesNotContain(TokenText.TokenViewBarsLabel, words);
        Assert.DoesNotContain(TokenText.TokenViewBreakdownLabel, words);
        Assert.DoesNotContain(TokenText.TokenScopeCaveat, words);

        // TileBg now only fills the switch and the flip tag, and neither is a tile.
        var filled = panel.GetVisualDescendants().OfType<Border>().Where(b => IsColour(b.Background, "TileBg"));
        Assert.All(filled, b => Assert.True(
            b.GetVisualDescendants().OfType<RadioButton>().Any()
                || b.GetVisualAncestors().OfType<Button>().Any(),
            "something other than the switch or the flip tag is filled like a tile"));
    }

    // ── the panel's edge ────────────────────────────────────────────────────────────

    /// <summary>
    /// Every state in both themes at both densities, the longest figures among them: nothing in
    /// the block leaves the panel's column, nothing is trimmed, and no figure needs a second line.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryStateThemeAndDensity))]
    public void NothingInTheBlockCrossesThePanelOrIsTrimmed(string state, bool light, bool compact)
    {
        var panel = Laid(state, light, compact ? PanelDensity.Compact : PanelDensity.Normal);
        var inset = panel.BorderThickness.Left + panel.Padding.Left;

        foreach (var mark in BlockOf(panel).GetVisualDescendants().OfType<Control>().Where(c => c.IsVisible))
        {
            var left = mark.TranslatePoint(default, panel)!.Value.X;

            Assert.True(left >= inset - 0.5, $"{mark.GetType().Name} starts at {left:0.#} in {state}");
            Assert.True(
                left + mark.Bounds.Width <= panel.Bounds.Width - inset + 0.5,
                $"{mark.GetType().Name} ends at {left + mark.Bounds.Width:0.#} in {state}");

            // A model's name is the one text allowed to trim; its tooltip has it whole.
            if (mark is TextBlock { Opacity: > 0 } line && mark.GetVisualParent() is not DockPanel)
            {
                Assert.False(line.TextLayout.TextLines.Any(l => l.HasCollapsed), $"[{line.Text}] was trimmed in {state}");
            }
        }

        foreach (var figure in Tables(panel).SelectMany(t => t.Children).OfType<TextBlock>().Where(t => Grid.GetRow(t) > 0 && Grid.GetColumn(t) > 0))
        {
            Assert.True(figure.TextLayout.TextLines.Count == 1, $"[{figure.Text}] took two lines in {state}");
        }
    }

    /// <summary>
    /// The scroll bar narrows the panel's column after the table is built, so the columns have to
    /// fit what is left rather than what was there.
    /// </summary>
    [Fact]
    public void TheTableFitsTheColumnTheScrollBarLeaves()
    {
        var panel = Laid(Breakdown, false, PanelDensity.Compact);
        var open = Tables(panel).Select(t => t.Bounds.Width).ToList();

        panel.ScrollContent(true);
        panel.Height = 400;
        PanelSampleRenderer.LayOut(panel, PanelSampleRenderer.CappedLayoutPasses);

        var narrowed = PanelMetrics.ScrollBarWidthDip + PanelMetrics.ScrollBarGapDip;
        Assert.Equal(open.Select(w => w - narrowed), Tables(panel).Select(t => t.Bounds.Width));
        Assert.Equal(PanelMetrics.ModelColumnDip, Tables(panel)[0].ColumnDefinitions[2].ActualWidth);
        Assert.Equal(PanelMetrics.OverallColumnDip, KindTable(panel).ColumnDefinitions[2].ActualWidth);
    }

    // ── building the panels ─────────────────────────────────────────────────────────

    private static PanelContent Laid(string name, bool light, PanelDensity? density = null, PanelViewChoice? view = null)
    {
        UseRealFonts();

        var state = State(name);
        var panel = new PanelContent(new LinuxPanelTheme(light)) { Density = density ?? PanelDensity.Normal };
        panel.Populate(state.Snapshot, state.Stats, state.Account, state.Plan, state.Scope,
            SampleStates.Now, state.Boost, SampleStates.Zone, state.CachedUsage, view ?? state.View);
        PanelSampleRenderer.LayOut(panel);
        return panel;
    }

    private static SampleState State(string name) => SampleStates.All.Single(s => s.Name == name);

    private static PanelChartsFaceView Charts(string name) =>
        PanelLocalFaces.Charts(State(name).Stats, State(name).Snapshot, SampleStates.Zone, State(name).View);

    private static PanelBreakdownFaceView BreakdownOf(string name) => PanelLocalFaces.Breakdown(State(name).Stats, State(name).View);

    /// <summary>What qualifies the 31-day figures on the face the state shows.</summary>
    private static string CaveatOf(string name) =>
        State(name).View.Face == PanelFace.Breakdown ? BreakdownOf(name).WindowCaveat : Charts(name).WindowCaveat;

    private static PanelLocalFooterView Footer(string name)
    {
        var state = SampleStates.All.Single(s => s.Name == name);
        return PanelSections.LocalFooter(state.Scope, state.View);
    }

    private static bool HasNote(string name)
    {
        var state = SampleStates.All.Single(s => s.Name == name);
        return state.Scope is { } scope && PanelSections.ScopeNote(state.Stats, state.Snapshot, scope) is not null;
    }

    /// <summary>The breakdown face's tables, the models' first: the grids with rows whose data columns have pixel widths beside a star column.</summary>
    private static List<Grid> Tables(Control panel) =>
        panel.GetVisualDescendants().OfType<Grid>()
            .Where(g => g.RowDefinitions.Count > 0 && g.ColumnDefinitions.Count == 5 && g.ColumnDefinitions[1].Width.IsAbsolute)
            .ToList();

    private static Grid KindTable(Control panel)
    {
        var tables = Tables(panel);
        Assert.Equal(2, tables.Count);
        return tables[1];
    }

    /// <summary>The block, found from its flip tag, which both faces have.</summary>
    private static StackPanel BlockOf(Control panel) => Assert.IsType<StackPanel>(
        panel.GetVisualDescendants().OfType<Button>().Single(b => b is not RadioButton).GetVisualParent()!.GetVisualParent());

    private static TextBlock Cell(Grid table, int row, int column) =>
        table.Children.OfType<TextBlock>().Single(t => Grid.GetRow(t) == row && Grid.GetColumn(t) == column);

    private static double CentreOf(Grid table, int column)
    {
        var right = table.Bounds.Width - (table.ColumnDefinitions.Count - 1 - column) * PanelMetrics.OverallColumnDip;
        return right - PanelMetrics.OverallColumnDip / 2;
    }

    private static TextBlock Words(Control root, string text) =>
        root.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == text);

    private static Color Hex(string key, bool light) => Color.Parse(PanelPalette.Get(key, light));

    private static Color Colour(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;

    private static bool IsColour(IBrush? brush, string key) =>
        brush is ISolidColorBrush solid && solid.Color == Hex(key, false);

    /// <summary>The font setup <see cref="PanelShortScreenTests"/> runs once per process, through its own lock.</summary>
    private static void UseRealFonts() =>
        typeof(PanelShortScreenTests)
            .GetMethod("UseRealFonts", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, null);
}
