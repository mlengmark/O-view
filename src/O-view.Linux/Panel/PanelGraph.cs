using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using OView.App.Rendering;
using OView.Presentation.Panel;

namespace OView.Linux.Panel;

/// <summary>
/// The 31-day chart (<see cref="PanelLocalChartView"/>): a bar per day from a baseline hairline,
/// the busier the day the stronger its blue and today in the accent, a dashed hairline at each
/// week start with its date written across, <c>today</c> at the right-hand end, and a hover card
/// on each bar.
///
/// <para>Every height, date and card line arrives built; this places them.</para>
/// </summary>
internal sealed class PanelGraph(LinuxPanelTheme theme)
{
    /// <summary>Room left above the tallest bar, so it does not stand against the line above it.</summary>
    private const double HeadroomDip = 4;

    /// <summary>A week's date starts this far right of its line, so the two do not touch.</summary>
    private const double WeekLabelGapDip = 3;

    /// <summary>From the top of the axis band to the top of its text.</summary>
    private const double AxisLabelTopDip = 2;

    /// <summary>How far in from the right edge <c>today</c> ends.</summary>
    private const double TodayLabelInsetDip = 2;

    /// <summary>The smallest gap a week's date may leave before <c>today</c>.</summary>
    private const double AxisLabelClearanceDip = 6;

    /// <summary>The bars' width below which they would stop reading as bars.</summary>
    private const double MinBarWidthDip = 2;

    private readonly LinuxPanelTheme _theme = theme;

    private static readonly double RiseMs = PanelMotion.Ms(PanelMotion.ChartBarRiseBaseMs);

    /// <summary>
    /// The bars' way to the other measure, 0 to 1, and the clock their rise reads. Both are kept
    /// here, outside the tree, so a chart rebuilt midway draws the frame the last one had got to.
    /// </summary>
    private MotionValue _move = null!, _rise = null!;

    private Func<int, double> _startMs = PanelMotion.ChartBarStartMs;

    /// <summary>Each day's bar as it was when the move began, its rise left out because that runs on.</summary>
    private Dictionary<int, BarLook> _from = [];

    /// <summary>The chart last built, which the next build's bars move on from.</summary>
    private ChartSurface? _shown;

    /// <summary>How tall a bar is and what colour.</summary>
    private readonly record struct BarLook(double Height, Color Shade);

    /// <summary>Moves the bars on <paramref name="motion"/>, from rest.</summary>
    public void Use(LinuxMotion motion)
    {
        _move = motion.Value(1, _ => Draw());
        _rise = motion.Value(MotionValue.ClockAtRestMs, _ => Draw());
    }

    /// <summary>Puts the bars at rest at once.</summary>
    public void Settle()
    {
        _move.Set(1);
        _rise.Set(MotionValue.ClockAtRestMs);
    }

    /// <summary>
    /// The chart, or null when there are no days to draw.
    ///
    /// <para><b>A day with no bar draws nothing at all</b>, no zero-height stand-in, because a
    /// flat bar claims a measured day of no usage on a day that was never measured (rule 6). Its
    /// slot stays, so the week lines over it still line up.</para>
    /// </summary>
    /// <param name="moveFromShown">
    /// True for the other measure's figures: every bar moves together from the height and the
    /// shade the last chart's has on screen, so a second press turns them round where they are.
    /// False starts nothing: the bars stand where the last chart's had got to, at rest or not.
    /// </param>
    public Control? Chart(PanelLocalChartView chart, PanelDensity density, bool moveFromShown = false)
    {
        var previous = _shown;
        _shown = null;
        if (previous is not null && previous.Columns != chart.Columns.Count)
        {
            // Another span of days: no bar has one to carry on from.
            _move.Set(1);
            previous = null;
        }

        if (chart.Columns.Count == 0)
        {
            return null;
        }

        // A whole number of pixels, so the baseline hairline at its foot stays one crisp row. The
        // axis band below it is NOT scaled: it holds text, and text does not shrink with the
        // spacing.
        var barArea = Math.Round(PanelMetrics.ChartHeightDip * density.GraphScale);

        var moves = moveFromShown && previous is not null;
        if (moves)
        {
            _from = previous!.Looks(_from, _move.Current);
        }

        _shown = new ChartSurface(_theme, chart, barArea, moves || _move.InFlight ? _from : []);
        if (moves)
        {
            _move.Set(0);
            _move.To(1, PanelMotion.Ms(PanelMotion.ChartSeriesSwitchBaseMs), PanelMotion.Decelerate);
        }

        Draw();
        return _shown;
    }

    /// <summary>
    /// The last chart's bars rise from the baseline, each <paramref name="startMs"/> of its turn
    /// after the start, counting only the days that have a bar, as the Windows chart does.
    /// </summary>
    public void Rise(Func<int, double> startMs)
    {
        if (_shown is { } chart)
        {
            _startMs = startMs;
            _move.Set(1);
            _rise.Set(0);
            _rise.Count(startMs(Math.Max(0, chart.Bars - 1)) + RiseMs);
        }
    }

    /// <summary>Puts the move's and the rise's frame on the bars.</summary>
    private void Draw()
    {
        if (_shown is { } chart && _move is { } move && _rise is { } rise)
        {
            chart.Draw(_from, move.Current, i => PanelMotion.Decelerate.ValueAt((rise.Current - _startMs(i)) / RiseMs));
        }
    }

    /// <summary>
    /// The marks, placed against whatever width the panel's column turns out to be.
    ///
    /// <para><b>Why the placing is in the arrange.</b> Nothing has a width to divide when the
    /// panel is built, and the column is not one width: the compact density's padding widens it,
    /// and the scroll bar, which arrives after the build, narrows it. A fixed 368 would cross the
    /// panel's edge at the first of those it was too wide for. The arrange is the one moment the
    /// true width is known, it costs no rebuild when the width moves, and it runs in the
    /// offscreen renders as well, which lay the tree out by hand.</para>
    /// </summary>
    private sealed class ChartSurface : Avalonia.Controls.Panel
    {
        private readonly int _columns;
        private readonly double _barArea;
        private readonly Border _baseline;

        /// <summary>Each bar, its card and column, and how it looks at rest. One the new measure has no bar for has no card and no height.</summary>
        private readonly List<(Border Bar, Border? Card, int Column, BarLook Resting)> _bars = [];

        /// <summary>The height each bar is drawn at, by its place in <see cref="_bars"/>.</summary>
        private double[] _heights = [];
        private readonly List<(Border Line, TextBlock Date, int Column)> _weeks = [];
        private readonly TextBlock _today;

        public ChartSurface(LinuxPanelTheme theme, PanelLocalChartView chart, double barArea, Dictionary<int, BarLook> from)
        {
            _columns = chart.Columns.Count;
            _barArea = barArea;

            _baseline = Hairline(theme["PanelBorder"]);
            Children.Add(_baseline);
            AddBars(theme, chart.Columns, from);

            // After the bars, so they sit above them: a Panel paints in child order, and a week
            // line overdrawn by every bar it crosses is missing exactly where usage is heaviest.
            var weekLine = WeekLineBrush(theme);
            foreach (var mark in chart.WeekMarks)
            {
                var line = Hairline(weekLine);
                var date = AxisLabel(mark.DateLabel, theme["TextMuted"]);
                Children.Add(line);
                Children.Add(date);
                _weeks.Add((line, date, mark.Column));
            }

            _today = AxisLabel(chart.TodayLabel, theme["AccentInk"]);
            Children.Add(_today);
        }

        private void AddBars(LinuxPanelTheme theme, IReadOnlyList<PanelGraphColumnView> columns, Dictionary<int, BarLook> from)
        {
            var cards = new PanelHoverCard(theme);
            var last = columns.Count - 1;

            for (var i = 0; i <= last; i++)
            {
                var column = columns[i];
                var leaves = !column.HasBar && from.TryGetValue(i, out var left) && left.Height > 0;
                if (!column.HasBar && !leaves)
                {
                    continue;
                }

                var bar = new Border
                {
                    CornerRadius = new CornerRadius(PanelMetrics.ChartBarRadiusDip),

                    // At its true fractional place: a slot is rarely a whole number, and
                    // rounding each bar's edges to whole pixels leaves the 31 gaps visibly uneven.
                    UseLayoutRounding = false,
                };
                Children.Add(bar);
                if (leaves)
                {
                    bar.IsHitTestVisible = false;
                    _bars.Add((bar, null, i, from[i] with { Height = 0 }));
                    continue;
                }

                var card = cards.Figure(column.CardFigure, column.CardCaption);
                ToolTip.SetTip(bar, card);

                // Each day by how much it used, except today's, whose accent says which day it is.
                var shade = i == last
                    ? ((ISolidColorBrush)theme["AccentBg"]).Color
                    : Color.Parse(BarShade.Hex(column.Shade, theme.IsLight));
                var height = Math.Max(PanelMetrics.GraphMinBarHeightDip, (_barArea - HeadroomDip) * column.Height);
                _bars.Add((bar, card, i, new BarLook(height, shade)));
            }
        }

        /// <summary>How many days the chart spans, bars or not.</summary>
        public int Columns => _columns;

        /// <summary>How many bars the chart has.</summary>
        public int Bars => _bars.Count;

        /// <summary>Each day's bar <paramref name="travel"/> of the way from <paramref name="from"/> to rest.</summary>
        public Dictionary<int, BarLook> Looks(Dictionary<int, BarLook> from, double travel) =>
            _bars.ToDictionary(b => b.Column, b => Look(b.Column, b.Resting, from, travel));

        /// <summary>A day that had no bar grows from the baseline in its own shade, as it does on Windows.</summary>
        private static BarLook Look(int column, BarLook rest, Dictionary<int, BarLook> from, double travel)
        {
            if (travel >= 1)
            {
                return rest;
            }

            var (height, shade) = from.GetValueOrDefault(column, rest with { Height = 0 });
            byte Channel(byte a, byte b) => (byte)Math.Round(a + (b - a) * travel);
            return new BarLook(
                height + (rest.Height - height) * travel,
                Color.FromRgb(Channel(shade.R, rest.Shade.R), Channel(shade.G, rest.Shade.G), Channel(shade.B, rest.Shade.B)));
        }

        /// <summary>
        /// Draws each bar <paramref name="travel"/> of the way from <paramref name="from"/>, and
        /// <paramref name="risen"/> of the way up, asked by the bar's place in the row.
        /// </summary>
        public void Draw(Dictionary<int, BarLook> from, double travel, Func<int, double> risen)
        {
            // A day with no bar draws nothing at all, so one that has shrunk away goes.
            if (travel >= 1 && _bars.Any(b => b.Card is null))
            {
                Children.RemoveAll(_bars.Where(b => b.Card is null).Select(b => b.Bar));
                _bars.RemoveAll(b => b.Card is null);
            }

            _heights = new double[_bars.Count];
            for (var i = 0; i < _bars.Count; i++)
            {
                var (bar, _, column, rest) = _bars[i];
                var look = Look(column, rest, from, travel);
                _heights[i] = look.Height * risen(i);
                if ((bar.Background as ISolidColorBrush)?.Color != look.Shade)
                {
                    bar.Background = new SolidColorBrush(look.Shade);
                }
            }

            InvalidateArrange();
        }

        /// <summary>Asks for its height and no width: the column it is arranged in decides that.</summary>
        protected override Size MeasureOverride(Size availableSize)
        {
            foreach (var child in Children)
            {
                child.Measure(Size.Infinity);
            }

            return new Size(0, _barArea + PanelMetrics.ChartAxisBandDip);
        }

        protected override Size ArrangeOverride(Size finalSize)
        {
            var width = finalSize.Width;
            var slot = width / _columns;

            _baseline.Arrange(new Rect(0, _barArea, width, 1));

            for (var i = 0; i < _bars.Count; i++)
            {
                var (bar, card, column, _) = _bars[i];
                var height = _heights[i];
                var box = new Rect(
                    column * slot + PanelMetrics.ChartBarInsetDip,
                    _barArea - height,
                    Math.Max(MinBarWidthDip, slot - 2 * PanelMetrics.ChartBarInsetDip),
                    height);
                bar.Arrange(box);
                if (card is null)
                {
                    continue;
                }

                // At the pointer while the card has room right of the bar, otherwise beside the bar
                // on its left: the chart spans the panel, so a late day's card would run past its
                // edge. At the pointer it opens upwards, because the chart stands at the panel's foot
                // and a card below a short bar would run past that. Only where it opens is set here,
                // which needs no layout pass.
                var size = PanelHoverCard.NaturalSize(card);
                if (box.Right + ToolTip.GetHorizontalOffset(bar) + size.Width <= width)
                {
                    ToolTip.SetPlacement(bar, PlacementMode.Pointer);
                    ToolTip.SetVerticalOffset(bar, -size.Height - PanelHoverCard.GapDip);
                }
                else
                {
                    ToolTip.SetPlacement(bar, PlacementMode.Left);
                    bar.ClearValue(ToolTip.VerticalOffsetProperty);
                }
            }

            var top = _barArea + AxisLabelTopDip;
            var todayLeft = width - TodayLabelInsetDip - _today.DesiredSize.Width;
            _today.Arrange(new Rect(new Point(todayLeft, top), _today.DesiredSize));

            foreach (var (line, date, column) in _weeks)
            {
                var x = column * slot;
                line.Arrange(new Rect(x, 0, 1, _barArea));

                // A Monday among the last few days keeps its line and drops its date, rather
                // than running into today or past the panel's edge. Dropped by opacity, which only
                // repaints: IsVisible would invalidate the layout from inside this arrange.
                var left = x + WeekLabelGapDip;
                var fits = left + date.DesiredSize.Width <= todayLeft - AxisLabelClearanceDip;
                date.Opacity = fits ? 1 : 0;
                date.Arrange(fits ? new Rect(new Point(left, top), date.DesiredSize) : default);
            }

            return finalSize;
        }

        /// <summary>
        /// The week lines' dash, as a fill that repeats down the line. A dashed stroke is laid
        /// along the line's true place, which is rarely a whole pixel, and spreads over two; this
        /// leaves the line the rounded one-pixel box every hairline here is.
        /// </summary>
        private static LinearGradientBrush WeekLineBrush(LinuxPanelTheme theme)
        {
            const double period = PanelMetrics.ChartWeekLineDashOnDip + PanelMetrics.ChartWeekLineDashOffDip;
            const double on = PanelMetrics.ChartWeekLineDashOnDip / period;

            var line = ((ISolidColorBrush)theme["PanelBorder"]).Color;
            var gap = Color.FromArgb(0, line.R, line.G, line.B);
            return new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Absolute),
                EndPoint = new RelativePoint(0, period, RelativeUnit.Absolute),
                SpreadMethod = GradientSpreadMethod.Repeat,
                Opacity = PanelMetrics.ChartWeekLineOpacity,
                GradientStops = [new(line, 0), new(line, on), new(gap, on), new(gap, 1)],
            };
        }

        /// <summary>Layout rounding, left on, is what keeps a line at a fractional x to one crisp column.</summary>
        private static Border Hairline(IBrush fill) => new()
        {
            Background = fill,

            // A week line crosses bars, and each bar has a hover card of its own to answer.
            IsHitTestVisible = false,
        };

        private static TextBlock AxisLabel(string text, IBrush brush) => new()
        {
            Text = text,
            FontSize = PanelMetrics.ChartWeekLabelFontSize,
            Foreground = brush,
            IsHitTestVisible = false,
        };
    }
}
