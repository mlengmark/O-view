using System.Reflection;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using OView.App.Rendering;
using OView.Core.Models;
using OView.Linux.Panel;
using OView.Presentation.Samples;
using Path = Avalonia.Controls.Shapes.Path;

namespace OView.Linux.Tests;

/// <summary>
/// The no-clipping check on this head, the counterpart of the Windows panel's
/// <c>PanelEdgeCheck</c>: every render the verification images are taken from, in both themes,
/// is asked whether anything crosses the panel's edge, whether any line of text trims or is cut
/// to a slot narrower than it, or a table cell wraps, and whether the renders themselves are the ones they claim to be.
///
/// <para>A render that clips looks like a render. An element drawn past the panel's edge, or a
/// figure in a column too narrow for it, is in the laid-out tree whether or not the PNG makes it
/// easy to see, so the question is asked of the tree. Every state is the longest the formatters
/// produce for it; <c>longest-figures</c> and <c>longest-figures-models</c> carry the widest
/// figures and the widest model id.</para>
///
/// <para>One exemption, a kind of text rather than a state: a model's name trims in the model table
/// and in the legend when its id is longer than its slot, and only while the full id is in its
/// hover card, as on Windows.</para>
///
/// <para><b>The hover cards are not in these trees.</b> They are popups, which a tree with no
/// window cannot place, so what is pinned here is the side each opens to and the room that side
/// has; where they land in pixels is measured in a real window, which is a check this project's
/// test run has no desktop for.</para>
/// </summary>
public class PanelClippingTests
{
    /// <summary>How far past an edge or a slot still counts as on it, for layout rounding.</summary>
    private const double ToleranceDip = 0.5;

    /// <summary>
    /// How much shorter than its line a row may be: a compact row is a whole number of pixels, so
    /// a line of 16.7 sits in a row of 16 with its glyphs unclipped. A line cut by its slot is
    /// short by a whole line, which is more than a pixel.
    /// </summary>
    private const double RowRoundingDip = 1;

    private const string Compact = "compact";

    private const string Short = "short";

    private const string ShortCharts = "short-charts";

    private const string Longest = "longest-figures-models";

    private const string LongestCharts = "longest-figures";

    // ── what is checked ─────────────────────────────────────────────────────────────

    /// <summary>Every sample state, then the three renders of a state that only the renderer makes, each in both themes.</summary>
    public static TheoryData<string, bool> EveryRender()
    {
        var data = new TheoryData<string, bool>();
        foreach (var light in new[] { false, true })
        {
            foreach (var name in SampleStates.All.Select(s => s.Name).Append(Compact).Append(Short).Append(ShortCharts))
            {
                data.Add(name, light);
            }
        }

        return data;
    }

    /// <summary>Every state on the charts face that has sections to point at.</summary>
    public static TheoryData<string, bool> EveryRingRender()
    {
        var data = new TheoryData<string, bool>();
        foreach (var light in new[] { false, true })
        {
            foreach (var state in SampleStates.All.Where(s => s.View.Face == PanelFace.Charts && s.Stats.ModelsToday.Count > 0))
            {
                data.Add(state.Name, light);
            }
        }

        return data;
    }

    /// <summary>Nothing drawn crosses the panel's sides, or its top and foot where the panel is not scrolling.</summary>
    [Theory]
    [MemberData(nameof(EveryRender))]
    public void NothingIsDrawnPastThePanelsEdge(string render, bool light)
    {
        var panel = Laid(render, light);

        NoneOf(CrossingTheEdge(panel));
    }

    /// <summary>No line of text is trimmed, and none is wider or taller than the slot it was given.</summary>
    [Theory]
    [MemberData(nameof(EveryRender))]
    public void NoLineOfTextTrimsOrIsCutToItsSlot(string render, bool light)
    {
        var panel = Laid(render, light);

        NoneOf(TextThatDoesNotFit(panel));
    }

    /// <summary>
    /// Semibold is drawn from a face designed no heavier than semibold: the family's own semibold,
    /// or its regular emboldened. A family with no semibold face is answered with its Bold by
    /// fontconfig, and a Bold "4200.0M" is wider than its column on Ubuntu, where DejaVu Sans is
    /// the default. Read off the face's design, so it holds whatever widths this machine's fonts have.
    /// </summary>
    [Theory]
    [InlineData("longest-figures")]
    [InlineData(Longest)]
    public void SemiboldTextIsNeverDrawnFromAHeavierFace(string render)
    {
        var panel = Laid(render, false);
        var semibold = panel.GetVisualDescendants().OfType<TextBlock>()
            .Where(t => t.FontWeight == FontWeight.SemiBold && t.Text is { Length: > 0 })
            .ToList();

        Assert.NotEmpty(semibold);
        foreach (var text in semibold)
        {
            foreach (var run in text.TextLayout.TextLines.SelectMany(l => l.TextRuns).OfType<Avalonia.Media.TextFormatting.ShapedTextRun>())
            {
                var face = run.GlyphRun.GlyphTypeface;
                Assert.True(face.PlatformTypeface.Weight <= FontWeight.SemiBold,
                    $"{Describe(text)} is drawn from {face.FamilyName} designed at {face.PlatformTypeface.Weight}");
            }
        }
    }

    // ── the check can fail ──────────────────────────────────────────────────────────

    /// <summary>
    /// Every mark's hover card, the chart's bars, the doughnuts' sections and the model names,
    /// ends inside the panel on the side it opens to, wherever on the mark the pointer rests.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryRender))]
    public void EveryHoverCardEndsInsideThePanel(string render, bool light)
    {
        var panel = Laid(render, light);

        NoneOf(CardsPastTheEdge(panel));
    }

    /// <summary>
    /// And with a bar on all 31 days, which no sample state has: the bars in the middle of the
    /// chart are the ones with the least room either side.
    /// </summary>
    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public void EveryCardOfAFullMonthsChartEndsInsideThePanel(bool light, bool compact)
    {
        var panel = PanelGraphLayoutTests.Laid(
            PanelGraphLayoutTests.EveryDayRecorded(), light, compact ? PanelDensity.Compact : PanelDensity.Normal);

        Assert.Equal(31, PanelGraphLayoutTests.BarsOf(PanelGraphLayoutTests.ChartOf(panel)).Count);
        NoneOf(CardsPastTheEdge(panel));
    }

    /// <summary>
    /// The card check is not vacuous: the chart's last card, made to follow the pointer, runs past
    /// the panel's side and is reported.
    /// </summary>
    [Fact]
    public void ALateDaysCardOpeningRightIsReported()
    {
        var panel = Laid("typical", false);
        NoneOf(CardsPastTheEdge(panel));

        var last = PanelGraphLayoutTests.BarsOf(PanelGraphLayoutTests.ChartOf(panel))[^1];
        ToolTip.SetPlacement(last, PlacementMode.Pointer);

        Assert.Contains(CardsPastTheEdge(panel), miss => miss.Contains("past the panel", StringComparison.Ordinal));
    }

    /// <summary>
    /// The edge check is not vacuous: an element pushed past the panel's side is reported, so
    /// the pass above means something.
    /// </summary>
    [Fact]
    public void AnElementPushedPastThePanelsSideIsReported()
    {
        var panel = Laid("typical", false);
        var line = panel.GetVisualDescendants().OfType<Border>().First(b => b.Bounds.Height == 1);

        line.HorizontalAlignment = HorizontalAlignment.Left;
        line.Width = 2 * PanelMetrics.PanelWidthDip;
        PanelSampleRenderer.LayOut(panel);

        Assert.NotEmpty(CrossingTheEdge(panel));
    }

    /// <summary>
    /// And neither is the text check: a column made too narrow for the figures in it, which is
    /// what a clip reintroduced on purpose looks like, leaves a figure wider than its slot.
    /// </summary>
    [Fact]
    public void AColumnTooNarrowForItsFiguresIsReported()
    {
        var panel = Laid(Longest, false);
        var table = ModelTable(panel)!;

        table.ColumnDefinitions[1].Width = new GridLength(8);
        PanelSampleRenderer.LayOut(panel);

        Assert.NotEmpty(TextThatDoesNotFit(panel));
    }

    /// <summary>
    /// A model name may trim only while its full id is in a tooltip: with the tooltip taken
    /// away, the same trim is a miss.
    /// </summary>
    [Fact]
    public void ATrimmedModelNameWithNoTooltipIsReported()
    {
        var panel = Laid(Longest, false);
        NoneOf(TextThatDoesNotFit(panel));

        foreach (var cell in ModelTable(panel)!.Children.OfType<DockPanel>())
        {
            ToolTip.SetTip(cell, null);
        }

        Assert.Contains(TextThatDoesNotFit(panel), miss => miss.Contains("no tooltip", StringComparison.Ordinal));
    }

    /// <summary>The same rule in the legend: a name squeezed until it trims passes on its card alone.</summary>
    [Fact]
    public void ATrimmedLegendNameWithNoTooltipIsReported()
    {
        var panel = Laid(LongestCharts, false);
        var legend = LegendOf(panel);
        foreach (var entry in legend.Children)
        {
            entry.MaxWidth = 40;
        }

        PanelSampleRenderer.LayOut(panel);
        NoneOf(TextThatDoesNotFit(panel));

        foreach (var entry in legend.Children)
        {
            ToolTip.SetTip(entry, null);
        }

        Assert.Contains(TextThatDoesNotFit(panel), miss => miss.Contains("no tooltip", StringComparison.Ordinal));
    }

    /// <summary>
    /// The renders the questions above are asked of hold the widest things either face is given:
    /// the 47-character id in the legend, and the widest figures in the <c>Total</c> row.
    /// </summary>
    [Fact]
    public void TheLongestRendersHoldTheLongIdInTheLegendAndTheWidestFiguresInTheTotalRow()
    {
        var names = LegendOf(Laid(LongestCharts, false)).GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text!).ToList();
        Assert.Equal(47, names.Max(n => n.Length));

        var table = ModelTable(Laid(Longest, false))!;
        var total = table.Children.OfType<TextBlock>()
            .Where(t => Grid.GetRow(t) == table.RowDefinitions.Count - 1).Select(t => t.Text);
        Assert.Equal(["Total", "98.8M", "$71.83", "4733.4M", "$3513.67"], total);
    }

    // ── the renders ─────────────────────────────────────────────────────────────────

    /// <summary>The short render is the tallest state that shows the breakdown face, found by measuring every one.</summary>
    [Fact]
    public void TheShortStateIsTheTallestOfTheStatesThatShowTheBreakdownFace()
    {
        var shown = SampleStates.All.Where(s => s.View.Face == PanelFace.Breakdown).ToList();
        var heights = shown.ToDictionary(s => s.Name, s => Built(s, false, PanelDensity.Normal).NaturalHeightDip());

        Assert.Contains(PanelSampleRenderer.ShortState, heights.Keys);
        Assert.Equal(heights.Values.Max(), heights[PanelSampleRenderer.ShortState]);
    }

    /// <summary>And the charts face's short render is the tallest of the states that show the charts.</summary>
    [Fact]
    public void TheShortChartsStateIsTheTallestOfTheStatesThatShowTheCharts()
    {
        var tallest = SampleStates.All.Where(s => s.View.Face == PanelFace.Charts)
            .Max(s => Built(s, false, PanelDensity.Normal).NaturalHeightDip());

        Assert.Equal(PanelFace.Charts, PanelSampleRenderer.ShortChartsSample.View.Face);
        Assert.Equal(tallest, Built(PanelSampleRenderer.ShortChartsSample, false, PanelDensity.Normal).NaturalHeightDip());
    }

    /// <summary>Each face's short render is capped at the short work area and scrolls inside it, so it still proves the scrolling.</summary>
    [Theory]
    [InlineData(Short, false)]
    [InlineData(Short, true)]
    [InlineData(ShortCharts, false)]
    [InlineData(ShortCharts, true)]
    public void TheShortRenderIsCappedAtTheWorkAreaAndScrolls(string render, bool light)
    {
        var panel = Laid(render, light);

        Assert.True(panel.Scrolls);
        Assert.True(panel.ScrollBar.IsVisible);
        Assert.Equal(SampleStates.ShortWorkAreaDip, panel.Bounds.Height);
        Assert.True(panel.Viewport.Extent.Height > panel.Viewport.Bounds.Height);
    }

    /// <summary>The compact render is the state the Windows panel uses for it, at the tighter density.</summary>
    [Fact]
    public void TheCompactRenderIsTheWindowsStateAtTheTighterDensity()
    {
        var windows = SampleStates.All.Single(s => s.Name == "typical-overall");
        var normal = Built(windows, false, PanelDensity.Normal).NaturalHeightDip();
        var compact = Built(PanelSampleRenderer.CompactSample, false, PanelDensity.Compact).NaturalHeightDip();

        Assert.Equal(windows, PanelSampleRenderer.CompactSample);
        Assert.True(compact < normal, $"compact measures {compact:0} against {normal:0} at the normal density");
    }

    /// <summary>
    /// The committed images follow the renders: the compact one, and a short one for each face.
    /// </summary>
    [Fact]
    public void TheCommittedImagesHaveTheNamesTheRendersWrite()
    {
        var golden = System.IO.Path.Combine(RepositoryRoot(), "tests", "golden", "linux");

        foreach (var theme in new[] { "dark", "light" })
        {
            Assert.True(File.Exists(System.IO.Path.Combine(golden, $"panel-typical-compact-{theme}.png")));
            Assert.True(File.Exists(System.IO.Path.Combine(golden, $"panel-{PanelSampleRenderer.ShortState}-short-{theme}.png")));
            Assert.True(File.Exists(System.IO.Path.Combine(golden, $"panel-{PanelSampleRenderer.ShortChartsSample.Name}-short-{theme}.png")));
        }
    }

    // ── the models ──────────────────────────────────────────────────────────────

    /// <summary>
    /// A window with no model to break down: the face is still the block's, with its headings,
    /// its Total and no row between them, and nothing in it crosses the panel or trims.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TheBreakdownFaceWithNoModelsDrawsNoRowsAndStaysInsideThePanel(bool light)
    {
        var typical = SampleStates.All.Single(s => s.Name == "typical-models");
        var empty = typical with { Stats = typical.Stats with { ModelsToday = [], Models31Days = [] } };

        var panel = Built(empty, light, PanelDensity.Normal);
        PanelSampleRenderer.LayOut(panel);
        var table = ModelTable(panel);

        Assert.NotNull(table);
        Assert.Equal(3, table.RowDefinitions.Count);
        Assert.Empty(table.Children.OfType<DockPanel>());
        NoneOf(CrossingTheEdge(panel));
        NoneOf(TextThatDoesNotFit(panel));
    }

    /// <summary>
    /// The 31-day doughnut is on the right, so its cards open towards the middle of the panel and
    /// have the whole width left of the ring to do it in.
    /// </summary>
    [Theory]
    [MemberData(nameof(EveryRingRender))]
    public void TheThirtyOneDayCardsOpenLeftWithRoomToSpare(string state, bool light)
    {
        var panel = Laid(state, light);
        var ring = Rings(panel)[1];
        var left = ring.TranslatePoint(default, panel)!.Value.X;

        foreach (var arc in ring.Children.OfType<Path>())
        {
            var card = Assert.IsType<Border>(ToolTip.GetTip(arc));
            card.Measure(Size.Infinity);

            Assert.Equal(PlacementMode.Left, ToolTip.GetPlacement(arc));
            Assert.True(card.DesiredSize.Width <= left, $"a card {card.DesiredSize.Width:0} wide has {left:0} to open into in {state}");
        }
    }

    // ── the two questions ───────────────────────────────────────────────────────────

    /// <summary>Fails with every miss listed, which is what says which element and how far.</summary>
    private static void NoneOf(List<string> misses) =>
        Assert.True(misses.Count == 0, string.Join(Environment.NewLine, misses));

    /// <summary>Everything drawn that crosses the panel's edge, and where.</summary>
    private static List<string> CrossingTheEdge(PanelContent panel)
    {
        var misses = new List<string>();
        Walk(panel, element =>
        {
            var origin = element.TranslatePoint(default, panel);
            if (origin is null || element.Bounds.Width <= 0 || element.Bounds.Height <= 0)
            {
                return;
            }

            var (left, top) = (origin.Value.X, origin.Value.Y);
            var (right, bottom) = (left + element.Bounds.Width, top + element.Bounds.Height);

            // A scroller's content runs past the foot by design, so there only the sides are the edge.
            var inScroller = element.GetVisualAncestors().Any(a => a is ScrollContentPresenter);
            var crosses = left < -ToleranceDip || right > panel.Bounds.Width + ToleranceDip
                          || (!inScroller && (top < -ToleranceDip || bottom > panel.Bounds.Height + ToleranceDip));

            if (crosses)
            {
                misses.Add($"{Describe(element)} crosses the edge: x {left:0.#}..{right:0.#}, "
                           + $"y {top:0.#}..{bottom:0.#} in {panel.Bounds.Width:0.#} x {panel.Bounds.Height:0.#}");
            }
        });

        return misses;
    }

    /// <summary>
    /// Every line of text that trims, or is wider (or, where it wraps, taller) than the slot it was
    /// given. <b>Measures the text it checks</b>, so the panel is not to be laid out and read
    /// again after it.
    /// </summary>
    private static List<string> TextThatDoesNotFit(PanelContent panel)
    {
        var misses = new List<string>();
        var modelTable = ModelTable(panel);
        var texts = new List<TextBlock>();

        Walk(panel, element =>
        {
            if (element is TextBlock { Text.Length: > 0 } text)
            {
                texts.Add(text);
            }
        });

        foreach (var text in texts)
        {
            var cell = text.GetVisualParent() as DockPanel;
            var byDesign = cell is not null
                && (ReferenceEquals(cell.GetVisualParent(), modelTable) || cell.GetVisualParent()?.GetType().Name == "PanelLegend");
            var trims = text.TextLayout.TextLines.Any(l => l.HasCollapsed);

            if (byDesign && (trims || Wanted(text) is not null))
            {
                if (!HoldsItWhole(ToolTip.GetTip(cell!)))
                {
                    misses.Add($"{Describe(text)} trims with no tooltip behind it carrying its whole id");
                }

                continue;
            }

            if (trims)
            {
                misses.Add($"{Describe(text)} trims");
            }
            else if (text.GetVisualParent() is Grid table && table.ColumnDefinitions.Any(c => c.Width.IsAbsolute) && text.TextLayout.TextLines.Count > 1)
            {
                // A table's label or figure is one line. Its row grows to hold a second, so nothing
                // is cut, but a figure broken across lines is as unreadable as a trimmed one.
                misses.Add($"{Describe(text)} wraps in its cell");
            }
            else if (Wanted(text) is { } cut)
            {
                misses.Add($"{Describe(text)} is cut to its slot: {cut}");
            }
        }

        return misses;
    }

    /// <summary>
    /// Every hover card that would end past the panel. A card at the pointer starts at worst from
    /// its mark's far corner; one opening left ends at the mark's left edge, centred on it, and one
    /// opening below starts at the mark's left edge, moved by its offset. In a
    /// scroller only the sides are the edge, as for the marks themselves.
    /// </summary>
    private static List<string> CardsPastTheEdge(PanelContent panel)
    {
        var misses = new List<string>();
        Walk(panel, mark =>
        {
            if (ToolTip.GetTip(mark) is not Border card || mark.TranslatePoint(default, panel) is not { } origin)
            {
                return;
            }

            card.Measure(Size.Infinity);
            var (width, height) = (card.DesiredSize.Width, card.DesiredSize.Height);
            var box = new Rect(origin, mark.Bounds.Size);
            var sidesOnly = mark.GetVisualAncestors().Any(a => a is ScrollContentPresenter);

            var (left, top) = ToolTip.GetPlacement(mark) switch
            {
                PlacementMode.Pointer => (box.Right + ToolTip.GetHorizontalOffset(mark), box.Bottom + ToolTip.GetVerticalOffset(mark)),
                PlacementMode.Left => (box.Left - width, box.Center.Y - height / 2),
                PlacementMode.BottomEdgeAlignedLeft => (box.Left + ToolTip.GetHorizontalOffset(mark), box.Bottom + ToolTip.GetVerticalOffset(mark)),
                _ => (double.NaN, double.NaN),
            };

            if (double.IsNaN(left))
            {
                misses.Add($"{Describe(mark)}'s card opens {ToolTip.GetPlacement(mark)}, which this check does not place");
            }
            else if (left < -ToleranceDip || left + width > panel.Bounds.Width + ToleranceDip
                     || (!sidesOnly && (top < -ToleranceDip || top + height > panel.Bounds.Height + ToleranceDip)))
            {
                misses.Add($"{Describe(mark)} at x {box.X:0.#}, y {box.Y:0.#} has a card past the panel: "
                           + $"x {left:0.#}..{left + width:0.#}, y {top:0.#}..{top + height:0.#} in {panel.Bounds.Width:0.#} x {panel.Bounds.Height:0.#}");
            }
        });

        return misses;
    }

    /// <summary>A hover card whose words wrap rather than trim, so whatever it carries is whole.</summary>
    private static bool HoldsItWhole(object? tip) =>
        tip is Border { Child: TextBlock { Text.Length: > 0, TextWrapping: TextWrapping.Wrap } words }
        && words.TextTrimming == TextTrimming.None;

    /// <summary>How the text falls short of its slot, or null when it fits.</summary>
    private static string? Wanted(TextBlock text)
    {
        var margin = text.Margin;

        if (text.TextWrapping == TextWrapping.NoWrap)
        {
            text.Measure(Size.Infinity);
            var wide = text.DesiredSize.Width - margin.Left - margin.Right;
            return wide > text.Bounds.Width + ToleranceDip ? $"wants {wide:0.#} wide, has {text.Bounds.Width:0.#}" : null;
        }

        text.Measure(new Size(text.Bounds.Width + margin.Left + margin.Right, double.PositiveInfinity));
        var tall = text.DesiredSize.Height - margin.Top - margin.Bottom;
        return tall > text.Bounds.Height + RowRoundingDip ? $"wants {tall:0.#} high, has {text.Bounds.Height:0.#}" : null;
    }

    /// <summary>Every control that is showing, below something that is not hidden or faded out.</summary>
    private static void Walk(Visual parent, Action<Control> visit)
    {
        foreach (var child in parent.GetVisualChildren())
        {
            if (child is not Control { IsVisible: true, Opacity: > 0 } element)
            {
                continue;
            }

            visit(element);
            Walk(element, visit);
        }
    }

    private static string Describe(Control element)
    {
        var what = element is TextBlock { Text: { } text } ? text : element.Name ?? string.Empty;
        what = what.Length > 40 ? what[..40] + "..." : what;
        return what.Length > 0 ? $"{element.GetType().Name} \"{what}\"" : element.GetType().Name;
    }

    // ── building the renders ────────────────────────────────────────────────────────

    private static SampleState State(string name) => SampleStates.All.Single(s => s.Name == name);

    private static PanelContent Built(SampleState state, bool light, PanelDensity density)
    {
        UseRealFonts();

        return PanelSampleRenderer.Build(state, light, density);
    }

    /// <summary>A render as the verification images draw it: laid out, and for the short one capped to the work area first.</summary>
    private static PanelContent Laid(string render, bool light)
    {
        UseRealFonts();

        switch (render)
        {
            case Short or ShortCharts:
                var capped = PanelSampleRenderer.ShortPanel(
                    render == Short ? PanelSampleRenderer.ShortSample : PanelSampleRenderer.ShortChartsSample, light);
                PanelSampleRenderer.LayOut(capped, PanelSampleRenderer.CappedLayoutPasses);
                return capped;
            case Compact:
                var compact = Built(PanelSampleRenderer.CompactSample, light, PanelDensity.Compact);
                PanelSampleRenderer.LayOut(compact);
                return compact;
            default:
                var panel = Built(State(render), light, PanelDensity.Normal);
                PanelSampleRenderer.LayOut(panel);
                return panel;
        }
    }

    /// <summary>The breakdown face's model table, the one grid whose name cells are filled panels; null on the charts face.</summary>
    private static Grid? ModelTable(Control panel) =>
        panel.GetVisualDescendants().OfType<Grid>().SingleOrDefault(g => g.Children.OfType<DockPanel>().Any())
        ?? panel.GetVisualDescendants().OfType<Grid>().SingleOrDefault(g =>
            g.ColumnDefinitions.Count == 5 && g.ColumnDefinitions[1].Width.IsAbsolute && g.RowDefinitions.Count == 3);

    private static Avalonia.Controls.Panel LegendOf(Control panel) =>
        panel.GetVisualDescendants().OfType<Avalonia.Controls.Panel>().Single(p => p.GetType().Name == "PanelLegend");

    private static List<Canvas> Rings(Control panel) =>
        panel.GetVisualDescendants().OfType<Canvas>().Where(c => c.Children.OfType<Path>().Any()).ToList();

    private static void UseRealFonts() =>
        typeof(PanelShortScreenTests)
            .GetMethod("UseRealFonts", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, null);

    private static string RepositoryRoot() =>
        (string)typeof(PanelShortScreenTests)
            .GetMethod("RepositoryRoot", BindingFlags.NonPublic | BindingFlags.Static)!
            .Invoke(null, null)!;
}
