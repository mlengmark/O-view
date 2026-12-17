using System.Reflection;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.VisualTree;
using OView.App.Rendering;
using OView.Core.Models;
using OView.Linux.Panel;
using OView.Presentation.Panel;
using OView.Presentation.Samples;
using OView.Presentation.Text;
using Path = Avalonia.Controls.Shapes.Path;

namespace OView.Linux.Tests;

/// <summary>
/// The local block's two graphics moving as one: the rings and the bars filling in together, both
/// moving to the other measure over the same time, the tables' rows fading in, and what any mix of
/// presses on the switch and the flip tag ends in.
///
/// <para>The sample states give both measures one shape, which would leave nothing to move. These
/// run on a copy whose measures rank the models in opposite orders, with a model and a day that
/// only Overall counts.</para>
/// </summary>
public class PanelChartsMotionTests
{
    private static readonly double SwitchMs = PanelMotion.Ms(PanelMotion.ChartSeriesSwitchBaseMs);
    private static readonly double SweepMs = PanelMotion.Ms(PanelMotion.DoughnutSweepBaseMs);
    private static readonly double RiseMs = PanelMotion.Ms(PanelMotion.ChartBarRiseBaseMs);
    private static readonly double RowMs = PanelMotion.Ms(PanelMotion.ModelRowFadeBaseMs);
    private static readonly double LeaveMs = PanelMotion.Ms(PanelMotion.TileFaceOutBaseMs);
    private static readonly double RowsLeaveMs = PanelMotion.Ms(PanelMotion.RowsCloseFadeBaseMs);

    private static readonly PanelViewChoice Charts = default;
    private static readonly PanelViewChoice Tables = new(Face: PanelFace.Breakdown);

    // ── filling in ──────────────────────────────────────────────────────────────────

    /// <summary>
    /// On an open and on the way back from the tables, the rings sweep while the bars rise: at any
    /// moment each is where its own figures put it, and neither waits for the other.
    /// </summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void TheRingsAndTheBarsFillInTogether(bool opening)
    {
        var rig = new Rig(opening ? Charts : Tables);
        var resting = Bars(Rig.Build(Charts, null));
        if (opening)
        {
            rig.Panel.Arrive();
        }
        else
        {
            rig.Flip();
        }

        var sweepFrom = PanelMotion.Ms(opening ? PanelMotion.DoughnutSweepOpenDelayBaseMs : PanelMotion.DoughnutSweepDelayBaseMs);
        Func<int, double> barFrom = opening ? PanelMotion.ChartBarStartMs : PanelMotion.ChartBarBackStartMs;

        foreach (var at in new[] { sweepFrom - 20, sweepFrom + 100, sweepFrom + 300, sweepFrom + SweepMs - 20 })
        {
            rig.FrameAt(at);
            var swept = PanelMotion.Decelerate.ValueAt((at - sweepFrom) / SweepMs);
            Assert.All(Rings(rig.Panel), ring => Assert.Equal(swept, SweptTo(ring), 3));

            var bars = Bars(rig.Panel);
            Assert.Equal(resting.Count, bars.Count);
            for (var i = 0; i < bars.Count; i++)
            {
                var risen = PanelMotion.Decelerate.ValueAt((at - barFrom(i)) / RiseMs);
                Assert.Equal(resting[i].Height * risen, bars[i].Height, 0.01);
            }
        }

        rig.RestsAs(Charts);
    }

    /// <summary>On an open and on a turn, the tables' rows fade in from the top, headings included, the kinds carrying on the count.</summary>
    [Theory]
    [InlineData(true, PanelMeasure.Output)]
    [InlineData(false, PanelMeasure.Output)]
    [InlineData(true, PanelMeasure.Overall)]
    [InlineData(false, PanelMeasure.Overall)]
    public void TheTablesRowsFadeInOneAfterAnother(bool opening, PanelMeasure measure)
    {
        var rig = new Rig(new PanelViewChoice(measure, opening ? PanelFace.Breakdown : PanelFace.Charts));
        if (opening)
        {
            rig.Panel.Arrive();
        }
        else
        {
            rig.Flip();
        }

        Func<int, double> rowFrom = opening ? PanelMotion.ModelRowOpenStartMs : PanelMotion.ModelRowStartMs;
        var rows = Rows(rig.Panel).Count;
        Assert.True(rows > (measure == PanelMeasure.Overall ? 14 : 8));

        foreach (var at in new[] { 0, rowFrom(0) + RowMs / 2, rowFrom(4) + 60, rowFrom(rows - 1) + RowMs / 2 })
        {
            rig.FrameAt(at);
            var shown = Rows(rig.Panel);
            for (var i = 0; i < rows; i++)
            {
                Assert.Equal(PanelMotion.Decelerate.ValueAt((at - rowFrom(i)) / RowMs), shown[i].Opacity, 3);
                Assert.Null(shown[i].RenderTransform);
            }
        }

        rig.RestsAs(rig.View);
    }

    /// <summary>Turning to the tables replays nothing on the charts going out: the rings and the bars leave whole.</summary>
    [Fact]
    public void NothingReplaysOnTheChartsGoingOut()
    {
        var rig = new Rig(Charts);
        var (bars, rings) = (Bars(rig.Panel), Sections(rig.Panel, Charts));

        rig.Flip();
        for (var at = 0.0; at < LeaveMs; at += 16)
        {
            rig.FrameAt(at);
            Assert.Equal(bars, Bars(rig.Panel));
            Assert.Equal(rings, Sections(rig.Panel, Charts));
            Assert.All(Rings(rig.Panel), ring => Assert.Equal(1, SweptTo(ring)));
        }

        rig.RestsAs(Tables);
    }

    /// <summary>A refresh while the panel fills in rebuilds it, and the new one carries on from the same frame.</summary>
    [Theory]
    [InlineData(PanelFace.Charts)]
    [InlineData(PanelFace.Breakdown)]
    public void ARebuildWhileFillingInCarriesOn(PanelFace face)
    {
        var rig = new Rig(new PanelViewChoice(Face: face));
        rig.Panel.Arrive();
        rig.FrameAt(400);
        var before = Parts(rig.Panel);

        rig.Rebuild(rig.View);
        Assert.Equal(before, Parts(rig.Panel));

        rig.FrameAt(416);
        Assert.NotEqual(before, Parts(rig.Panel));
        rig.RestsAs(rig.View);
    }

    // ── the other measure ───────────────────────────────────────────────────────────

    /// <summary>
    /// A press on the switch moves the bars' heights, their shades and the rings' sections over
    /// the same time, each from where it was. A section follows its model, which the two measures
    /// rank differently, and the totals say the new measure from the first frame.
    /// </summary>
    [Theory]
    [InlineData(PanelMeasure.Output)]
    [InlineData(PanelMeasure.Overall)]
    public void AMeasurePressMovesHeightsShadesAndSectionsTogether(PanelMeasure start)
    {
        var (from, to) = (new PanelViewChoice(start), new PanelViewChoice(Other(start)));
        var (old, fresh) = (Rig.Build(from, null), Rig.Build(to, null));
        var (oldBars, newBars) = (ByDay(old), ByDay(fresh));
        var (oldArcs, newArcs) = (Sections(old, from), Sections(fresh, to));
        var rig = new Rig(from);

        rig.Press();
        Assert.Equal(Totals(fresh), Totals(rig.Panel));

        foreach (var at in new[] { 0, SwitchMs / 8, SwitchMs / 3, SwitchMs - 1 })
        {
            rig.FrameAt(at);
            var travel = PanelMotion.Decelerate.ValueAt(at / SwitchMs);
            double Between(double a, double b) => a + (b - a) * travel;

            var bars = ByDay(rig.Panel);
            Assert.Equal(oldBars.Keys.Union(newBars.Keys).Order(), bars.Keys.Order());
            foreach (var (day, bar) in bars)
            {
                var a = oldBars.TryGetValue(day, out var was) ? was : newBars[day] with { Height = 0 };
                var b = newBars.TryGetValue(day, out var will) ? will : a with { Height = 0 };
                Assert.Equal(Between(a.Height, b.Height), bar.Height, 0.01);
                Assert.Equal(Between(a.Shade.R, b.Shade.R), bar.Shade.R, 0.51);
                Assert.Equal(Between(a.Shade.G, b.Shade.G), bar.Shade.G, 0.51);
                Assert.Equal(Between(a.Shade.B, b.Shade.B), bar.Shade.B, 0.51);
            }

            foreach (var (model, arc) in Sections(rig.Panel, to))
            {
                var b = newArcs[model];
                var a = oldArcs.GetValueOrDefault(model, (b.Start, 0));
                Assert.Equal(Between(a.Start, b.Start), arc.Start, 0.01);
                Assert.Equal(Between(a.Length, b.Length), arc.Length, 0.01);
            }
        }

        // The measures are different enough for all of that to have moved something.
        Assert.Contains(newBars, b => oldBars.TryGetValue(b.Key, out var a) && Math.Abs(a.Height - b.Value.Height) > 5 && a.Shade != b.Value.Shade);
        Assert.Contains(newArcs, s => oldArcs.TryGetValue(s.Key, out var a) && Math.Abs(a.Start - s.Value.Start) > 20);
        Assert.NotEqual(oldBars.Count, newBars.Count);
        Assert.NotEqual(oldArcs.Count, newArcs.Count);

        rig.RestsAs(to);
    }

    /// <summary>A model with no share of the new measure shrinks away where it is, and has gone at rest.</summary>
    [Fact]
    public void ASectionWithNoShareOfTheNewMeasureShrinksAway()
    {
        var rig = new Rig(new PanelViewChoice(PanelMeasure.Overall));
        var count = Rings(rig.Panel).Select(r => r.Children.Count).ToList();

        rig.Press();
        rig.FrameAt(SwitchMs / 8);
        Assert.Equal(count, Rings(rig.Panel).Select(r => r.Children.Count));
        Assert.All(Rings(rig.Panel), ring => Assert.IsType<PathGeometry>(((Path)ring.Children[^1]).Data));

        rig.Rest();
        Assert.Equal(count.Select(c => c - 1), Rings(rig.Panel).Select(r => r.Children.Count));
        rig.RestsAs(Charts);
    }

    /// <summary>A second press during the charts' move turns the bars, their shades and the sections round from where they are.</summary>
    [Theory]
    [InlineData(PanelMeasure.Output)]
    [InlineData(PanelMeasure.Overall)]
    public void ASecondPressDuringTheChartsMoveTurnsThemRound(PanelMeasure start)
    {
        var view = new PanelViewChoice(start);
        var rig = new Rig(view);

        rig.Press();
        rig.FrameAt(SwitchMs / 6);
        var bars = ByDay(rig.Panel);
        var arcs = Sections(rig.Panel, new PanelViewChoice(Other(start)));

        rig.Press();
        var turned = ByDay(rig.Panel);
        Assert.Equal(bars.Keys.Order(), turned.Keys.Order());
        Assert.All(bars, b => Assert.Equal(b.Value.Height, turned[b.Key].Height, 0.01));
        Assert.All(bars, b => Assert.Equal(b.Value.Shade, turned[b.Key].Shade));
        Assert.All(Sections(rig.Panel, view).Where(s => arcs.ContainsKey(s.Key)), s =>
        {
            Assert.Equal(arcs[s.Key].Start, s.Value.Start, 0.01);
            Assert.Equal(arcs[s.Key].Length, s.Value.Length, 0.01);
        });

        rig.RestsAs(view);
    }

    // ── mixed presses ───────────────────────────────────────────────────────────────

    /// <summary>
    /// The switch pressed during a turn: the block keeps turning, the face coming in carries on
    /// filling in from where it was, and the height moves on to the new measure's.
    /// </summary>
    [Theory]
    [InlineData(PanelFace.Charts)]
    [InlineData(PanelFace.Breakdown)]
    public void ASwitchPressDuringATurnLandsOnTheNewMeasure(PanelFace start)
    {
        var rig = new Rig(new PanelViewChoice(Face: start));

        rig.Flip();
        rig.FrameAt(350);
        var (opacity, swept, rows) = State(rig.Panel);

        rig.Press();
        Assert.Equal(opacity, State(rig.Panel).Opacity, 3);
        Assert.Equal(swept, State(rig.Panel).Swept, 3);
        Assert.Equal(rows, State(rig.Panel).FirstRow, 3);

        rig.RestsAs(new PanelViewChoice(PanelMeasure.Overall, start == PanelFace.Charts ? PanelFace.Breakdown : PanelFace.Charts));

        (double Opacity, double Swept, double FirstRow) State(PanelContent panel) => start == PanelFace.Charts
            ? (Face(Rows(panel)[0]).Opacity, 0, Rows(panel)[0].Opacity)
            : (Face(Rings(panel)[0]).Opacity, SweptTo(Rings(panel)[0]), 0);
    }

    /// <summary>Rows of Overall the Output clock never counted still fade in, after a switch press during the turn.</summary>
    [Fact]
    public void TheKindsAMidTurnPressAddsStillFadeIn()
    {
        var rig = new Rig(Charts);
        rig.Flip();
        rig.FrameAt(350);
        rig.Press();

        var last = Rows(rig.Panel).Count - 1;
        rig.FrameAt(PanelMotion.ModelRowStartMs(last) - 1);
        Assert.Equal(0, Rows(rig.Panel)[last].Opacity, 3);
        rig.FrameAt(PanelMotion.ModelRowStartMs(last) + RowMs / 2);
        Assert.Equal(PanelMotion.Decelerate.ValueAt(0.5), Rows(rig.Panel)[last].Opacity, 3);
        rig.Rest();
    }

    /// <summary>A turn pressed during the tables' fold, at either stage of it, ends the fold and lands on the charts of the new measure.</summary>
    [Theory]
    [InlineData(0.5)]
    [InlineData(2)]
    public void ATurnDuringTheFoldLandsOnTheChartsOfTheNewMeasure(double leaves)
    {
        var rig = new Rig(Tables);

        rig.Press();
        if (leaves > 1)
        {
            rig.FrameAt(RowsLeaveMs);
        }

        rig.FrameAt(RowsLeaveMs * leaves);
        rig.Flip();

        rig.RestsAs(new PanelViewChoice(PanelMeasure.Overall));
        rig.Flip();
        rig.RestsAs(new PanelViewChoice(PanelMeasure.Overall, PanelFace.Breakdown));
    }

    /// <summary>
    /// The flip tag, the switch and the flip tag again, all before the first face has left: it
    /// comes back from where it is, moving to the measure it missed, and both faces end on the
    /// measure the switch shows.
    /// </summary>
    [Theory]
    [InlineData(PanelFace.Charts, PanelMeasure.Output)]
    [InlineData(PanelFace.Charts, PanelMeasure.Overall)]
    [InlineData(PanelFace.Breakdown, PanelMeasure.Output)]
    [InlineData(PanelFace.Breakdown, PanelMeasure.Overall)]
    public void TagSwitchTagWithinTheLeaveEndsBothFacesOnTheNewMeasure(PanelFace start, PanelMeasure measure)
    {
        var view = new PanelViewChoice(measure, start);
        var rig = new Rig(view);

        rig.Flip();
        rig.FrameAt(60);
        rig.Press();
        rig.FrameAt(120);
        var caught = start == PanelFace.Charts ? ByDay(rig.Panel) : null;
        rig.Flip();
        Assert.True(rig.Now < LeaveMs);
        if (caught is not null)
        {
            var back = ByDay(rig.Panel);
            Assert.All(caught, b => Assert.Equal(b.Value.Height, back[b.Key].Height, 0.01));
        }

        var asked = view with { Measure = Other(measure) };
        Assert.Equal(asked, rig.View);
        rig.RestsAs(asked);

        rig.Flip();
        rig.RestsAs(rig.View);
        Assert.Equal(Other(measure), rig.View.Measure);
    }

    /// <summary>Rows still fading in when a turn takes them away leave as they are, and fade on from there when a second press brings them back.</summary>
    [Fact]
    public void HalfArrivedRowsLeaveAndComeBackAsTheyWere()
    {
        var rig = new Rig(Tables);
        rig.Panel.Arrive();
        rig.FrameAt(PanelMotion.ModelRowOpenStartMs(3) + RowMs / 3);
        var rows = Rows(rig.Panel).Select(r => r.Opacity).ToList();
        Assert.Contains(rows, o => o is > 0 and < 1);

        rig.Flip();
        Assert.Equal(rows, Rows(rig.Panel).Select(r => r.Opacity));

        rig.Flip();
        Assert.Equal(rows, Rows(rig.Panel).Select(r => r.Opacity));
        rig.RestsAs(Tables);
    }

    /// <summary>A fold pressed while the rows still fade in, and pressed back, brings those rows back where they were.</summary>
    [Fact]
    public void AFoldPressedBackBringsHalfArrivedRowsBackAsTheyWere()
    {
        var rig = new Rig(Tables);
        rig.Panel.Arrive();
        rig.FrameAt(PanelMotion.ModelRowOpenStartMs(3) + RowMs / 3);
        var rows = Rows(rig.Panel).Select(r => r.Opacity).ToList();

        rig.Press();
        rig.FrameAt(rig.Now + RowsLeaveMs / 2);
        rig.Press();

        Assert.Equal(rows, Rows(rig.Panel).Select(r => r.Opacity));
        Assert.Contains(rows, o => o is > 0 and < 1);
        rig.RestsAs(Tables);
    }

    /// <summary>With the desktop's animations off every change is complete within the press or the open.</summary>
    [Fact]
    public void WithAnimationsOffEveryPressLandsAtOnce()
    {
        var rig = new Rig(Charts, animationsOn: false);
        rig.Panel.Arrive();
        rig.Lands(Charts);

        rig.Press();
        rig.Lands(new PanelViewChoice(PanelMeasure.Overall));
        rig.Flip();
        rig.Lands(new PanelViewChoice(PanelMeasure.Overall, PanelFace.Breakdown));
        rig.Panel.Arrive();
        rig.Lands(rig.View);
        rig.Press();
        rig.Lands(Tables);
        rig.Flip();
        rig.Lands(Charts);
    }

    // ── helpers ─────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The sample with the models ranked the other way round in Overall and each day's billed
    /// tokens on a pattern of their own. The smallest model and one day have nothing in Output.
    /// </summary>
    private static PanelStatistics Tilted { get; } = Tilt(Typical.Stats);

    private static SampleState Typical => SampleStates.All.Single(s => s.Name == "typical-models");

    private static PanelStatistics Tilt(PanelStatistics stats)
    {
        static List<ModelSlice> Reversed(IReadOnlyList<ModelSlice> models) =>
        [
            .. models.Zip(models.Reverse(), (m, other) => m with { AllTokensCount = other.AllTokensCount })
                .Select((m, i) => i < models.Count - 1 ? m : m with { Tokens = 0, TokensCount = TokenCount.Measured(0) }),
        ];

        var quiet = stats.DailySeries.Count - 4;
        return stats with
        {
            ModelsToday = Reversed(stats.ModelsToday),
            Models31Days = Reversed(stats.Models31Days),
            DailySeries =
            [
                .. stats.DailySeries.Select((day, i) => day with
                {
                    OutputTokens = i == quiet ? 0 : day.OutputTokens,
                    BilledTokens = day.BilledTokens * (1 + i % 3),
                }),
            ],
        };
    }

    private static PanelMeasure Other(PanelMeasure measure) =>
        measure == PanelMeasure.Output ? PanelMeasure.Overall : PanelMeasure.Output;

    private sealed record Bar(double Height, Color Shade);

    private static IEnumerable<Border> BarsOf(Control panel) =>
        panel.GetVisualDescendants().OfType<Border>()
            .Where(b => !b.UseLayoutRounding && b.GetVisualParent()?.GetType().Name == "ChartSurface")
            .OrderBy(b => b.Bounds.X);

    private static Bar Look(Border bar) => new(Math.Round(bar.Bounds.Height, 3), Assert.IsAssignableFrom<ISolidColorBrush>(bar.Background).Color);

    private static List<Bar> Bars(Control panel) => BarsOf(panel).Select(Look).ToList();

    /// <summary>The bars by the day's column, read off where each stands.</summary>
    private static Dictionary<int, Bar> ByDay(Control panel) => BarsOf(panel).ToDictionary(
        b => (int)(b.Bounds.X / (b.GetVisualParent()!.Bounds.Width / Tilted.DailySeries.Count)), Look);

    private static List<Canvas> Rings(Control panel) =>
        panel.GetVisualDescendants().OfType<Canvas>().Where(c => c.Width == PanelMetrics.DoughnutSizeDip).ToList();

    /// <summary>How much of a ring the sweep has reached: all of it once the cover has gone.</summary>
    private static double SweptTo(Canvas ring) =>
        ring.Children.OfType<Path>().SingleOrDefault(p => !p.IsHitTestVisible) is not { } cover ? 1
        : cover.Data is EllipseGeometry ? 0
        : Along(cover).Start / Circumference;

    private const double Circumference = 2 * Math.PI * PanelMetrics.DoughnutRingRadiusDip;

    /// <summary>Both rings' sections by model, start and length along the ring; the view gives the order the arcs are drawn in.</summary>
    private static Dictionary<string, (double Start, double Length)> Sections(Control panel, PanelViewChoice view)
    {
        var face = PanelLocalFaces.Charts(Tilted, Typical.Snapshot, SampleStates.Zone, view);
        return Rings(panel).Zip([face.Today, face.Window]).SelectMany((pair, ring) =>
                pair.Second.Sections.Zip(pair.First.Children.OfType<Path>(), (s, arc) => (Id: $"{ring} {face.Legend[s.Row].Id}", Arc: arc)))
            .ToDictionary(s => s.Id, s => s.Arc.Data is null ? default : Along(s.Arc));
    }

    private static (double Start, double Length) Along(Path arc)
    {
        var figure = Assert.Single(Assert.IsType<PathGeometry>(arc.Data).Figures!);
        var segment = Assert.IsType<ArcSegment>(Assert.Single(figure.Segments!));
        var start = At(figure.StartPoint);
        return (start, (At(segment.Point) - start + Circumference) % Circumference);

        static double At(Point p)
        {
            const double centre = PanelMetrics.DoughnutSizeDip / 2;
            var angle = Math.Atan2(p.X - centre, centre - p.Y);
            return (angle < -1e-9 ? angle + 2 * Math.PI : angle) * PanelMetrics.DoughnutRingRadiusDip;
        }
    }

    /// <summary>The words in the middle of the rings.</summary>
    private static List<string?> Totals(Control panel) =>
        Rings(panel).SelectMany(r => r.GetVisualParent()!.GetVisualDescendants().OfType<TextBlock>()).Select(t => t.Text).ToList();

    /// <summary>One cell of each of the tables' rows on screen, from the top; the column lines, which span rows, left out.</summary>
    private static List<Control> Rows(Control panel) =>
        panel.GetVisualDescendants().OfType<Grid>()
            .Where(g => g.RowDefinitions.Count > 0 && g.ColumnDefinitions.Count >= 3 && g.ColumnDefinitions[1].Width.IsAbsolute)
            .SelectMany(g => g.Children.Where(c => Grid.GetRowSpan(c) == 1 && c is not Border).GroupBy(Grid.GetRow).OrderBy(r => r.Key).Select(r => r.First()))
            .ToList();

    /// <summary>The turning face <paramref name="part"/> is in.</summary>
    private static Control Face(Control part) =>
        part.GetVisualAncestors().OfType<StackPanel>().First(s => s.GetVisualParent() is Grid { ClipToBounds: true } g && double.IsFinite(g.Height));

    /// <summary>Every visible part: where it is, how it is painted, and an arc's own shape.</summary>
    private static List<string> Parts(PanelContent panel) =>
        panel.GetVisualDescendants().OfType<Control>()
            .Where(c => c is not Avalonia.Controls.Panel && c.GetSelfAndVisualAncestors().OfType<Control>().All(a => a.IsVisible))
            .Select(c =>
            {
                var line = c.GetSelfAndVisualAncestors().OfType<Control>().TakeWhile(a => a != panel).ToList();
                var paint = (c switch { Border b => b.Background, TemplatedControl t => t.Background, Path p => p.Stroke, _ => null }) as ISolidColorBrush;
                return $"{c.GetType().Name} {new Rect(c.TranslatePoint(default, panel)!.Value, c.Bounds.Size)} "
                    + $"{line.Aggregate(1.0, (o, a) => o * a.Opacity):0.######} {paint?.Color} {(c as TextBlock)?.Text} "
                    + $"{(c is Path { Data: PathGeometry { Figures: [{ Segments: [ArcSegment] }] } } arc ? Along(arc) : null)} "
                    + $"clip={line.Count(a => a.ClipToBounds)} moved={line.Count(a => a.RenderTransform is not null)}";
            })
            .ToList();

    /// <summary>A panel on a clock the test owns, laid out after every rebuild and every frame, as a window lays out before it paints.</summary>
    private sealed class Rig
    {
        private readonly LinuxMotion _motion;

        public Rig(PanelViewChoice view, bool animationsOn = true)
        {
            View = view;
            _motion = new LinuxMotion(() => animationsOn, () => TimeSpan.FromMilliseconds(Now), _ => { });
            Panel = Build(view, _motion);
            Panel.ViewChosen += Rebuild;
        }

        public PanelContent Panel { get; }

        public PanelViewChoice View { get; private set; }

        public double Now { get; private set; }

        public static PanelContent Build(PanelViewChoice view, LinuxMotion? motion)
        {
            typeof(PanelShortScreenTests)
                .GetMethod("UseRealFonts", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, null);

            var panel = new PanelContent(new LinuxPanelTheme(light: false));
            if (motion is not null)
            {
                panel.Motion = motion;
            }

            Populate(panel, view);
            PanelSampleRenderer.LayOut(panel);
            return panel;
        }

        public void Rebuild(PanelViewChoice view)
        {
            View = view;
            Populate(Panel, view);
            PanelSampleRenderer.LayOut(Panel);
        }

        /// <summary>Presses the segment that is not on.</summary>
        public void Press() => Panel.GetVisualDescendants().OfType<RadioButton>().ElementAt(View.Measure == PanelMeasure.Output ? 1 : 0)
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));

        /// <summary>Presses the flip tag.</summary>
        public void Flip()
        {
            var label = View.Face == PanelFace.Charts ? TokenText.BreakdownFlipLabel : TokenText.ChartsFlipLabel;
            Panel.GetVisualDescendants().OfType<Button>().Single(b => b is not RadioButton && Equals(b.Content, label))
                .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        }

        public void FrameAt(double ms)
        {
            Now = ms;
            _motion.Tick();

            // All of it: the offscreen layout does not pass a child's new height up to its parents.
            foreach (var control in Panel.GetVisualDescendants().OfType<Layoutable>())
            {
                control.InvalidateMeasure();
            }

            PanelSampleRenderer.LayOut(Panel);
        }

        public void Rest()
        {
            for (var frames = 0; _motion.Running && frames < 500; frames++)
            {
                FrameAt(Now + 16);
            }

            Assert.False(_motion.Running);
            FrameAt(Now);
        }

        /// <summary>Runs every motion out and compares the panel, part for part, with one built straight into <paramref name="view"/>.</summary>
        public void RestsAs(PanelViewChoice view)
        {
            Rest();
            Lands(view);
        }

        /// <summary>Nothing is moving, and the panel is one built straight into <paramref name="view"/>.</summary>
        public void Lands(PanelViewChoice view)
        {
            Assert.False(_motion.Running);
            Assert.Equal(view, View);
            Assert.Equal(Parts(Build(view, null)), Parts(Panel));
        }

        private static void Populate(PanelContent panel, PanelViewChoice view)
        {
            var state = Typical;
            panel.Populate(state.Snapshot, Tilted, state.Account, state.Plan, state.Scope,
                SampleStates.Now, state.Boost, SampleStates.Zone, state.CachedUsage, view);
        }
    }
}
