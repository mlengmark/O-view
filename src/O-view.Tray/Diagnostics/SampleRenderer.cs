using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using OView.App.Rendering;
using OView.Core.Models;
using OView.Core.Providers.CachedUsage;
using OView.Core.Providers.Jsonl;
using OView.Core.Providers.PlanHistory;
using OView.Core.Updates;
using OView.Tray.Popup;
using OView.Tray.Tray;
using OView.Tray.Updates;
using OView.Presentation.Panel;
using OView.Presentation.Samples;
using OView.Presentation.Text;
using Border = System.Windows.Controls.Border;
using Size = System.Windows.Size;
using StackPanel = System.Windows.Controls.StackPanel;
using TextBlock = System.Windows.Controls.TextBlock;
using ToolTip = System.Windows.Controls.ToolTip;

namespace OView.Tray.Diagnostics;

/// <summary>
/// The verification harness: renders every surface offscreen to PNG, and drives the tray
/// menu through repeated open/activate/close cycles.
///
/// <para>All of this used to live in <c>App</c>, where it was roughly 560 of that class's
/// 1,295 lines, tooling compiled into every shipped build and sitting on top of the
/// startup path, the tray wiring, the update flow and the off-plan watcher (GitHub issue
/// #52). None of it runs in normal operation; each entry point is reached only by an
/// explicit <c>--*-samples</c> or <c>--menu-check</c> argument.</para>
///
/// <para>Two pieces of boilerplate were repeated throughout and are now written once:
/// <c>SavePng</c> (five verbatim copies) and <c>ComposeOnBackdrop</c> (two). The backdrop
/// colours were hard-coded literals restating values <see cref="PanelTheme"/> already
/// owns, so a palette change would have silently stopped the verification images matching
/// what ships, which defeats the point of having them. They resolve from the theme now.</para>
/// </summary>
internal static class SampleRenderer
{
    private const double ShortWorkAreaDip = SampleStates.ShortWorkAreaDip;

    private const string ShortState = SampleStates.ShortState;

    /// <summary>
    /// When the mid-switch sample is taken, after the press, with the bars on their way.
    /// </summary>
    private const double FoldingSampleMs = 320;

    /// <summary>
    /// Renders the detail panel offscreen, in both themes, for every shared sample state
    /// (<see cref="SampleStates"/>), plus the views only this head has: the compact density
    /// and the chart's hover card.
    ///
    /// <para>These are the Windows golden images (<c>tools/check.ps1</c>). The clock and the
    /// time zone are pinned to <see cref="SampleStates.Now"/> and <see cref="SampleStates.Zone"/>,
    /// so the same code renders the same pixels on any machine; the Linux head renders the
    /// same states under the same names, so the two can be compared side by side.</para>
    ///
    /// <para>The 31-day chart is why rendering is needed at all: whether a week's line and its
    /// date land correctly against a day column cannot be judged from unit tests, which cover
    /// the arithmetic, not where a line ends up on a Canvas.</para>
    ///
    /// <para>Every settled panel and every hover card is also asked whether anything in it is
    /// clipped (<see cref="PanelEdgeCheck"/>). The answer is written to
    /// <c>popup-edge-check.txt</c> and returned as the exit code, which is what
    /// <c>tools/check.ps1</c> and CI's <c>visual</c> job fail on.</para>
    /// </summary>
    /// <returns>0 when nothing is clipped, 1 when anything is.</returns>
    public static int RenderPopupSamples(string dir)
    {
        Directory.CreateDirectory(dir);
        const double scale = 2.0;

        var typical = SampleStates.All.Single(s => s.Name == "typical");
        var typicalOverall = SampleStates.All.Single(s => s.Name == "typical-overall");

        // Off-plan on the charts face, which is past the work area too: a state that fits shows
        // nothing about capping it.
        var tallest = SampleStates.All.Single(s => s.Name == ShortState) with { View = new(PanelMeasure.Overall) };

        // Off-plan with seven models on the breakdown face in Overall: the tallest the panel gets. Its own
        // short render, because the shared short state is the one Linux renders too.
        var tallestModels = SampleStates.All.Single(s => s.Name == "offplan-on-models");

        PopupWindow NewPopup(bool light, SampleState state) => NewSamplePopup(light, state);

        string File(string name, bool light) => Path.Combine(dir, $"panel-{name}-{(light ? "light" : "dark")}.png");

        // Rendered, then asked about the tree the picture was taken of: a clipped element is in
        // the layout whether or not the PNG makes it easy to see.
        var misses = new List<string>();
        var checkedPanels = 0;
        BitmapSource Panel(string name, bool light, SampleState state, Func<PopupWindow, BitmapSource> render)
        {
            var popup = NewPopup(light, state);
            var image = render(popup);
            misses.AddRange(PanelEdgeCheck.Misses((FrameworkElement)popup.Content, popup.LocalModelTable, popup.LocalLegend)
                .Select(miss => $"{name} {(light ? "light" : "dark")}: {miss}"));
            checkedPanels++;
            return image;
        }

        foreach (var light in new[] { true, false })
        {
            foreach (var state in SampleStates.All)
            {
                SavePng(Panel(state.Name, light, state, p => p.RenderToBitmap(state.Snapshot, state.Stats, state.Account, scale)),
                    File(state.Name, light));
            }

            // Compact density on the charts face, where it also shortens the chart.
            SavePng(Panel("typical-compact", light, typicalOverall, p => p.RenderToBitmap(
                    typicalOverall.Snapshot, typicalOverall.Stats, typicalOverall.Account, scale,
                    density: PanelDensity.Compact)),
                File("typical-compact", light));

            // The switch caught mid-move, the one state of it a settled render never shows: Output
            // pressed to Overall, with the chart's bars part-way to their new heights.
            SavePng(NewPopup(light, typical).RenderSwitchFrameToBitmap(
                    typical.Snapshot, typical.Stats, typical.Account, scale, typicalOverall.View, FoldingSampleMs),
                File("typical-overall-folding", light));

            // And the display that compacting alone cannot save: the tallest state against a
            // 712 DIP work area, where the panel is capped at the work area and its content
            // scrolls inside it. Compact is passed rather than left to be chosen, because it
            // is what PanelDensity.For returns for this state at this height and the picture
            // should be the one that display actually gets.
            SavePng(Panel($"{ShortState}-short", light, tallest, p => p.RenderToBitmap(
                    tallest.Snapshot, tallest.Stats, tallest.Account, scale,
                    density: PanelDensity.Compact, availableHeightDip: ShortWorkAreaDip)),
                File($"{ShortState}-short", light));
            SavePng(Panel("offplan-on-models-short", light, tallestModels, p => p.RenderToBitmap(
                    tallestModels.Snapshot, tallestModels.Stats, tallestModels.Account, scale,
                    density: PanelDensity.Compact, availableHeightDip: ShortWorkAreaDip)),
                File("offplan-on-models-short", light));

            // The chart's hover card, standalone: a ToolTip cannot be given a parent, so it
            // appears in no render of the panel.
            RenderHoverCards(dir, light,
                [.. NewPopup(light, typical).BuildSampleHoverCards(light)],
                "graph-hover-cards", misses);
        }

        // The other two kinds of card, asked and not drawn: a picture of them would be a new golden.
        // The long id is what the text card and the doughnut card have to hold whole.
        foreach (var light in new[] { true, false })
        {
            var owner = NewPopup(light, SampleStates.All.Single(s => s.Name == "longest-figures-models"));
            PanelTheme.Apply(owner.Resources, light);
            const string longId = "claude-nova-7-20260101-extended-context-preview";
            foreach (var (name, card) in new (string, ToolTip)[]
                     {
                         ("model-name-card", HoverCard.Text(owner, longId)),
                         ("doughnut-card", HoverCard.ModelFigure(
                             owner, longId, PanelTheme.Brush("TextSecondary", light), "2167.1M", "46% of tokens", "$1608.68")),
                     })
            {
                PanelTheme.Apply(card.Resources, light);
                VisualRenderer.Render(card, scale);
                misses.AddRange(PanelEdgeCheck.Misses(card).Select(miss => $"{name} {(light ? "light" : "dark")}: {miss}"));
                if (card.ActualWidth > PanelMetrics.PanelWidthDip)
                {
                    misses.Add($"{name} {(light ? "light" : "dark")}: a card {card.ActualWidth:0.#} wide is wider than the panel");
                }

                checkedPanels++;
            }
        }

        var pass = misses.Count == 0;
        System.IO.File.WriteAllText(Path.Combine(dir, "popup-edge-check.txt"),
            $"{checkedPanels} panels and cards, and the chart's hover card, both themes: {misses.Count} clipped.{Environment.NewLine}" +
            string.Concat(misses.Select(miss => miss + Environment.NewLine)) +
            $"{Environment.NewLine}RESULT: {(pass ? "PASS" : "FAIL")}{Environment.NewLine}");
        return pass ? 0 : 1;
    }

    private static PopupWindow NewSamplePopup(bool light, SampleState state) => new()
    {
        ThemeOverride = light,
        FixedNow = SampleStates.Now,
        FixedZone = SampleStates.Zone,
        ScopeReport = state.Scope,
        DataReport = state.Plan,
        CachedUsage = state.CachedUsage,
        BoostNotices = state.Boost,
        ViewChoice = state.View,
    };

    /// <summary>
    /// Renders the tray-menu flyout in both themes, with the toggles on and off, over a
    /// desktop-ish backdrop so the rounded card and its border are actually visible
    /// (issue #33). Visual verification only, nothing here runs in normal operation.
    /// </summary>
    public static void RenderMenuSamples(string dir)
    {
        Directory.CreateDirectory(dir);
        const double scale = 2.0;
        const double pad = 16;

        // The threshold selector needs its OPEN state in the sheet, not just its closed one:
        // the list is inline in the card (it is not a Popup, precisely so it can be rendered),
        // and that is the frame showing whether the group reads as belonging to the row above
        // it rather than as three more top-level items.
        MenuWindow.MenuState State(
            bool startup, bool notify, int threshold, bool auto = false, bool canAuto = true) =>
            new(startup, notify, threshold, auto, canAuto, UpdateService.CurrentVersion);

        var cases = new (string Name, MenuWindow.MenuState State, bool Open)[]
        {
            ("both-on", State(true, true, 70), false),
            ("both-off", State(false, false, 70), false),
            ("threshold-open", State(true, true, 70), true),
            ("threshold-open-90", State(true, true, 90), true),
            ("threshold-90", State(true, true, 90), false),
            // A hand-edited settings.json value that is none of the three offered. It must
            // render honestly rather than snap to the nearest option, TraySettings accepts
            // any 1-100 value, and a pill reading "80%" over a stored 75 would be the menu
            // asserting something untrue about the machine.
            ("threshold-unlisted-75", State(true, true, 75), true),

            // The automatic-update row (issue #140), in all three states it can be in. The
            // third is the one worth a sample: a build that cannot self-install must drop the
            // row entirely, leaving no gap under "Run at startup", and "a row that is not
            // there" is precisely what no assertion elsewhere looks at.
            ("update-auto-on", State(true, true, 70, auto: true), false),
            ("update-auto-off", State(true, true, 70), false),
            ("update-auto-unavailable", State(true, true, 70, auto: true, canAuto: false), false),
        };

        foreach (var light in new[] { true, false })
        {
            foreach (var (name, state, open) in cases)
            {
                var menu = new MenuWindow { ThemeOverride = light };
                menu.Populate(state);
                menu.ExpandThresholdsForVerification(open);
                var card = menu.RenderToBitmap(scale);

                SavePng(
                    ComposeOnBackdrop(card, light, scale, pad),
                    Path.Combine(dir, $"menu-{name}-{(light ? "light" : "dark")}.png"));
            }
        }
    }

    /// <summary>
    /// Renders both faces across the model counts that change its shape, in both themes and
    /// both measures (issue #37): a name cell's hover card, and the tooltip timing that
    /// actually resolved on a cell. The cases that matter, a single model, an unpriced model, a
    /// name far wider than its column, are ones a given machine's real data may never produce, so
    /// they are constructed rather than waited for.
    /// </summary>
    public static void RenderTileSamples(string dir)
    {
        Directory.CreateDirectory(dir);
        const double scale = 2.0;
        const string longId = "claude-nova-7-20260101-extended-context-preview";

        var state = SampleStates.All.Single(s => s.Name == "typical-models");

        ModelSlice S(string model, long output, decimal? usd) =>
            new(model, ModelDisplayName.For(model), output)
            {
                TokensCount = TokenCount.Measured(output),
                AllTokensCount = TokenCount.Measured(output * 100),
                EstUsdValue = new(usd, usd is null ? UsageValueStatus.Unavailable : UsageValueStatus.Estimated),
                EstOutputUsdValue = new(
                    usd / 3, usd is null ? UsageValueStatus.Unavailable : UsageValueStatus.Estimated),
            };

        ModelSlice[] window =
        [
            S("claude-opus-4-8", 3_500_000, 250.00m),
            S("claude-opus-5", 1_800_000, 120.00m),
            S("claude-fable-5", 400_000, 50.00m),
            S("claude-haiku-4-5", 59_000, 5.21m),
        ];

        var cases = new (string Name, ModelSlice[] Slices)[]
        {
            ("one-model", [window[1]]),
            ("four-models", window),
            ("two-models", [window[0], window[2]]),
            ("three-models", [.. window.Take(3)]),
            ("unpriced-model", [S("claude-opus-4-8", 1_500_000, 30.00m), S("claude-brandnew-9", 40_000, null)]),
            ("long-name", [window[0], S(longId, 900_000, 60.00m)]),
        };

        foreach (var light in new[] { true, false })
        {
            PopupWindow? last = null;
            foreach (var (measure, face) in new[]
                     {
                         (PanelMeasure.Output, PanelFace.Totals), (PanelMeasure.Overall, PanelFace.Totals),
                         (PanelMeasure.Output, PanelFace.Models), (PanelMeasure.Overall, PanelFace.Models),
                     })
            {
                var prefix = face == PanelFace.Models ? "breakdown" : "charts";
                foreach (var (name, slices) in cases)
                {
                    var popup = NewSamplePopup(light, state with { View = new PanelViewChoice(measure, face) });
                    var stats = state.Stats with
                    {
                        ModelsToday = slices,
                        Models31Days = slices,
                        ModelColourOrder = ModelBreakdown.ColourOrder(slices),
                    };

                    SavePng(popup.RenderToBitmap(state.Snapshot, stats, state.Account, scale),
                        Path.Combine(dir,
                            $"{prefix}-{name}-{measure.ToString().ToLowerInvariant()}-{(light ? "light" : "dark")}.png"));
                    last = popup;
                }
            }

            RenderHoverCards(dir, light, [HoverCard.Text(last!, longId)]);

            // Hover timing cannot be seen in a still, and the part that can silently break is
            // the delays reaching the cell, one that missed them would fall back to WPF's
            // defaults and look identical. Report the resolved values so they are checked, not
            // assumed.
            if (last!.LocalModelTable.Children.OfType<System.Windows.Controls.DockPanel>().FirstOrDefault() is { } cell)
            {
                // Intended values only, no "framework default" annotations. The unset baseline
                // measured on the dev machine (1000 / 100 / int.MaxValue) did not match the
                // documented defaults, so printing documented figures beside measured ones would
                // assert something unverified.
                File.WriteAllText(Path.Combine(dir, "hover-timing.txt"),
                    $"resolved on a model name cell ({(light ? "light" : "dark")}):{Environment.NewLine}" +
                    $"  InitialShowDelay : {System.Windows.Controls.ToolTipService.GetInitialShowDelay(cell)} ms (intended {HoverCard.InitialDelayMs}){Environment.NewLine}" +
                    $"  BetweenShowDelay : {System.Windows.Controls.ToolTipService.GetBetweenShowDelay(cell)} ms (intended {HoverCard.BetweenDelayMs}){Environment.NewLine}" +
                    $"  ShowDuration     : {System.Windows.Controls.ToolTipService.GetShowDuration(cell)} ms (intended {HoverCard.DurationMs}){Environment.NewLine}");
            }
        }
    }

    /// <summary>
    /// Renders the update dialog in both themes and both variants, the installed path
    /// ("Update now", with the relaunch note) and the portable one ("Open page").
    /// </summary>
    public static void RenderDialogSamples(string dir)
    {
        Directory.CreateDirectory(dir);
        const double scale = 2.0;
        const double pad = 16;

        var newVersion = new ReleaseVersion(0, 5, 1);
        const string currentVersion = "0.5.0";

        var variants = new (string Name, string Message, string Confirm, string Detail)[]
        {
            ("installed",
                UpdateText.DialogMessage(newVersion, currentVersion, UpdateText.InstallQuestion),
                UpdateText.InstallConfirm, UpdateText.InstallDetail),
            ("portable",
                UpdateText.DialogMessage(newVersion, currentVersion, UpdateText.OpenPageQuestion),
                UpdateText.OpenPageConfirm, ""),
        };

        foreach (var light in new[] { true, false })
        {
            foreach (var (name, message, confirm, detail) in variants)
            {
                var dialog = new DialogWindow { ThemeOverride = light };
                dialog.Populate(UpdateText.DialogTitle, message, confirm, UpdateText.DialogCancel, detail);
                var card = dialog.RenderToBitmap(scale);

                SavePng(
                    ComposeOnBackdrop(card, light, scale, pad),
                    Path.Combine(dir, $"dialog-{name}-{(light ? "light" : "dark")}.png"));
            }

            // The weekly-reset entry (issue #186). Rendered because it is the first surface
            // in the app carrying input controls, and WPF's stock TextBox and ComboBox come
            // with system chrome that no unit test can see, a white field on a dark panel
            // looks like a different program and is invisible in the source.
            foreach (var (name, entry, error) in new (string, ManualWeeklyReset?, string?)[]
                     {
                         ("empty", null, null),
                         ("set", new ManualWeeklyReset(DayOfWeek.Monday, new TimeOnly(22, 59)), null),
                         ("invalid", null, WeeklyResetText.TimeError("10:59 PM")),
                     })
            {
                var entryDialog = new WeeklyResetDialog { ThemeOverride = light };
                SavePng(
                    ComposeOnBackdrop(entryDialog.RenderToBitmap(entry, scale, error), light, scale, pad),
                    Path.Combine(dir, $"weekly-reset-{name}-{(light ? "light" : "dark")}.png"));
            }
        }
    }

    /// <summary>
    /// Renders the hover cards to their own PNG. They need their own pass because a
    /// ToolTip cannot be given a parent, it throws, so it can neither be laid out
    /// inside the sample panel nor appear in a screenshot of the panel itself. Measured,
    /// arranged and rendered standalone instead, with the palette written into each
    /// card's own resources so its DynamicResource lookups resolve without a tree above
    /// it to walk.
    /// </summary>
    private static void RenderHoverCards(
        string dir, bool light, ToolTip?[] tips, string name = "hover-cards", List<string>? misses = null)
    {
        const double scale = VisualRenderer.DefaultScale;
        const double gap = 12;

        var rendered = new List<BitmapSource>();
        foreach (var tip in tips)
        {
            if (tip is null)
            {
                continue;
            }

            PanelTheme.Apply(tip.Resources, light);
            rendered.Add(VisualRenderer.Render(tip, scale));

            // A card is its own edge, and it has to fit the panel it opens over.
            misses?.AddRange(PanelEdgeCheck.Misses(tip).Select(miss => $"{name} {(light ? "light" : "dark")}: {miss}"));
            if (tip.ActualWidth > PanelMetrics.PanelWidthDip)
            {
                misses?.Add($"{name} {(light ? "light" : "dark")}: a card {tip.ActualWidth:0.#} wide is wider than the panel");
            }
        }

        if (rendered.Count == 0)
        {
            return;
        }

        var totalWidth = rendered.Sum(b => b.PixelWidth / scale) + gap * (rendered.Count + 1);
        var totalHeight = rendered.Max(b => b.PixelHeight / scale) + 2 * gap;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // Over the tile surface the cards actually float above, so the elevation
            // step reads the way it will in the app.
            dc.DrawRectangle(PanelTheme.Brush("TileBg", light), null,
                new Rect(0, 0, totalWidth, totalHeight));

            var x = gap;
            foreach (var card in rendered)
            {
                dc.DrawImage(card, new Rect(x, gap, card.PixelWidth / scale, card.PixelHeight / scale));
                x += card.PixelWidth / scale + gap;
            }
        }

        SavePng(
            VisualRenderer.ToBitmap(visual, totalWidth, totalHeight, scale),
            Path.Combine(dir, $"{name}-{(light ? "light" : "dark")}.png"));
    }

    /// <summary>Renders every icon state at 100% and 150% scaling sizes for visual verification.</summary>
    public static void RenderSamples(string dir)
    {
        Directory.CreateDirectory(dir);
        var states = SampleStates.IconStates(DateTimeOffset.UtcNow);

        foreach (var size in new[] { 16, 24 })  // 100% and 150% scaling
        {
            foreach (var light in new[] { false, true })
            {
                foreach (var (name, snapshot) in states)
                {
                    using var bmp = IconRenderer.Render(size, snapshot, light);
                    bmp.Save(Path.Combine(dir, $"{name}-{size}px-{(light ? "light" : "dark")}.png"));
                }
            }
        }
    }

    // ── shared plumbing ───────────────────────────────────────────────────────────

    /// <summary>
    /// Encodes and writes one PNG. Existed five times verbatim across the renderers.
    /// </summary>
    private static void SavePng(BitmapSource bitmap, string path)
    {
        var png = new PngBitmapEncoder();
        png.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        png.Save(stream);
    }

    /// <summary>
    /// Composites a transparent-cornered card over a flat backdrop, so its corner radius
    /// and border read the way they will on screen. Existed twice, identically bar the
    /// variable names, the menu and dialog samples.
    ///
    /// <para>The backdrop is a desktop stand-in rather than a panel surface, so it is one
    /// step outside the palette in each theme: light greys down, dark greys up. Taken from
    /// <see cref="PanelTheme"/> rather than restated as literals.</para>
    /// </summary>
    private static BitmapSource ComposeOnBackdrop(
        BitmapSource card, bool light, double scale = VisualRenderer.DefaultScale, double pad = 16)
    {
        var w = card.PixelWidth / scale;
        var h = card.PixelHeight / scale;

        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(PanelTheme.Brush("Backdrop", light), null,
                new Rect(0, 0, w + 2 * pad, h + 2 * pad));
            dc.DrawImage(card, new Rect(pad, pad, w, h));
        }

        return VisualRenderer.ToBitmap(visual, w + 2 * pad, h + 2 * pad, scale);
    }

    /// <summary>
    /// Samples the disclosure fold on the real desktop, frame by frame.
    ///
    /// <para>Motion is the one thing an offscreen render cannot show: <c>--popup-samples</c>
    /// freezes one mid-fold frame, which proves the geometry clips correctly and says nothing
    /// about whether the transition <i>runs</i>. What can go wrong here is not a wrong pixel,
    /// it is a missed completion, this app has shipped one, and the symptom was a surface
    /// left visible at zero opacity with a dead tray icon (<see cref="FlyoutAnimation"/>).
    /// The fold's equivalent is a body pinned at whatever height the animation stopped on,
    /// no longer growing with its own content, and a <c>SizeChanged</c> handler re-docking
    /// the window for the rest of the session.</para>
    ///
    /// <para>So the trace records, every 40 ms: the body's height, the window's height, and
    /// the window's <b>bottom edge</b>. Three claims are readable from it, the height moves
    /// through intermediate values rather than jumping, the bottom edge does not move while
    /// it does (the fold grows upward out of the docked corner), and both ends settle back
    /// to a self-sizing body. It is run twice, because the second fold is the one that
    /// inherits any state the first left behind.</para>
    ///
    /// <para>Then twice more with a second click mid-opening, during the fold and after it while
    /// the last rows arrive. Both end closed, which is what that click asked for.</para>
    ///
    /// <para>And once with the click reversing a CLOSE: open, start closing, click again partway.
    /// That is the case that found the fold snapping to the wrong height, so it is read, not just
    /// traced: the frames that follow the click must carry on from the height it caught and not
    /// sit still or jump away from it, and the fold must end open.</para>
    ///
    /// <para>It drives the real switch, so "open" is the Overall table and "closed" the Output
    /// one, and every timing allows for the old rows leaving before the height moves.</para>
    ///
    /// <para>Last, the block's flip, which changes the height the same way
    /// (<see cref="MotionChecks.CheckFlipHeight"/>).</para>
    /// </summary>
    public static void RunFoldCheck(string dir, Action shutdown)
    {
        Directory.CreateDirectory(dir);
        var report = new System.Text.StringBuilder();

        // The tables change at once, so there is no fold to judge, and saying the claims held
        // would be saying something nobody measured. The block's turn is still checked.
        if (!PopupLocalBlock.TablesFold)
        {
            foreach (var claim in FoldClaims)
            {
                report.AppendLine($"NOT RUN {claim,-49} the tables do not fold");
            }

            MotionChecks.CheckFlipHeight(report, flipPass =>
            {
                report.AppendLine($"RESULT: {(flipPass ? "NOT RUN for the fold, PASS for the flip" : "FAIL")}");
                File.WriteAllText(Path.Combine(dir, "fold-check.txt"), report.ToString());
                shutdown();
            });
            return;
        }

        // Minimal fixture: nothing else in the panel affects the table's height.
        var composition = new TokenComposition(1_400, 1_300_000, 11_300_000, 128_600);
        var stats = new PanelStatistics(
            TokensToday: composition.Total,
            Tokens31Days: 684_600_000,
            RecordedDays: 10, WindowDays: 31, DailySeries: [],
            CreditTokens31Days: 0)
        {
            EstTodayValue = new(9.36m, UsageValueStatus.Estimated),
            Est31DaysValue = new(492.52m, UsageValueStatus.Estimated),
            CompositionToday = composition,
        };

        var snapshot = new UsageSnapshot(
            DataSource.Live,
            UsageSnapshot.Percent(25),
            UsageSnapshot.Percent(3),
            UsageSnapshot.Instant(DateTimeOffset.UtcNow.AddHours(3)),
            UsageSnapshot.Instant(DateTimeOffset.UtcNow),
            UsageSnapshot.Instant(null));

        // Pinned: the check must not lose the panel to a deactivation halfway through the
        // sequence. Pinning suppresses the ENTRANCE animation, not this one, so the trace
        // carries the fold alone rather than the fold on top of the panel still arriving.
        var popup = new PopupWindow { PinForVerification = true };
        popup.ShowNearTrayIcon(snapshot, stats,
            new ClaudeAccount("Verification", "sample@example.com", "claude_pro", "sample-org"));

        // Sampled per rendered frame, not on a DispatcherTimer. The first attempt used a
        // 40 ms timer and produced a trace showing the fold already finished at its first
        // sample, a timer competing with the layout passes the fold itself causes drifts
        // exactly when there is something to measure, which is the one moment it must not.
        var foldOpenMs = PanelMotion.Ms(PanelMotion.FoldOpenBaseMs);
        var leaveMs = PanelMotion.Ms(PanelMotion.RowsCloseFadeBaseMs);

        // The headings are row 0, so the Overall table's last row is at the count, not one before.
        var lastRowEndMs = PanelMotion.RowStartMs(PanelMotion.BreakdownRowCount)
                           + PanelMotion.Ms(PanelMotion.RowFadeBaseMs);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var phase = Phase.WarmUp;
        double? secondClickAtMs = null;
        double heightBeforeClick = 0;
        List<(double Ms, double Height)>? afterReversal = null;
        var settledHeights = new Dictionary<Phase, double>();
        var frames = new List<(long Ms, System.Drawing.Bitmap Image)>();
        var capture = System.Drawing.Rectangle.Empty;

        void Record() =>
            report.AppendLine($"{phase,-14} {clock.ElapsedMilliseconds,4} ms  " +
                              $"body={popup.DisclosureHeight,6:0.0} " +
                              $"window={popup.ActualHeight,6:0.0} " +
                              $"bottom={popup.Top + popup.ActualHeight,7:0.0}");

        // Re-entrancy guard, and it is not defensive programming: laying the panel out inside
        // a toggle raises Rendering again from within this handler, so the first version
        // cascaded two phase changes in one frame, it folded twice where it meant to fold
        // once, and wrote a filmstrip labelled "expand" that shows a collapse. A trace that
        // mislabels what it recorded is worse than no trace.
        var folding = false;

        void Fold()
        {
            folding = true;
            try
            {
                popup.ToggleMeasureForVerification();
            }
            finally
            {
                folding = false;
            }
        }

        void OnFrame(object? sender, EventArgs e)
        {
            if (folding)
            {
                return;
            }

            Record();

            // Rendered frames only, never the height read in the turn of the click: that turn
            // has not run a frame, so the pinned height it reads is the one the click just read,
            // whatever the animation goes on to do.
            if (afterReversal is not null && clock.ElapsedMilliseconds <= ReversalWindowMs(foldOpenMs))
            {
                afterReversal.Add((clock.ElapsedMilliseconds, popup.DisclosureHeight));
            }

            // The screen, not the visual tree. What the numbers above cannot answer is whether
            // any frame between them was ever WRONG, a window resized before it is re-docked
            // presents one frame in the taskbar, and an offscreen render of the same tree shows
            // a perfect panel. Grabbing the pixels the compositor actually put on the display
            // is the only instrument that sees it.
            if (phase is Phase.CaptureExpand or Phase.CaptureCollapse && frames.Count < 40)
            {
                frames.Add((clock.ElapsedMilliseconds, Grab(capture)));
            }

            if (secondClickAtMs is { } clickAt)
            {
                if (clock.ElapsedMilliseconds >= clickAt)
                {
                    secondClickAtMs = null;
                    report.AppendLine($"{phase,-14} second click");
                    heightBeforeClick = popup.DisclosureHeight;
                    clock.Restart();
                    Fold();
                    afterReversal = phase == Phase.ReverseCloses ? [] : null;
                }

                return;
            }

            // Each fold is given its own time and a margin, so the settled state is part of
            // every phase rather than assumed. Opening lasts until the last row has arrived.
            var settle = leaveMs + (phase is Phase.WarmUp or Phase.CaptureExpand or Phase.ReverseOpens or Phase.ReverseCloses
                ? Math.Max(foldOpenMs, lastRowEndMs)
                : PanelMotion.Ms(PanelMotion.FoldCloseBaseMs));

            if (clock.ElapsedMilliseconds < settle + FoldSettleMarginMs)
            {
                return;
            }

            settledHeights[phase] = popup.DisclosureHeight;

            switch (phase)
            {
                // The warm-up fold is not thrown away for tidiness: the SECOND fold is the one
                // that inherits whatever the first left behind, which is the rule --toggle-check
                // and --menu-check both exist to enforce. It also settles the geometry the
                // capture rectangle is cut from.
                case Phase.WarmUp:
                    // Cut from the open panel, so the band holds the fold at its tallest.
                    capture = ScreenRect(popup, margin: 12);
                    phase = Phase.WarmDown;
                    break;

                case Phase.WarmDown:
                    phase = Phase.CaptureExpand;
                    break;

                case Phase.CaptureExpand:
                    SaveFilmstrip(frames, Path.Combine(dir, "fold-expand.png"));
                    frames.Clear();
                    phase = Phase.CaptureCollapse;
                    break;

                case Phase.CaptureCollapse:
                    SaveFilmstrip(frames, Path.Combine(dir, "fold-collapse.png"));
                    phase = Phase.SecondClickInFold;
                    secondClickAtMs = leaveMs + foldOpenMs / 2;
                    break;

                case Phase.SecondClickInFold:
                    phase = Phase.SecondClickInRows;
                    secondClickAtMs = leaveMs + (foldOpenMs + lastRowEndMs) / 2;
                    break;

                case Phase.SecondClickInRows:
                    phase = Phase.ReverseOpens;
                    break;

                // Open and at rest: the height every later reading is compared with, and the
                // start of the close the next click turns round. Later than half way, because the
                // accelerating curve barely moves in its first half and a click there would find
                // the fold where it began.
                case Phase.ReverseOpens:
                    phase = Phase.ReverseCloses;
                    secondClickAtMs = leaveMs + PanelMotion.Ms(PanelMotion.FoldCloseBaseMs) * ReverseClosingAt;
                    break;

                default:
                    CompositionTarget.Rendering -= OnFrame;
                    var pass = ReportFoldVerdict(
                        report, settledHeights, heightBeforeClick, afterReversal ?? [], foldOpenMs);
                    popup.Close();

                    // The block's flip is the other thing that moves the panel's height.
                    MotionChecks.CheckFlipHeight(report, flipPass =>
                    {
                        report.AppendLine($"RESULT: {(pass && flipPass ? "PASS" : "FAIL")}");
                        File.WriteAllText(Path.Combine(dir, "fold-check.txt"), report.ToString());
                        shutdown();
                    });
                    return;
            }

            // Restarted BEFORE the fold, not after: the fold renders synchronously, and a
            // clock started afterwards has already missed the frames it is timing.
            clock.Restart();
            Fold();
        }

        CompositionTarget.Rendering += OnFrame;
        Fold();
    }

    /// <summary>What <see cref="ReportFoldVerdict"/> claims, in its order.</summary>
    private static readonly string[] FoldClaims =
    [
        "the two views differ in height",
        "a click mid-opening ends closed (in the fold)",
        "a click mid-opening ends closed (in the rows)",
        "the click reversing a close lands mid-fold",
        "the fold continues from the height on screen",
        "the reversed close ends open",
    ];

    private enum Phase
    {
        WarmUp, WarmDown, CaptureExpand, CaptureCollapse, SecondClickInFold, SecondClickInRows,
        ReverseOpens, ReverseCloses,
    }

    /// <summary>How long past a fold's own time <c>--fold-check</c> keeps sampling.</summary>
    private const double FoldSettleMarginMs = 200;

    /// <summary>How far into a close the reversing click lands, as a share of the close.</summary>
    private const double ReverseClosingAt = 0.75;

    /// <summary>How far two heights can differ and still be the same height, in DIP.</summary>
    private const double FoldHeightToleranceDip = 1;

    /// <summary>
    /// How long after the reversing click its frames are judged, as a share of the fold's open
    /// time. A fold that carries on has moved by then and a frame can be this late on a loaded
    /// machine without the real code failing.
    /// </summary>
    private const double ReversalWindowShare = 0.25;

    private static double ReversalWindowMs(double foldOpenMs) => foldOpenMs * ReversalWindowShare;

    /// <summary>
    /// States what the fold's end states and its reversed close add up to, and returns whether
    /// they hold. The trace above is for a person; these are the claims a machine can make.
    /// </summary>
    private static bool ReportFoldVerdict(
        System.Text.StringBuilder report, Dictionary<Phase, double> settled, double before,
        List<(double Ms, double Height)> frames, double foldOpenMs)
    {
        var open = settled[Phase.ReverseOpens];
        var closed = settled[Phase.WarmDown];
        var pass = true;

        void Claim(string what, bool holds, string measured, bool needsMotion = false)
        {
            // With Windows' animation setting off nothing is ever mid-fold, so a claim about a
            // click landing in one is the machine's setting and not the fold's fault.
            if (needsMotion && !WpfMotion.AnimationsOn)
            {
                report.AppendLine($"NOT RUN {what,-49} animations are off");
                return;
            }

            pass &= holds;
            report.AppendLine($"{(holds ? "ok  " : "FAIL")} {what,-52} {measured}");
        }

        bool Closed(Phase p) => Math.Abs(settled[p] - closed) <= FoldHeightToleranceDip;
        string H(double height) => $"{height:0.0}";

        report.AppendLine();
        Claim(FoldClaims[0], open > closed + FoldHeightToleranceDip, $"open={H(open)} closed={H(closed)}");
        Claim(FoldClaims[1], Closed(Phase.SecondClickInFold),
            $"height={H(settled[Phase.SecondClickInFold])}");
        Claim(FoldClaims[2], Closed(Phase.SecondClickInRows),
            $"height={H(settled[Phase.SecondClickInRows])}");
        Claim(FoldClaims[3],
            before > closed + FoldHeightToleranceDip && before < open - FoldHeightToleranceDip,
            $"height={H(before)} between {H(closed)} and {H(open)}", needsMotion: true);

        // The frames after the click, on the curve the fold opens by from where it stood: the
        // first of them has moved (a fold that sits still is the one that ignored the height on
        // screen), and none has fallen below the start or run past what the curve reaches by
        // then (one that restarts from the wrong end). Reached by the window's end rather than
        // by each frame's own time, because a late frame is not a fault.
        var windowMs = ReversalWindowMs(foldOpenMs);
        var reach = before + (open - before) * PanelMotion.Decelerate.ValueAt(2 * windowMs / foldOpenMs);
        var moved = frames.Any(f => f.Height > before + FoldHeightToleranceDip);
        var strayed = frames.Where(f => f.Height < before - FoldHeightToleranceDip || f.Height > reach + FoldHeightToleranceDip)
            .Select(f => (f.Ms, f.Height)).ToList();
        Claim(FoldClaims[4],
            frames.Count > 0 && moved && strayed.Count == 0,
            $"from {H(before)}, {frames.Count} frames, " +
            (strayed.Count > 0 ? $"left {H(before)}..{H(reach)} at {strayed[0].Ms:0} ms ({H(strayed[0].Height)})"
                : moved ? $"rose to {H(frames.Max(f => f.Height))}" : "never moved"),
            needsMotion: true);
        Claim(FoldClaims[5],
            Math.Abs(settled[Phase.ReverseCloses] - open) <= FoldHeightToleranceDip,
            $"height={H(settled[Phase.ReverseCloses])}");
        return pass;
    }

    /// <summary>
    /// The panel's place on the physical screen, with room for it to grow. Device pixels, not
    /// DIPs: <c>Window.Top</c> and friends are device-independent, and on a scaled display
    /// handing those straight to a screen grab captures the wrong part of the desktop.
    /// </summary>
    private static System.Drawing.Rectangle ScreenRect(PopupWindow window, double margin)
    {
        var scale = PresentationSource.FromVisual(window)?.CompositionTarget?.TransformToDevice.M11 ?? 1;

        // The band that moves, not the whole panel: everything above the disclosure row is
        // 400 px of figures that only translate, and tiling eight copies of it costs the
        // resolution the fold itself needs to be judged at. The row's own screen position is
        // taken from the OPEN panel, and the band runs from there to below the docked edge,
        // so it holds the fold at full extent and shows the taskbar the panel must never
        // cross.
        var left = (window.Left - margin) * scale;
        var top = window.DisclosureScreenTop - margin * scale;
        var width = (window.ActualWidth + 2 * margin) * scale;
        var height = (window.Top + window.ActualHeight + margin) * scale - top;

        return new System.Drawing.Rectangle(
            (int)Math.Round(left), (int)Math.Round(top),
            (int)Math.Round(width), (int)Math.Round(height));
    }

    private static System.Drawing.Bitmap Grab(System.Drawing.Rectangle rect)
    {
        var bitmap = new System.Drawing.Bitmap(Math.Max(1, rect.Width), Math.Max(1, rect.Height));
        using var g = System.Drawing.Graphics.FromImage(bitmap);
        g.CopyFromScreen(rect.Location, System.Drawing.Point.Empty, rect.Size);
        return bitmap;
    }

    /// <summary>
    /// Lays the captured frames out as a filmstrip, in order, each stamped with the
    /// millisecond it was taken. Read left to right: even steps and a still bottom edge are
    /// the fold working; a frame out of line is the one worth explaining.
    /// </summary>
    private static void SaveFilmstrip(
        List<(long Ms, System.Drawing.Bitmap Image)> frames, string path)
    {
        if (frames.Count == 0)
        {
            return;
        }

        // Nine evenly spaced frames: a 60 Hz display gives dozens over a fold, which tiled at a
        // legible size is wider than anything can be looked at.
        var stride = Math.Max(1, frames.Count / 9);
        var chosen = frames.Where((_, i) => i % stride == 0).Take(9).ToList();
        const int gap = 6;
        const int label = 16;

        var cellW = chosen.Max(f => f.Image.Width);
        var cellH = chosen.Max(f => f.Image.Height);
        var sheet = new System.Drawing.Bitmap(
            chosen.Count * (cellW + gap) + gap, cellH + label + 2 * gap);

        using (var g = System.Drawing.Graphics.FromImage(sheet))
        using (var font = new System.Drawing.Font("Segoe UI", 8))
        {
            g.Clear(System.Drawing.Color.FromArgb(24, 24, 24));

            var x = gap;
            foreach (var (ms, image) in chosen)
            {
                g.DrawImage(image, x, gap + label);
                g.DrawString($"{ms} ms", font, System.Drawing.Brushes.White, x, gap);
                x += cellW + gap;
            }
        }

        sheet.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        sheet.Dispose();

        foreach (var (_, image) in frames)
        {
            image.Dispose();
        }
    }

    /// <summary>
    /// Exercises every menu row the way a user does, repeatedly: open the flyout, activate a
    /// row, let it close, open it again. A single activation of a single row can never catch
    /// this class of fault, the flyout carries state across opens (`_closing`, `_closedAt`)
    /// and it is the SECOND and third cycles that expose it, exactly as `--toggle-check`
    /// exists because the panel's toggle only broke on the second open.
    ///
    /// Handlers here only record. The point is the plumbing from a row to its event, running
    /// the real actions would exit the app halfway through and download an installer.
    /// </summary>
    public static void RunMenuCheck(string path, Action shutdown)
    {
        var report = new System.Text.StringBuilder();
        var fired = new Dictionary<string, int>
        {
            ["diagnostics"] = 0, ["updates"] = 0, ["exit"] = 0,
        };

        var menu = new MenuWindow
        {
            SetRunAtStartup = enable => enable,          // no registry writes in a check
            SetNotifyOnThreshold = enable => enable,
            SetThresholdPercent = percent => percent,    // and no settings writes
            SetUpdateAutomatically = enable => enable,
        };
        menu.CopyDiagnosticsRequested += (_, _) => fired["diagnostics"]++;
        menu.CheckForUpdatesRequested += (_, _) => fired["updates"]++;
        menu.ExitRequested += (_, _) => fired["exit"]++;

        // Every open re-populates from these, so each cycle starts from every tick ON and a
        // toggle within the cycle must flip its row to OFF. canAuto is forced true so the
        // automatic-update row is present to be toggled whatever this build actually is,
        // the check is exercising the row, not the install policy.
        void Open() => menu.ShowDocked(new MenuWindow.MenuState(
            RunAtStartup: true,
            NotifyOnThreshold: true,
            ThresholdPercent: 70,
            UpdateAutomatically: true,
            CanUpdateAutomatically: true,
            Version: UpdateService.CurrentVersion));

        bool Ticked(MenuWindow.MenuRow row) => menu.RowIsChecked(row);

        void Record(string label) =>
            report.AppendLine($"{label,-42} visible={menu.IsVisible,-5} closing={menu.IsClosing,-5} " +
                              $"ticks=[startup {Ticked(MenuWindow.MenuRow.Startup),-5} " +
                              $"auto {Ticked(MenuWindow.MenuRow.UpdateAuto),-5} " +
                              $"notify {Ticked(MenuWindow.MenuRow.Notify),-5}] " +
                              $"threshold=[{menu.ThresholdLabel,-4} open {menu.ThresholdOptionsOpen,-5}] " +
                              $"fired=[diag {fired["diagnostics"]}, upd {fired["updates"]}, exit {fired["exit"]}]");

        // A toggle row renders what its setter RETURNS, not what was requested, the whole
        // point being that a failed registry write must not draw a tick that lies about the
        // machine. Nothing verified the tick actually followed, so verify it: with identity
        // setters here, a toggle that leaves its row unchanged means the plumbing from the
        // row through the setter to the glyph is broken.
        //
        // Checked on the FOLLOWING step, not inline. InvokeRow goes through the button's
        // automation peer, which raises Click on a later dispatcher turn, so the tick has
        // not moved by the time InvokeRow returns, and comparing immediately reports every
        // toggle as broken. (It did: the first version of this counter said 0 of 6 while
        // the recorded tick states plainly showed all six flipping.)
        var toggleFlips = 0;
        var toggleAttempts = 0;
        (MenuWindow.MenuRow Row, bool Before)? pendingToggle = null;

        // The threshold selector's three properties, counted per cycle (issue #141).
        //
        // A cycle only counts as an attempt if the flyout was actually open when the threshold
        // phase began. It sometimes is not: the flyout takes the foreground on Show, and on the
        // first cycle of a freshly launched process something else occasionally still holds it,
        // so the window is deactivated and dismisses itself before these steps run. That is the
        // condition issue #11 is about and it is not what this counter is measuring, counting
        // it as a failure would make the check fail for a reason unrelated to the selector.
        // Skipped cycles are reported rather than quietly dropped.
        var thresholdAttempts = 0;
        var thresholdSkipped = 0;
        var listOpened = 0;
        var choiceApplied = 0;
        var drawnWhileExpanded = 0;
        var notifyTickBeforeThreshold = false;
        var thresholdCycleUsable = false;

        void SettleToggle()
        {
            if (pendingToggle is not { } pending)
            {
                return;
            }

            pendingToggle = null;
            toggleAttempts++;
            if (Ticked(pending.Row) != pending.Before)
            {
                toggleFlips++;
            }
        }

        void CheckedToggle(MenuWindow.MenuRow row)
        {
            SettleToggle();                     // the previous toggle has had a turn by now
            pendingToggle = (row, Ticked(row));
            menu.InvokeRow(row);
        }

        // Each action row, three times over, with a full open/close cycle between, plus the
        // toggle rows, which must NOT close the flyout, and a click-away dismissal.
        var steps = new List<(string Label, Action Do)>();
        for (var cycle = 1; cycle <= 3; cycle++)
        {
            var n = cycle;
            foreach (var row in new[] { MenuWindow.MenuRow.Updates, MenuWindow.MenuRow.Diagnostics })
            {
                steps.Add(($"cycle {n}: open before {row}", Open));
                steps.Add(($"cycle {n}: activate {row}", () => menu.InvokeRow(row)));
                steps.Add(($"cycle {n}: settled after {row}", () => { }));
            }

            steps.Add(($"cycle {n}: open for toggles", Open));
            steps.Add(($"cycle {n}: toggle Run at startup", () => CheckedToggle(MenuWindow.MenuRow.Startup)));
            steps.Add(($"cycle {n}: toggle Update automatically", () => CheckedToggle(MenuWindow.MenuRow.UpdateAuto)));
            steps.Add(($"cycle {n}: toggle Notify", () => CheckedToggle(MenuWindow.MenuRow.Notify)));
            steps.Add(($"cycle {n}: toggles left it open", SettleToggle));

            // The threshold selector (issue #141). Three properties that a still cannot show
            // and a single activation cannot catch: the pill opens the list, choosing a value
            // closes it and moves the label, and NEITHER action dismisses the flyout or
            // flips the Notify tick, the pill is nested inside the Notify row, so a click
            // that failed to mark itself handled would silently switch notifications off.
            //
            // Checked on the FOLLOWING step for the same reason the toggles are: InvokeButton
            // goes through the automation peer, which raises Click on a later dispatcher turn.
            steps.Add(($"cycle {n}: open threshold list", () =>
            {
                thresholdCycleUsable = menu.IsVisible && !menu.IsClosing;
                if (thresholdCycleUsable)
                {
                    thresholdAttempts++;
                }
                else
                {
                    thresholdSkipped++;
                }

                notifyTickBeforeThreshold = Ticked(MenuWindow.MenuRow.Notify);
                menu.InvokeThresholdPill();
            }));
            steps.Add(($"cycle {n}: list open, flyout alive", () =>
            {
                if (thresholdCycleUsable && menu.ThresholdOptionsOpen && menu.IsVisible && !menu.IsClosing)
                {
                    listOpened++;
                }

                // The open list must have finished its fold, not just be logically open: let go
                // of the height the fold pinned, every row at full strength, the chevron turned.
                // Every logical assertion above passes with a fold that is stuck part way.
                if (thresholdCycleUsable && MotionChecks.ListMiss(menu.ThresholdList, open: true) is null)
                {
                    drawnWhileExpanded++;
                }
            }));
            steps.Add(($"cycle {n}: choose 90%", () => menu.InvokeThresholdOption(90)));
            steps.Add(($"cycle {n}: chosen, list closed", () =>
            {
                if (thresholdCycleUsable
                    && !menu.ThresholdOptionsOpen
                    && menu.IsVisible && !menu.IsClosing
                    && menu.ThresholdLabel == "90%"
                    && Ticked(MenuWindow.MenuRow.Notify) == notifyTickBeforeThreshold)
                {
                    choiceApplied++;
                }
            }));

            steps.Add(($"cycle {n}: dismiss (click-away)", menu.DismissNow));
            steps.Add(($"cycle {n}: settled after dismiss", () => { }));
        }

        var step = 0;
        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
        timer.Tick += (_, _) =>
        {
            if (step > 0)
            {
                Record(steps[step - 1].Label);
            }

            if (step == steps.Count)
            {
                timer.Stop();
                var expected = 3;
                report.AppendLine();
                report.AppendLine($"activations of 'Check for updates…' : {fired["updates"]} of {expected} expected");
                report.AppendLine($"activations of 'Copy diagnostics'   : {fired["diagnostics"]} of {expected} expected");
                report.AppendLine($"toggles that moved their tick       : {toggleFlips} of {toggleAttempts} expected");
                report.AppendLine($"pill opened the list, flyout alive  : {listOpened} of {thresholdAttempts} expected"
                                  + (thresholdSkipped > 0
                                      ? $"  ({thresholdSkipped} cycle(s) skipped, flyout was not open, see #11)"
                                      : ""));
                report.AppendLine($"choice applied, list closed, tick   : {choiceApplied} of {thresholdAttempts} expected");
                report.AppendLine($"fold finished, rows at full strength : {drawnWhileExpanded} of {thresholdAttempts} expected");
                var pass = fired["updates"] == expected
                           && fired["diagnostics"] == expected
                           && toggleFlips == toggleAttempts
                           // At least one cycle must have been testable, or this passes vacuously.
                           && thresholdAttempts > 0
                           && listOpened == thresholdAttempts
                           && choiceApplied == thresholdAttempts
                           && drawnWhileExpanded == thresholdAttempts;
                report.AppendLine($"RESULT: {(pass ? "PASS" : "FAIL")}");
                File.WriteAllText(path, report.ToString());
                shutdown();
                return;
            }

            steps[step++].Do();
        };
        timer.Start();
    }
}
