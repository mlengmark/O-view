using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using OView.App.Rendering;
using OView.Presentation.Panel;
using Brush = System.Windows.Media.Brush;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Path = System.Windows.Shapes.Path;
using Point = System.Windows.Point;
using Shape = System.Windows.Shapes.Shape;
using Size = System.Windows.Size;

namespace OView.Tray.Popup;

/// <summary>
/// One of the charts face's two doughnuts: a ring of sections clockwise from the top in the
/// table's order, the window's total in its centre and the window's name under it.
///
/// <para><b>A section is a stroked arc of its own</b> (<see cref="RingSection"/>) rather than a dash on one ellipse, so each
/// has its own hit area and its own hover card, and the pointer finds nothing in the hole.</para>
/// </summary>
/// <param name="owner">Where the palette and the cards resolve from.</param>
/// <param name="cardOpensLeft">True for the doughnut on the right, whose cards would otherwise cross the panel's edge.</param>
internal sealed class PopupDoughnut(FrameworkElement owner, bool cardOpensLeft)
{
    private const double SizeDip = PanelMetrics.DoughnutSizeDip;

    private const double Centre = SizeDip / 2;

    private const double Radius = PanelMetrics.DoughnutRingRadiusDip;

    private const double CaptionGapDip = 4;

    /// <summary>
    /// The least of a ring a section keeps once its gap is taken off, so a model with a sliver of
    /// the window is still there to see and to point at.
    /// </summary>
    private const double MinSectionDip = 0.75;

    /// <summary>The greys <c>PanelPalette</c> states; a model past the last takes it again.</summary>
    private const int TailGreys = 4;

    /// <summary>The sweep's cover: a little wider than the ring, so it leaves no fringe either side.</summary>
    private const double CoverStrokeDip = PanelMetrics.DoughnutStrokeDip + 2;

    /// <summary>
    /// How much longer than the ring the cover's dash and gap are, so the dash meets no edge of
    /// the path: a pattern exactly one ring long would draw a sliver at the join.
    /// </summary>
    private const double CoverDashScale = 1.05;

    private static readonly double Circumference = 2 * Math.PI * Radius;

    private readonly Canvas _ring = new() { Width = SizeDip, Height = SizeDip };

    /// <summary>
    /// The sections by model id. One the other measure gives no share stays here at no length, so
    /// a press that brings it back finds it wherever it has got to.
    /// </summary>
    private readonly Dictionary<string, RingSection> _sections = new(StringComparer.OrdinalIgnoreCase);

    private readonly TextBlock _total = CentreLine(PanelMetrics.DoughnutCentreTotalFontSize, FontWeights.SemiBold);

    private readonly TextBlock _unit = CentreLine(PanelMetrics.DoughnutCentreUnitFontSize, FontWeights.Normal);

    private readonly LetterSpacedText _caption = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        Margin = new Thickness(0, CaptionGapDip, 0, 0),
    };

    /// <summary>The colour a model wears: the same on its sections, in the legend and on its table row.</summary>
    public static Brush Swatch(FrameworkElement owner, int slot, int greyStep) =>
        (Brush)owner.FindResource(slot >= 0 ? $"Series{slot + 1}" : $"SeriesTail{Math.Min(greyStep + 1, TailGreys)}");

    /// <summary>The doughnut with its caption, for the face to place.</summary>
    public FrameworkElement Build()
    {
        Typography.SetNumeralAlignment(_total, FontNumeralAlignment.Tabular);
        TextElement.SetFontSize(_caption, PanelMetrics.DoughnutLabelFontSize);

        // Not hit-testable: the middle of the ring is not part of any section.
        var centre = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        centre.Children.Add(_total);
        centre.Children.Add(_unit);

        var ring = new Grid { Width = SizeDip, Height = SizeDip };
        ring.Children.Add(_ring);
        ring.Children.Add(centre);

        var doughnut = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        doughnut.Children.Add(ring);
        doughnut.Children.Add(_caption);
        return doughnut;
    }

    /// <summary>
    /// The ring fills as one clockwise sweep from the top: a cover in the panel's colour draws
    /// over the sections and retreats along the ring, so each section appears as the sweep passes
    /// it rather than drawing on its own.
    ///
    /// <para>The dash runs from where the sweep has reached to the top, and the offset is all that
    /// moves. Its resting offset is all gap, so the cover paints nothing once the sweep lets go,
    /// and a missed completion can leave nothing hiding the ring.</para>
    /// </summary>
    public void Sweep(double delayMs)
    {
        var sweepMs = PanelMotion.Ms(PanelMotion.DoughnutSweepBaseMs);
        if (_sections.Count == 0 || !PanelMotion.Runs(WpfMotion.AnimationsOn, sweepMs))
        {
            return;
        }

        var dash = Circumference * CoverDashScale / CoverStrokeDip;
        var cover = new Path
        {
            Data = WholeRingFromTop(),
            Stroke = Palette("PanelBg"),
            StrokeThickness = CoverStrokeDip,
            StrokeDashArray = [dash, dash],
            StrokeDashOffset = 2 * dash - Circumference / CoverStrokeDip,
            IsHitTestVisible = false,
        };

        _ring.Children.Add(cover);
        cover.BeginAnimation(Shape.StrokeDashOffsetProperty, WpfMotion.Travel(
            2 * dash, cover.StrokeDashOffset, sweepMs, delayMs));
    }

    /// <summary>The ring at rest, with nothing left moving or sweeping.</summary>
    public void Populate(PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend)
    {
        _ring.Children.Clear();
        _sections.Clear();
        ShowWords(view);

        // A window with no usage has no sections, and an empty ring holds its place in the row.
        if (view.Sections.Count == 0)
        {
            _ring.Children.Add(new Path
            {
                Data = WholeRing(), Stroke = Palette("BarTrack"), StrokeThickness = PanelMetrics.DoughnutStrokeDip,
            });
            return;
        }

        Place(view, legend, (section, start, length) => (section.Start, section.Length) = (start, length));
    }

    /// <summary>
    /// The sections move to the other measure's shares, all together, each from where it is on
    /// screen. <b>A section is followed by its model, not by its place</b>: the measures can rank
    /// the models differently, so one can change places with another, and takes the colour its new
    /// rank gives it at once, as the legend does. A sweep still running carries on over them.
    /// </summary>
    public void MoveTo(PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend)
    {
        var moveMs = PanelMotion.Ms(PanelMotion.DoughnutMeasureSwitchBaseMs);
        Move(view, legend, PanelMotion.Runs(WpfMotion.AnimationsOn, moveMs), (section, start, length) =>
        {
            var (fromStart, fromLength) = (section.Start, section.Length);
            (section.Start, section.Length) = (start, length);
            section.BeginAnimation(RingSection.StartProperty, WpfMotion.Travel(fromStart, start, moveMs));
            section.BeginAnimation(RingSection.LengthProperty, WpfMotion.Travel(fromLength, length, moveMs));
        });
    }

    /// <summary>A frame of <see cref="MoveTo"/>, <paramref name="atMs"/> after the press, for a verification render.</summary>
    public void ApplyPartialMove(PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend, double atMs)
    {
        var travel = PanelMotion.Decelerate.ValueAt(atMs / PanelMotion.Ms(PanelMotion.DoughnutMeasureSwitchBaseMs));
        Move(view, legend, animate: true, (section, start, length) =>
        {
            section.Start += (start - section.Start) * travel;
            section.Length += (length - section.Length) * travel;
        });
    }

    /// <summary>What the ring and its centre show now, mid-move included, for <c>--motion-check</c>.</summary>
    public (string Total, IReadOnlyDictionary<string, (double Start, double Length)> Sections) Readout =>
        (_total.Text, _sections.ToDictionary(s => s.Key, s => (s.Value.Start, s.Value.Length)));

    private void Move(
        PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend, bool animate,
        Action<RingSection, double, double> move)
    {
        // An empty ring has no section to move from or to.
        if (!animate || _sections.Count == 0 || view.Sections.Count == 0)
        {
            Populate(view, legend);
            return;
        }

        ShowWords(view);
        Place(view, legend, move);
    }

    private void ShowWords(PanelModelDoughnutView view)
    {
        _total.Text = view.Total;
        _total.Foreground = Palette("TextPrimary");
        _unit.Text = view.Unit;
        _unit.Foreground = Palette("TextMuted");
        _caption.Text = view.Caption.ToUpperInvariant();
        AutomationProperties.SetName(_caption, view.Caption);
        TextElement.SetForeground(_caption, Palette("TextMuted"));

    }

    /// <summary>Gives every section its colour, its card and, through <paramref name="place"/>, where it belongs on the ring.</summary>
    private void Place(
        PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend, Action<RingSection, double, double> place)
    {
        // A sliver takes the least room a section can have, and the larger sections give that
        // room up in proportion, so every section keeps its gap however small its neighbour is.
        var least = MinSectionDip + PanelMetrics.DoughnutSectionGapDip;
        bool IsSliver(PanelModelSectionView s) => s.Share * Circumference < least;
        var larger = view.Sections.Where(s => !IsSliver(s)).Sum(s => s.Share * Circumference);
        var scale = (Circumference - least * view.Sections.Count(IsSliver)) / larger;

        var along = 0.0;
        var gone = _sections.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var section in view.Sections)
        {
            var span = IsSliver(section) ? least : section.Share * Circumference * scale;
            var model = legend[section.Row];
            var brush = Swatch(owner, model.Slot, model.GreyStep);

            gone.Remove(model.Id);
            if (!_sections.TryGetValue(model.Id, out var arc))
            {
                // Grows in where it belongs, under a sweep's cover if one is still running.
                _sections[model.Id] = arc = new RingSection { Start = along, StrokeThickness = PanelMetrics.DoughnutStrokeDip };
                _ring.Children.Insert(_sections.Count - 1, arc);
            }

            arc.Stroke = brush;
            arc.ToolTip = HoverCard.ModelFigure(owner, model.Name, brush, section.Figure, section.ShareLine, section.ValueLine);
            HoverCard.ApplyTiming(arc);
            if (cardOpensLeft)
            {
                HoverCard.OpenLeftOf(arc, _ring);
            }

            // The only section is the whole ring, with no neighbour to leave a gap for.
            place(arc, along, view.Sections.Count == 1 ? Circumference : span - PanelMetrics.DoughnutSectionGapDip);
            along += span;
        }

        foreach (var id in gone)
        {
            place(_sections[id], _sections[id].Start, 0);
        }
    }

    private static TextBlock CentreLine(double fontSize, FontWeight weight) =>
        new() { FontSize = fontSize, FontWeight = weight, HorizontalAlignment = HorizontalAlignment.Center };

    private static EllipseGeometry WholeRing() => new(new Point(Centre, Centre), Radius, Radius);

    /// <summary>The ring as one figure from the top, clockwise, so a dash along it starts where the sweep does.</summary>
    private static PathGeometry WholeRingFromTop()
    {
        var figure = new PathFigure { StartPoint = PointAt(0) };
        foreach (var along in new[] { Circumference / 2, Circumference })
        {
            figure.Segments.Add(new ArcSegment(
                PointAt(along), new Size(Radius, Radius), 0, isLargeArc: false, SweepDirection.Clockwise, isStroked: true));
        }

        return new PathGeometry([figure]);
    }

    /// <summary>An arc of the ring, both ends measured along it from the top, clockwise.</summary>
    private static PathGeometry Arc(double startDip, double lengthDip)
    {
        var figure = new PathFigure { StartPoint = PointAt(startDip) };
        figure.Segments.Add(new ArcSegment(
            PointAt(startDip + lengthDip), new Size(Radius, Radius), 0,
            isLargeArc: lengthDip > Circumference / 2, SweepDirection.Clockwise, isStroked: true));
        return new PathGeometry([figure]);
    }

    private static Point PointAt(double along) =>
        new(Centre + Radius * Math.Sin(along / Radius), Centre - Radius * Math.Cos(along / Radius));

    private Brush Palette(string key) => (Brush)owner.FindResource(key);

    /// <summary>
    /// One section: an arc from <see cref="Start"/> for <see cref="Length"/>, both measured along
    /// the ring in DIP, as properties so that each can travel and be read back mid-travel.
    /// </summary>
    private sealed class RingSection : Shape
    {
        public static readonly DependencyProperty StartProperty = Along(nameof(Start));

        public static readonly DependencyProperty LengthProperty = Along(nameof(Length));

        public double Start
        {
            get => (double)GetValue(StartProperty);
            set => SetValue(StartProperty, value);
        }

        public double Length
        {
            get => (double)GetValue(LengthProperty);
            set => SetValue(LengthProperty, value);
        }

        /// <summary>A whole ring has no ends for an arc to run between.</summary>
        protected override Geometry DefiningGeometry => Length >= Circumference ? WholeRing() : Arc(Start, Length);

        private static DependencyProperty Along(string name) => DependencyProperty.Register(
            name, typeof(double), typeof(RingSection), new FrameworkPropertyMetadata(
                0.0, FrameworkPropertyMetadataOptions.AffectsMeasure | FrameworkPropertyMetadataOptions.AffectsRender));
    }
}
