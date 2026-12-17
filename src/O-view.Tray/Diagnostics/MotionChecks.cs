using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using OView.App.Rendering;
using OView.Core.Models;
using OView.Presentation.Panel;
using OView.Presentation.Samples;
using OView.Tray.Popup;

namespace OView.Tray.Diagnostics;

/// <summary>
/// <c>--motion-check</c>: turns the panel's local block over and folds the menu's threshold
/// list on real windows, each to its end, and then clicks a second time while the first
/// transition is still running.
///
/// <para>What a still cannot show, and a single click cannot catch, is a transition that does
/// not finish or finishes in the wrong place. This app has shipped a missed completion once
/// (<see cref="FlyoutAnimation"/>), and the two surfaces here answer a second click by turning
/// round from where they are rather than by snapping to an end, which is a state machine with
/// four ways to end up in the wrong state. So each surface is driven through: open, close, a
/// click reversing an opening, and a click reversing a closing, and the state it rests in is read
/// every time.</para>
///
/// <para>Then the presses that mix the two controls (<see cref="AddPresses"/>), and the colour of
/// every bar at rest.</para>
///
/// <para>Driven by one-shot timers at <see cref="DispatcherPriority.Send"/> and by raising
/// <c>Click</c> directly. A sampler on <c>CompositionTarget.Rendering</c> and a click through an
/// automation peer both land late and in bursts while an animation runs, which is the opposite
/// of a click meant for the middle of one. Every wait is a figure from
/// <see cref="PanelMotion"/>, so a retuned pace retunes the check with it.</para>
/// </summary>
internal static class MotionChecks
{
    /// <summary>
    /// How long a transition is given to come to rest, as a multiple of its own length. Both
    /// surfaces have a guard that settles them 150 ms after their last animation, so twice the
    /// length is past it at any pace, and a surface still moving then is stuck.
    /// </summary>
    private const double SettleBudget = 2;

    /// <summary>
    /// Where in an opening the second click lands. Half way: the curve has done most of its work
    /// by then and the click still finds everything moving.
    /// </summary>
    private const double ReverseOpeningAt = 0.5;

    /// <summary>
    /// Where in a closing the second click lands. Later than half, because the accelerating
    /// curve barely moves in its first half and a click there would find it where it started.
    /// </summary>
    private const double ReverseClosingAt = 0.75;

    /// <summary>The half turn the list's chevron makes between its rests.</summary>
    private const double OpenTurnDegrees = 180;

    private const double TurnToleranceDegrees = 0.5;

    /// <summary>
    /// How long after a second click its faces are read again: past the next rendered frame, since
    /// a read in the click's own turn returns the base value rather than what is on screen.
    /// </summary>
    private const double ContinuationProbeMs = 60;

    /// <summary>
    /// How far a face may have moved by <see cref="ContinuationProbeMs"/>: the most the fades can
    /// travel in that time. A face that snapped to an end moves much further.
    /// </summary>
    private const double ContinuationToleranceOpacity = 0.2;

    /// <summary>
    /// One surface the check drives: how to click it, whether it is mid-transition, and how it
    /// reads when it should be at rest open or closed. <c>Misses</c> returns null when it is,
    /// and otherwise what is wrong. <c>Opacities</c> are the faces a second click must carry on
    /// from, for a surface whose claim is that it does.
    /// </summary>
    private sealed record Surface(
        string Name, Action Click, Func<bool> InFlight, Func<bool, string?> Misses,
        double OpenMs, double CloseMs, double SettleMs, Func<double[]>? Opacities = null);

    public static void Run(string path, Action shutdown)
    {
        var report = new StringBuilder();

        // Without animations nothing is ever in flight, so every second click would report that
        // it missed. Say so instead of failing for a reason that is the machine's setting.
        if (!WpfMotion.AnimationsOn)
        {
            report.AppendLine("motion check NOT RUN, Windows' \"animate controls and elements\" setting is off.");
            report.AppendLine("With it off every transition ends at once, so there is no mid-flight to click in.");
            report.AppendLine();
            report.AppendLine("RESULT: NOT RUN");
            File.WriteAllText(path, report.ToString());
            shutdown();
            return;
        }

        var windows = new List<Window>();
        var failures = 0;
        var queue = new Queue<(double DelayMs, Action Do)>();

        void Add(Surface surface)
        {
            foreach (var (label, clicksAtMs, expectOpen) in Script(surface))
            {
                bool? midFlight = null;
                string? jumped = null;
                queue.Enqueue((0, surface.Click));
                if (clicksAtMs is { } secondAt)
                {
                    double[]? before = null;
                    queue.Enqueue((secondAt, () =>
                    {
                        midFlight = surface.InFlight();
                        before = surface.Opacities?.Invoke();
                        surface.Click();
                    }));

                    if (surface.Opacities is { } opacities)
                    {
                        queue.Enqueue((ContinuationProbeMs, () => jumped = ContinuationMiss(before!, opacities())));
                    }
                }

                queue.Enqueue((surface.SettleMs, () =>
                {
                    var miss = jumped ?? surface.Misses(expectOpen);
                    var why = miss
                              ?? (midFlight == false ? "the second click found it already at rest, so it proved nothing" : null);
                    failures += why is null ? 0 : 1;
                    report.AppendLine(
                        $"{surface.Name,-5} {label,-24} second click mid-flight: " +
                        $"{(midFlight is null ? "n/a" : midFlight.Value ? "yes" : "NO"),-3} " +
                        $"expected {(expectOpen ? "open  " : "closed")} " +
                        (why is null ? "ok" : $"FAIL, {why}"));
                }));
            }
        }

        void Finish(Exception? error)
        {
            foreach (var window in windows)
            {
                window.Close();
            }

            if (error is not null)
            {
                failures++;
                report.AppendLine($"threw: {error}");
            }

            report.AppendLine();
            report.AppendLine($"RESULT: {(failures == 0 ? "PASS" : "FAIL")}");
            File.WriteAllText(path, report.ToString());
            shutdown();
        }

        try
        {
            Add(BlockSurface(windows, out _));
            AddPresses(queue, windows, (label, miss) =>
            {
                failures += miss is null ? 0 : 1;
                report.AppendLine($"block {label,-58} {(miss is null ? "ok" : $"FAIL, {miss}")}");
            });

            // The menu opens only when its turn comes, and is given its own entrance to finish
            // before the list is touched: a fold started under an arriving surface is two
            // transitions, and this check is about one.
            var menu = new MenuWindow { PinForVerification = true };
            queue.Enqueue((0, () => menu.ShowDocked(new MenuWindow.MenuState(
                RunAtStartup: true,
                NotifyOnThreshold: true,
                ThresholdPercent: 70,
                UpdateAutomatically: true,
                CanUpdateAutomatically: true,
                Version: "motion-check"))));
            queue.Enqueue((SettleBudget * PanelMotion.Ms(PanelMotion.SurfaceOpenBaseMs), () => { }));
            Add(ListSurface(menu));
            queue.Enqueue((0, () => menu.DismissNow()));
        }
        catch (Exception ex)
        {
            Finish(ex);
            return;
        }

        Drive(queue, Finish);
    }

    /// <summary>
    /// Runs the steps in order, each after its own delay, on one-shot timers at
    /// <see cref="DispatcherPriority.Send"/>. A step that throws ends the run with the exception.
    /// </summary>
    internal static void Drive(Queue<(double DelayMs, Action Do)> queue, Action<Exception?> finished)
    {
        void Next()
        {
            if (queue.Count == 0)
            {
                finished(null);
                return;
            }

            var (delayMs, step) = queue.Dequeue();
            var timer = new DispatcherTimer(DispatcherPriority.Send)
            {
                Interval = TimeSpan.FromMilliseconds(delayMs),
            };
            timer.Tick += (_, _) =>
            {
                timer.Stop();
                try
                {
                    step();
                }
                catch (Exception ex)
                {
                    finished(ex);
                    return;
                }

                Next();
            };
            timer.Start();
        }

        Next();
    }

    /// <summary>
    /// The sequence each surface is put through, from closed. Each entry is a click and, for the
    /// two reversals, a second click that long after the first; then the state it must rest in.
    /// </summary>
    private static IEnumerable<(string Label, double? SecondClickAtMs, bool ExpectOpen)> Script(Surface s) =>
    [
        ("opens", null, true),
        ("closes", null, false),
        ("reversed while opening", s.OpenMs * ReverseOpeningAt, false),
        ("opens again", null, true),
        ("reversed while closing", s.CloseMs * ReverseClosingAt, true),
    ];

    /// <summary>
    /// The local block's flip on a real panel, from the charts face. Both reversals land while the
    /// two faces are on screen together, which is what "reverses the crossfade" is a claim about.
    /// </summary>
    private static Surface BlockSurface(List<Window> windows, out PopupWindow panel)
    {
        var state = SampleStates.All.Single(s => s.Name == "offplan-on-models");
        var shown = panel = OpenPanel(windows, state, state.View with { Face = PanelFace.Charts });

        // Half way through the only time both faces show: after the new one starts, before the
        // old one has gone.
        var bothShowingMs = PanelMotion.Ms(PanelMotion.TileFaceInDelayBaseMs + PanelMotion.TileFaceOutBaseMs) / 2;

        return new Surface(
            "block", shown.ClickFlipForVerification, () => shown.FlipReadout.Flipping,
            open => BlockMiss(shown.FlipReadout, open),
            OpenMs: bothShowingMs / ReverseOpeningAt, CloseMs: bothShowingMs / ReverseClosingAt,
            SettleMs: SettleBudget * FlipMs(state),
            Opacities: () => [shown.FlipReadout.ChartsOpacity, shown.FlipReadout.ModelsOpacity]);
    }

    /// <summary>The longest a flip takes: the chart's bars rising on the way back.</summary>
    private static double FlipMs(SampleState state) =>
        PanelMotion.ChartBarBackStartMs(state.Stats.DailySeries.Count) + PanelMotion.Ms(PanelMotion.ChartBarRiseBaseMs);

    /// <summary>A real panel, at rest on <paramref name="view"/>.</summary>
    private static PopupWindow OpenPanel(List<Window> windows, SampleState state, PanelViewChoice view)
    {
        var panel = new PopupWindow
        {
            PinForVerification = true,
            ThemeOverride = false,
            FixedNow = SampleStates.Now,
            FixedZone = SampleStates.Zone,
            ScopeReport = state.Scope,
            DataReport = state.Plan,
            CachedUsage = state.CachedUsage,
            BoostNotices = state.Boost,
            ViewChoice = view,
        };
        panel.ShowNearTrayIcon(state.Snapshot, state.Stats, state.Account);
        windows.Add(panel);
        return panel;
    }

    /// <summary>The time between presses that all land before a leaving face has gone.</summary>
    private const double QuickPressMs = 50;

    /// <summary>How far a bar, a ring section or a colour channel can differ and be in the same place.</summary>
    private const double MarkTolerance = 1;

    /// <summary>
    /// Presses the switch and the flip tag into each other. Whatever was interrupted, the panel
    /// must come to rest looking exactly like one opened on the view the presses add up to, which
    /// is the whole claim: the bars, the rings, the totals and the height are read off both.
    ///
    /// <para>On the charts face every frame after the last press is read too. A bar or a section
    /// that starts from anywhere but where it was on screen is outside the way from there to its
    /// rest, and one that does not travel is at its rest from the first frame.</para>
    /// </summary>
    private static void AddPresses(
        Queue<(double DelayMs, Action Do)> queue, List<Window> windows, Action<string, string?> report)
    {
        // The sample's two measures have bars of one shape and models in one order, which would
        // leave nothing to move and no section to change places.
        var state = SampleStates.All.Single(s => s.Name == "typical-models");
        var models = state.Stats.Models31Days;
        state = state with
        {
            Stats = state.Stats with
            {
                DailySeries = [.. state.Stats.DailySeries.Select((day, i) => day with { BilledTokens = day.BilledTokens * (1 + i % 3) })],
                Models31Days = [.. models.Zip(models.Reverse(), (m, other) => m with { AllTokensCount = other.AllTokensCount })],
            },
        };

        var charts = new PanelViewChoice(PanelMeasure.Output, PanelFace.Charts);
        var tables = charts with { Face = PanelFace.Breakdown };
        var leaving = PanelMotion.Ms(PanelMotion.RowsCloseFadeBaseMs) / 2;
        var folding = PanelMotion.Ms(PanelMotion.RowsCloseFadeBaseMs) + QuickPressMs;

        Presses("the switch on the charts", charts, (0, true));
        Presses("the switch during the charts' move", charts, (0, true), (QuickPressMs, true));
        Presses("the switch during a turn to the tables", charts, (0, false), (QuickPressMs, true));
        Presses("the switch during a turn to the charts", tables, (0, false), (QuickPressMs, true));
        Presses("a turn while the old rows leave", tables, (0, true), (leaving, false));
        Presses("a turn during the fold", tables, (0, true), (folding, false));
        Presses("tag, switch, tag from the charts", charts, (0, false), (QuickPressMs, true), (QuickPressMs, false));
        Presses("tag, switch, tag from the tables", tables, (0, false), (QuickPressMs, true), (QuickPressMs, false));

        void Presses(string label, PanelViewChoice from, params (double AfterMs, bool Switch)[] presses)
        {
            var overall = presses.Count(p => p.Switch) % 2 == 1;
            var turned = presses.Count(p => !p.Switch) % 2 == 1;
            var to = new PanelViewChoice(
                overall ? PanelMeasure.Overall : PanelMeasure.Output,
                turned == (from.Face == PanelFace.Breakdown) ? PanelFace.Charts : PanelFace.Breakdown);
            PopupWindow panel = null!, rest = null!;
            double[] before = [];
            var folding = false;
            var frames = new List<double[]>();
            void OnFrame(object? sender, EventArgs e) => frames.Add(Marks(panel));

            queue.Enqueue((0, () => (panel, rest) = (OpenPanel(windows, state, from), OpenPanel(windows, state, to))));
            queue.Enqueue((EdgeSettleMs, () => { }));
            foreach (var (afterMs, onSwitch) in presses)
            {
                queue.Enqueue((afterMs, () =>
                {
                    before = Marks(panel);
                    frames.Clear();
                    CompositionTarget.Rendering -= OnFrame;
                    CompositionTarget.Rendering += OnFrame;
                    (onSwitch ? (Action)panel.ToggleMeasureForVerification : panel.ClickFlipForVerification)();
                    folding |= !onSwitch && panel.Faces.Folding;
                }));
            }

            queue.Enqueue((SettleBudget * FlipMs(state), () =>
            {
                CompositionTarget.Rendering -= OnFrame;
                var opened = PanelLocalFaces.Charts(state.Stats, state.Snapshot, SampleStates.Zone, to);
                var onCharts = to.Face == PanelFace.Charts;
                var (shown, tableTotal, _) = panel.Faces;
                report(label,
                    (folding ? "the turn left the tables folding" : BlockMiss(panel.FlipReadout, !onCharts))
                    ?? (panel.MeasureOnScreen != to.Measure ? $"the switch is on {panel.MeasureOnScreen}" : null)
                    ?? (Math.Abs(panel.ActualHeight - rest.ActualHeight) > EdgeToleranceDip
                        ? $"the panel is {panel.ActualHeight:0.0} high, not {rest.ActualHeight:0.0}" : null)
                    ?? ((onCharts || presses.Length == 3) && shown.WindowTotal != opened.Window.Total
                        ? $"the ring's total is {shown.WindowTotal}, not {opened.Window.Total}" : null)
                    ?? ((!onCharts || presses.Length == 3) && tableTotal != opened.Window.Total
                        ? $"the table's total is {tableTotal}, not {opened.Window.Total}" : null)
                    ?? (!onCharts ? null
                        : !opened.Legend.All(m => shown.Sections.ContainsKey(m.Id)) ? "a ring section has lost its model"
                        : !Near(Marks(panel), Marks(rest)) ? "a bar or a ring section is not where a fresh panel has it"
                        : BarColourMiss(rest, opened.Chart) ?? BarColourMiss(panel, opened.Chart))
                    ?? (from.Face == PanelFace.Charts && onCharts && presses.Length < 3 ? TravelMiss(before, frames, Marks(rest)) : null));
                panel.Close();
                rest.Close();
            }));
        }
    }

    /// <summary>Every bar's height and colour and every section's place in the 31-day ring, in an order two panels share.</summary>
    private static double[] Marks(PopupWindow panel) =>
    [
        .. panel.Faces.Charts.Bars.SelectMany(b => new[] { b.Height, b.Shade.R, b.Shade.G, b.Shade.B }),
        .. panel.Faces.Charts.Sections.OrderBy(s => s.Key).SelectMany(s => new[] { s.Value.Start, s.Value.Length }),
    ];

    private static bool Near(double[] marks, double[] others) =>
        marks.Length == others.Length && marks.Zip(others).All(m => Math.Abs(m.First - m.Second) <= MarkTolerance);

    private static string? TravelMiss(double[] before, List<double[]> frames, double[] rest)
    {
        var strayed = frames.Any(frame => frame.Where((at, i) =>
            at < Math.Min(before[i], rest[i]) - MarkTolerance || at > Math.Max(before[i], rest[i]) + MarkTolerance).Any());

        // Counted by mark, so that a ring or a colour that stayed behind is not hidden by the bars.
        var idle = Enumerable.Range(0, rest.Length).Count(i =>
            Math.Abs(before[i] - rest[i]) > 4 * MarkTolerance && frames.All(f => Math.Abs(f[i] - rest[i]) <= MarkTolerance));

        return strayed ? "a bar or a ring section did not start from where it was on screen"
            : Near(before, rest) ? "nothing had anywhere to move, so it proved nothing"
            : idle > 0 ? $"{idle} heights, colours or ring places jumped instead of moving" : null;
    }

    /// <summary>The first bar at rest that is not the shared rule's colour for its day, or not the accent today.</summary>
    private static string? BarColourMiss(PopupWindow panel, PanelLocalChartView chart)
    {
        var bars = panel.Faces.Charts.Bars;
        for (var i = 0; i < chart.Columns.Count; i++)
        {
            var wanted = i == chart.Columns.Count - 1
                ? PanelPalette.Get("AccentBg", light: false)
                : BarShade.Hex(chart.Columns[i].Shade, light: false);
            var (_, c) = bars[i];
            if (chart.Columns[i].HasBar && !wanted.Equals($"#{c.R:X2}{c.G:X2}{c.B:X2}", StringComparison.OrdinalIgnoreCase))
            {
                return $"bar {i} is #{c.R:X2}{c.G:X2}{c.B:X2}, not {wanted}";
            }
        }

        return null;
    }

    private static string? ContinuationMiss(double[] before, double[] after) =>
        before.Zip(after).Any(pair => Math.Abs(pair.First - pair.Second) > ContinuationToleranceOpacity)
            ? $"the faces jumped: opacity {before[0]:0.00}, {before[1]:0.00} became {after[0]:0.00}, {after[1]:0.00}"
            : null;

    private static string? BlockMiss(PopupLocalBlock.FlipReadout r, bool open)
    {
        if (r.Flipping)
        {
            return "a flip is still running";
        }

        if (r.ShowingModels != open)
        {
            return $"the block is showing the {(r.ShowingModels ? "breakdown" : "charts")} face";
        }

        var (shown, shownOpacity, gone) = open
            ? (r.Models, r.ModelsOpacity, r.Charts)
            : (r.Charts, r.ChartsOpacity, r.Models);

        if (shown != Visibility.Visible || shownOpacity < 1)
        {
            return $"the {(open ? "breakdown" : "charts")} face is {shown} at opacity {shownOpacity:0.00}";
        }

        if (gone != Visibility.Collapsed)
        {
            return $"the {(open ? "charts" : "breakdown")} face is still {gone}";
        }

        if (r.HeightPinned)
        {
            return "the height is still pinned";
        }

        return r.Clipped ? "the faces are still clipped" : null;
    }

    private static Surface ListSurface(MenuWindow menu)
    {
        var openMs = PanelMotion.Ms(PanelMotion.ThresholdOpenBaseMs);
        var closeMs = PanelMotion.Ms(PanelMotion.ThresholdCloseBaseMs);
        var rowsMs = PanelMotion.OptionStartMs(menu.OptionRowCount - 1) + PanelMotion.Ms(PanelMotion.OptionFadeBaseMs);

        return new Surface(
            "list", menu.ClickThresholdPill, () => !menu.ThresholdList.Released,
            open => menu.IsVisible && !menu.IsClosing ? ListMiss(menu.ThresholdList, open) : "the flyout is not open",
            OpenMs: openMs, CloseMs: closeMs, SettleMs: SettleBudget * Math.Max(Math.Max(openMs, closeMs), rowsMs));
    }

    /// <summary>How far a height or an edge can differ and still be the same one, in DIP.</summary>
    private const double EdgeToleranceDip = 1.5;

    /// <summary>
    /// The block's flip changes the panel's height, and the window has to follow with its bottom
    /// edge on the corner it is docked to: a window resized before it is re-docked shows one wrong
    /// frame, and one that settles a few pixels off stays there. Read at rest after each turn, and
    /// on every rendered frame in between, with the claims added to the fold check's report.
    /// </summary>
    internal static void CheckFlipHeight(StringBuilder report, Action<bool> done)
    {
        var windows = new List<Window>();
        var surface = BlockSurface(windows, out var panel);
        double chartsHeight = 0, bottom = 0, modelsHeight = 0, modelsBottom = 0, drift = 0;
        var flipMs = surface.SettleMs;

        double Bottom() => panel.Top + panel.ActualHeight;

        // Per frame, not on a timer, for the reason --fold-check samples that way.
        void OnFrame(object? sender, EventArgs e)
        {
            if (panel.FlipReadout.Flipping)
            {
                drift = Math.Max(drift, Math.Abs(Bottom() - bottom));
            }
        }

        var queue = new Queue<(double DelayMs, Action Do)>();
        queue.Enqueue((EdgeSettleMs, () =>
        {
            chartsHeight = panel.ActualHeight;
            bottom = Bottom();
            CompositionTarget.Rendering += OnFrame;
            panel.ClickFlipForVerification();
        }));
        queue.Enqueue((flipMs, () =>
        {
            modelsHeight = panel.ActualHeight;
            modelsBottom = Bottom();
            panel.ClickFlipForVerification();
        }));
        queue.Enqueue((flipMs, () => { }));

        Drive(queue, error =>
        {
            CompositionTarget.Rendering -= OnFrame;
            var pass = error is null;
            report.AppendLine();
            report.AppendLine(error is null ? "The block's flip, from the charts face to the breakdown and back:" : $"threw: {error}");

            void Claim(string what, bool holds, string measured)
            {
                pass &= holds;
                report.AppendLine($"{(holds ? "ok  " : "FAIL")} {what,-52} {measured}");
            }

            if (error is null)
            {
                var back = panel.ActualHeight;
                Claim("the two faces differ in height", Math.Abs(modelsHeight - chartsHeight) > EdgeToleranceDip,
                    $"charts={chartsHeight:0.0} breakdown={modelsHeight:0.0}");
                Claim("the bottom edge stays on its corner after the flip", Math.Abs(modelsBottom - bottom) <= EdgeToleranceDip,
                    $"bottom {bottom:0.0} became {modelsBottom:0.0}");
                Claim("the bottom edge never leaves it during a flip", drift <= EdgeToleranceDip, $"furthest {drift:0.0}");
                Claim("the flip back returns to the same height", Math.Abs(back - chartsHeight) <= EdgeToleranceDip,
                    $"height {back:0.0} against {chartsHeight:0.0}");
                Claim("and to the same bottom edge", Math.Abs(Bottom() - bottom) <= EdgeToleranceDip,
                    $"bottom {Bottom():0.0} against {bottom:0.0}");
            }

            foreach (var window in windows)
            {
                window.Close();
            }

            done(pass);
        });
    }

    /// <summary>How long a panel is given to place itself before its first height is read.</summary>
    private const double EdgeSettleMs = 300;

    /// <summary>
    /// <c>--still-check</c>: with Windows' animations forced off, the panel opens, switches, flips
    /// and closes without a transition. Every reading is taken in the turn of the action, since
    /// with nothing animated the first frame is the last, and the panel is not pinned, because a
    /// pinned one is reset to rest and would prove nothing.
    /// </summary>
    public static void RunStillCheck(string path, Action shutdown)
    {
        var report = new StringBuilder();
        var failures = 0;

        void Claim(string what, bool holds, string measured)
        {
            failures += holds ? 0 : 1;
            report.AppendLine($"{(holds ? "ok  " : "FAIL")} {what,-52} {measured}");
        }

        var state = SampleStates.All.Single(s => s.Name == "offplan-on-models");
        WpfMotion.AnimationsOverride = false;
        try
        {
            foreach (var face in new[] { PanelFace.Charts, PanelFace.Breakdown })
            {
                var panel = new PopupWindow
                {
                    ThemeOverride = false,
                    FixedNow = SampleStates.Now,
                    FixedZone = SampleStates.Zone,
                    ScopeReport = state.Scope,
                    DataReport = state.Plan,
                    CachedUsage = state.CachedUsage,
                    BoostNotices = state.Boost,
                    ViewChoice = state.View with { Face = face },
                };
                panel.ShowNearTrayIcon(state.Snapshot, state.Stats, state.Account);

                var r = panel.FlipReadout;
                var shift = (panel.Content as FrameworkElement)?.RenderTransform as System.Windows.Media.TranslateTransform;
                report.AppendLine($"{face} face");
                Claim("opens at full opacity", panel.Opacity == 1, $"opacity={panel.Opacity:0.00}");
                Claim("opens at rest, not sliding in", shift is null || (shift.Y == 0 && !shift.HasAnimatedProperties),
                    $"offset={shift?.Y ?? 0:0.0}");
                Claim("shows its face settled", !r.Flipping && !r.HeightPinned && !r.Clipped && r.ShowingModels == (face == PanelFace.Breakdown),
                    $"flipping={r.Flipping} pinned={r.HeightPinned} clipped={r.Clipped}");

                panel.ToggleMeasureForVerification();
                var still = !panel.FlipReadout.HeightPinned;
                panel.ClickFlipForVerification();
                r = panel.FlipReadout;
                Claim("a press on the switch and the tag leaves nothing running",
                    still && !r.Flipping && !r.HeightPinned && !r.Clipped && r.ShowingModels != (face == PanelFace.Breakdown),
                    $"flipping={r.Flipping} pinned={r.HeightPinned} clipped={r.Clipped} models={r.ShowingModels}");

                panel.DismissNow();
                Claim("closes at once", !panel.IsVisible, $"visible={panel.IsVisible}");
                panel.Close();
                report.AppendLine();
            }
        }
        catch (Exception ex)
        {
            failures++;
            report.AppendLine($"threw: {ex}");
        }
        finally
        {
            WpfMotion.AnimationsOverride = null;
        }

        report.AppendLine($"RESULT: {(failures == 0 ? "PASS" : "FAIL")}");
        File.WriteAllText(path, report.ToString());
        shutdown();
    }

    /// <summary>
    /// What is wrong with the threshold list when it should be at rest, open or closed; null when
    /// nothing is. <c>--menu-check</c> asks the same question after its own open.
    /// </summary>
    internal static string? ListMiss(MenuWindow.ThresholdListState s, bool open)
    {
        if (s.Open != open)
        {
            return $"the list is logically {(s.Open ? "open" : "closed")}";
        }

        if (!s.Released)
        {
            return "the fold is still holding the list at a pinned height";
        }

        if (s.Shown != open)
        {
            return $"the list is {(s.Shown ? "on screen" : "gone")}";
        }

        if (open && s.LeastRowOpacity < 1)
        {
            return $"a row is at opacity {s.LeastRowOpacity:0.00}";
        }

        return TurnMiss(s.ChevronAngle, open, "chevron");
    }

    private static string? TurnMiss(double angle, bool open, string what) =>
        Math.Abs(angle - (open ? OpenTurnDegrees : 0)) > TurnToleranceDegrees
            ? $"the {what} rests at {angle:0}°"
            : null;
}
