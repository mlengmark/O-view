using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using OView.App.Rendering;
using OView.Presentation.Panel;
using static OView.Linux.Panel.PanelPrimitives;
using Path = Avalonia.Controls.Shapes.Path;

namespace OView.Linux.Panel;

/// <summary>
/// One of the charts face's two doughnuts: a ring of sections clockwise from the top in the
/// legend's order, the window's total in its centre and the window's name under it.
///
/// <para><b>A section is a stroked arc of its own</b>, so each has its own hover card and the
/// pointer finds nothing in the hole. Every arc's box is the whole ring's, which is what a card
/// opening to the left is placed against.</para>
///
/// <para><b>It moves outside the tree.</b> The panel is rebuilt on every press, so how far the sweep
/// and the move between measures have got is kept here, and a ring built midway draws that frame.</para>
/// </summary>
/// <param name="cardOpensLeft">True for the doughnut on the right, whose cards would otherwise cross the panel's edge.</param>
internal sealed class PanelDoughnut(LinuxPanelTheme theme, bool cardOpensLeft)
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

    /// <summary>The greys <see cref="PanelPalette"/> states; a model past the last takes it again.</summary>
    private const int TailGreys = 4;

    private static readonly double Circumference = 2 * Math.PI * Radius;

    private readonly PanelHoverCard _cards = new(theme);

    /// <summary>The sections' way to the other measure, and how much of the ring the sweep has reached, each 0 to 1.</summary>
    private MotionValue _move = null!, _reached = null!;

    /// <summary>
    /// The sections on the ring, by model id because the two measures can rank the models
    /// differently. One the new measure has no share for is here with no length until it has gone.
    /// </summary>
    private List<(string Id, Path Arc, Section Resting)> _sections = [];

    /// <summary>Where each section was when the move began.</summary>
    private Dictionary<string, Section> _from = [];

    private Canvas _ring = new();

    private Path? _cover;

    /// <summary>A section's start and length along the ring, clockwise from the top, and its colour.</summary>
    private readonly record struct Section(double StartDip, double LengthDip, IBrush Brush);

    /// <summary>Moves the ring on <paramref name="motion"/>, from rest.</summary>
    public void Use(LinuxMotion motion)
    {
        _move = motion.Value(1, ShowMove);
        _reached = motion.Value(1, ShowSweep);
    }

    /// <summary>Puts the ring at rest at once.</summary>
    public void Settle()
    {
        _move.Set(1);
        _reached.Set(1);
    }

    /// <summary>The colour a model wears: the same in the legend, the table, its sections and its card.</summary>
    public static IBrush Swatch(LinuxPanelTheme theme, int slot, int greyStep) =>
        theme[slot >= 0 ? $"Series{slot + 1}" : $"SeriesTail{Math.Min(greyStep + 1, TailGreys)}"];

    /// <param name="view">The ring's total, caption and sections.</param>
    /// <param name="legend">The legend's entries, which say each section's name and colour.</param>
    /// <param name="moveFromShown">
    /// True for the other measure's figures: every section moves from where the last ring's is on
    /// screen. False starts nothing: the ring is drawn where the last one had got to, at rest or not.
    /// </param>
    public StackPanel Build(PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend, bool moveFromShown)
    {
        var ring = BuildRing(view, legend, moveFromShown);

        // Not hit-testable: the middle of the ring is not part of any section.
        var centre = new StackPanel { VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
        centre.Children.Add(CentreLine(view.Total, PanelMetrics.DoughnutCentreTotalFontSize, "TextPrimary", FontWeight.SemiBold));
        centre.Children.Add(CentreLine(view.Unit, PanelMetrics.DoughnutCentreUnitFontSize, "TextMuted", FontWeight.Normal));

        var layers = new Grid { Width = SizeDip, Height = SizeDip };
        layers.Children.Add(ring);
        layers.Children.Add(centre);

        var caption = Caption(view.Caption, PanelMetrics.DoughnutLabelFontSize, theme["TextMuted"]);
        caption.HorizontalAlignment = HorizontalAlignment.Center;
        caption.Margin = new Thickness(caption.Margin.Left, CaptionGapDip, 0, 0);

        var doughnut = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        doughnut.Children.Add(layers);
        doughnut.Children.Add(caption);
        return doughnut;
    }

    private Canvas BuildRing(PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend, bool moveFromShown)
    {
        // An empty ring has nothing to move from or to.
        var empty = view.Sections.Count == 0;
        var moves = moveFromShown && !empty && _sections.Count > 0;
        if (moves)
        {
            _from = _sections.ToDictionary(s => s.Id, s => Now(s.Id, s.Resting, _move.Current), StringComparer.OrdinalIgnoreCase);
        }
        else if (empty || _sections.Count == 0)
        {
            _move.Set(1);
        }

        _ring = new Canvas { Width = SizeDip, Height = SizeDip };
        _cover = null;
        _sections = [.. Sections(view, legend)];
        if (moves || _move.InFlight)
        {
            _sections.AddRange(_from
                .Where(old => old.Value.LengthDip > 0 && !_sections.Exists(s => string.Equals(s.Id, old.Key, StringComparison.OrdinalIgnoreCase)))
                .Select(old => (old.Key, NewArc(null, old.Value.Brush), old.Value with { LengthDip = 0 }))
                .ToList());
        }

        // A window with no usage has no sections, and an empty ring holds its place in the row.
        _ring.Children.AddRange(empty ? [NewArc(WholeRing(), theme["BarTrack"])] : _sections.Select(s => s.Arc));

        if (moves)
        {
            _move.Set(0);
            _move.To(1, PanelMotion.Ms(PanelMotion.DoughnutMeasureSwitchBaseMs), PanelMotion.Decelerate);
        }

        ShowMove(_move.Current);
        ShowSweep(_reached.Current);
        return _ring;
    }

    /// <summary>
    /// A section <paramref name="travel"/> of the way to <paramref name="rest"/>, in its new colour
    /// from the start, as the legend is. One the old measure had no share for grows in its place.
    /// </summary>
    private Section Now(string id, Section rest, double travel)
    {
        if (travel >= 1)
        {
            return rest;
        }

        var from = _from.GetValueOrDefault(id, rest with { LengthDip = 0 });
        return rest with
        {
            StartDip = from.StartDip + (rest.StartDip - from.StartDip) * travel,
            LengthDip = from.LengthDip + (rest.LengthDip - from.LengthDip) * travel,
        };
    }

    private void ShowMove(double travel)
    {
        if (travel >= 1)
        {
            _ring.Children.RemoveAll(_sections.Where(s => s.Resting.LengthDip <= 0).Select(s => s.Arc));
            _sections.RemoveAll(s => s.Resting.LengthDip <= 0);
        }

        foreach (var (id, arc, rest) in _sections)
        {
            var now = Now(id, rest, travel);
            arc.Data = now.LengthDip switch
            {
                <= 0 => null,
                var length when length >= Circumference => WholeRing(),
                var length => Arc(now.StartDip, length),
            };
        }
    }

    /// <summary>
    /// The ring fills as one clockwise sweep from the top, after <paramref name="delayMs"/>. A cover
    /// in the panel's colour lies over the part not yet reached and shrinks back along the ring, so
    /// each section appears as the sweep passes it. The cover takes no pointer, so every section's
    /// card answers throughout, and it is gone once the sweep lands.
    /// </summary>
    public void Sweep(double delayMs)
    {
        _move.Set(1);
        _reached.Set(0);
        _reached.To(1, PanelMotion.Ms(PanelMotion.DoughnutSweepBaseMs), PanelMotion.Decelerate, delayMs: delayMs);
    }

    /// <summary>The cover for a sweep that has reached <paramref name="reached"/>. An empty ring has nothing to sweep in.</summary>
    private void ShowSweep(double reached)
    {
        if (reached >= 1 || _sections.Count == 0)
        {
            if (_cover is { } done)
            {
                _ring.Children.Remove(done);
                _cover = null;
            }

            return;
        }

        if (_cover is null)
        {
            _cover = NewArc(null, theme["PanelBg"]);
            _cover.StrokeThickness = CoverStrokeDip;
            _cover.IsHitTestVisible = false;
            _ring.Children.Add(_cover);
        }

        _cover.Data = CoverAt(reached);
    }

    /// <summary>The sweep's cover: a little wider than the ring, so it leaves no fringe either side.</summary>
    private const double CoverStrokeDip = PanelMetrics.DoughnutStrokeDip + 2;

    /// <summary>What is still covered once the sweep has reached <paramref name="reached"/> of the ring.</summary>
    private static Geometry? CoverAt(double reached) => reached switch
    {
        <= 0 => WholeRing(),
        >= 1 => null,
        _ => Arc(Circumference * reached, Circumference * (1 - reached)),
    };

    private IEnumerable<(string Id, Path Arc, Section Resting)> Sections(
        PanelModelDoughnutView view, IReadOnlyList<PanelModelLegendEntryView> legend)
    {
        // A sliver takes the least room a section can have, and the larger sections give that
        // room up in proportion, so every section keeps its gap however small its neighbour is.
        var least = MinSectionDip + PanelMetrics.DoughnutSectionGapDip;
        bool IsSliver(PanelModelSectionView s) => s.Share * Circumference < least;
        var larger = view.Sections.Where(s => !IsSliver(s)).Sum(s => s.Share * Circumference);
        var scale = (Circumference - least * view.Sections.Count(IsSliver)) / larger;

        var along = 0.0;
        foreach (var section in view.Sections)
        {
            var span = IsSliver(section) ? least : section.Share * Circumference * scale;
            var model = legend[section.Row];
            var swatch = Swatch(theme, model.Slot, model.GreyStep);

            var arc = NewArc(null, swatch);
            ToolTip.SetTip(arc, _cards.ModelFigure(model.Name, swatch, section.Figure, section.ShareLine, section.ValueLine));
            if (cardOpensLeft)
            {
                ToolTip.SetPlacement(arc, PlacementMode.Left);
            }

            // The only section is the whole ring, with no neighbour to leave a gap for.
            var length = view.Sections.Count == 1 ? Circumference : span - PanelMetrics.DoughnutSectionGapDip;
            yield return (model.Id, arc, new Section(along, length, swatch));
            along += span;
        }
    }

    private TextBlock CentreLine(string text, double size, string brush, FontWeight weight)
    {
        var line = Text(text, size, theme[brush], weight);
        line.TextWrapping = TextWrapping.NoWrap;
        line.HorizontalAlignment = HorizontalAlignment.Center;
        line.FontFeatures = [new FontFeature { Tag = "tnum" }];
        return line;
    }

    private static Path NewArc(Geometry? geometry, IBrush brush) => new()
    {
        Width = SizeDip,
        Height = SizeDip,
        Data = geometry,
        Stroke = brush,
        StrokeThickness = PanelMetrics.DoughnutStrokeDip,
    };

    private static EllipseGeometry WholeRing() =>
        new() { Center = new Point(Centre, Centre), RadiusX = Radius, RadiusY = Radius };

    /// <summary>An arc of the ring, both ends measured along it from the top, clockwise.</summary>
    private static PathGeometry Arc(double startDip, double lengthDip)
    {
        var arc = new ArcSegment
        {
            Point = PointAt(startDip + lengthDip), Size = new Size(Radius, Radius),
            IsLargeArc = lengthDip > Circumference / 2, SweepDirection = SweepDirection.Clockwise,
        };

        var figure = new PathFigure { StartPoint = PointAt(startDip), IsClosed = false, Segments = [arc] };
        return new PathGeometry { Figures = [figure] };
    }

    private static Point PointAt(double along) =>
        new(Centre + Radius * Math.Sin(along / Radius), Centre - Radius * Math.Cos(along / Radius));
}
