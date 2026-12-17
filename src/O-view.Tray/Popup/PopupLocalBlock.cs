using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using OView.App.Rendering;
using OView.Core.Models;
using OView.Presentation.Panel;
using OView.Presentation.Text;
using Button = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Point = System.Windows.Point;
using RadioButton = System.Windows.Controls.RadioButton;
using Size = System.Windows.Size;

namespace OView.Tray.Popup;

/// <summary>What the local block shows for the chosen view: both faces' content, and which one is on.</summary>
internal sealed record LocalBlockContent(
    PanelFace Face, PanelMeasure Measure, PanelChartsFaceView Charts, PanelBreakdownFaceView Breakdown, PanelLocalFooterView Footer, string? Note)
{
    public bool ShowsModels => Face == PanelFace.Models;
}

/// <summary>
/// The "On this machine" block: the title and its line with the flip tag, the face the reader
/// chose (<see cref="PopupChartsFace"/> or <see cref="PopupModelFace"/>), the caveats that apply, and the
/// footer with the Output | Overall switch.
///
/// <para>Every word and figure is read from the view models <see cref="PanelSections"/> built for
/// the chosen measure. What pressing the switch means is decided there too: a segment carries the
/// whole view it gives, and this class hands that back to the window to store and redraw. The
/// flip tag changes the face of that same view.</para>
///
/// <para>Like the plan block, it is flat on the panel, and its gaps follow the density's
/// <see cref="PanelDensity.SpacingScale"/> and its chart the <see cref="PanelDensity.GraphScale"/>,
/// so a short display tightens this block by the proportion it tightens the rest.</para>
///
/// <para><b>The flip tag turns the block over</b> with the tile's crossfade: the two faces sit in
/// one cell, the height is pinned on that cell and moved to the new face's, and every part starts
/// from what is on screen, so a second press turns the block round where it stands.</para>
/// </summary>
/// <param name="refitForPendingGrowth">Re-fits the panel for height the block is about to gain or lose.</param>
/// <param name="redock">Re-docks the panel at its current height.</param>
internal sealed class PopupLocalBlock(
    Window owner, Border block, LetterSpacedText title, TextBlock subtitle,
    Button flipTag, Border hoverCue, Grid faces,
    FrameworkElement chartsFaceHost, PopupChartsFace chartsFace,
    FrameworkElement modelFaceHost, PopupModelFace modelFace,
    TextBlock windowCaveat, TextBlock scopeNote,
    FrameworkElement footer, TextBlock footerCaveat,
    RadioButton outputSegment, RadioButton overallSegment, Border highlight,
    Action<PanelViewChoice> choose, Action<double> refitForPendingGrowth, Action redock)
{
    /// <summary>Space from the face to the footer.</summary>
    private const double FooterGapDip = 8;

    /// <summary>How long after its last animation a flip is settled by the timer.</summary>
    private const double SettleMarginMs = 150;

    /// <summary>The hover outline's strength, on its brush because its opacity is what fades.</summary>
    private const double CueOutlineStrength = 0.35;

    /// <summary>One half turn of the two-arrow mark.</summary>
    private const double HalfTurnDegrees = 180;

    private static readonly double HighlightMs = PanelMotion.Ms(PanelMotion.SwitchHighlightBaseMs);
    private static readonly double FaceOutMs = PanelMotion.Ms(PanelMotion.TileFaceOutBaseMs);
    private static readonly double FaceInMs = PanelMotion.Ms(PanelMotion.TileFaceInBaseMs);
    private static readonly double FaceInDelayMs = PanelMotion.Ms(PanelMotion.TileFaceInDelayBaseMs);
    private static readonly double MarkTurnMs = PanelMotion.Ms(PanelMotion.TileGlyphTurnBaseMs);
    private static readonly double FlipHeightMs = PanelMotion.Ms(PanelMotion.BlockFlipHeightBaseMs);

    private readonly TranslateTransform _highlightOffset = (TranslateTransform)highlight.RenderTransform;
    private readonly TranslateTransform _chartsShift = new();
    private readonly TranslateTransform _modelShift = new();
    private readonly SolidColorBrush _tagText = new();

    /// <summary>A flip is one gesture, so its height takes one figure and one curve both ways.</summary>
    private readonly DisclosureAnimation _faceHeight = new(
        owner, faces, chevron: null, FlipHeightMs, FlipHeightMs,
        new DisclosureRowMotion(_ => 0, 0, 0, 0), redock, PanelMotion.Decelerate)
    {
        Settled = () => faces.ClipToBounds = false,
    };

    private IReadOnlyList<PanelMeasureOption> _options = [];
    private bool _populating;
    private bool _showingModels;

    /// <summary>
    /// The measure each face was last filled for. A press on the switch fills only the face that
    /// is on or coming, so one a press catches leaving can be a measure behind.
    /// </summary>
    private (PanelMeasure Charts, PanelMeasure Models) _filled;

    /// <summary>Filled from the flip tag's template, which exists only once it is applied.</summary>
    private Border _tagFill = null!;

    /// <summary>
    /// Made here because a transform written in a template is frozen and cannot be animated. Its
    /// centre is the arrows' own drawing: a <c>Path</c>'s box includes its stroke, so 0.5,0.5 would be off.
    /// </summary>
    private readonly RotateTransform _markTurn = new() { CenterX = 4, CenterY = 5 };

    /// <summary>Half turns of the mark from its resting angle: one each for the face and the hover.</summary>
    private int _markTurns;
    private bool _cueOn;

    /// <summary>
    /// Which flip is the current one: a replaced fade can still raise <c>Completed</c> at its
    /// original time, and must not hide a face a later press has brought back.
    /// </summary>
    private int _flip;
    private DispatcherTimer? _flipSettle;

    /// <summary>Hooks up the switch; a method of its own for the reason <see cref="PopupDivergence.Start"/> is.</summary>
    public void Start()
    {
        // Checked fires on the segment being turned on only, so one handler per segment is one
        // handler per state, with nothing to read back off the group.
        outputSegment.Checked += (_, _) => Choose(0);
        overallSegment.Checked += (_, _) => Choose(1);

        // A segment's size comes from its label and the density, neither known until layout.
        outputSegment.SizeChanged += (_, _) => PlaceHighlight();
        overallSegment.SizeChanged += (_, _) => PlaceHighlight();

        outputSegment.IsKeyboardFocusedChanged += (_, _) => PlaceHighlight();
        overallSegment.IsKeyboardFocusedChanged += (_, _) => PlaceHighlight();

        flipTag.Click += (_, _) => Flip();
        chartsFace.Start();

        chartsFaceHost.RenderTransform = _chartsShift;
        modelFaceHost.RenderTransform = _modelShift;

        flipTag.ApplyTemplate();
        _tagFill = (Border)flipTag.Template.FindName("HoverFill", flipTag);
        ((UIElement)flipTag.Template.FindName("Mark", flipTag)).RenderTransform = _markTurn;
        flipTag.Foreground = _tagText;

        block.MouseEnter += (_, _) => ShowCue(true);
        block.MouseLeave += (_, _) => ShowCue(false);

        foreach (var segment in new[] { outputSegment, overallSegment })
        {
            segment.ApplyTemplate();
            segment.MouseEnter += (_, _) => UpdateHoverFill(segment, animate: true);
            segment.MouseLeave += (_, _) => UpdateHoverFill(segment, animate: true);

            // A press is never animated: the fill goes the moment the segment lights.
            segment.Checked += (_, _) => UpdateHoverFill(segment, animate: false);
            segment.Unchecked += (_, _) => UpdateHoverFill(segment, animate: false);
        }
    }

    /// <summary>
    /// Where the tables sit on the physical screen, so <c>--fold-check</c> can cut its filmstrip
    /// to the band that moves.
    /// </summary>
    public double TableScreenTop => modelFaceHost.PointToScreen(new Point(0, 0)).Y;

    /// <summary>The tables' current height, what <c>--fold-check</c> samples.</summary>
    public double TableHeight => modelFace.Tables.Height;

    /// <summary>The closing row's 31-day tokens, for <c>--motion-check</c>.</summary>
    public string? TableTotal => modelFace.Tables.WindowTotal;

    /// <summary>What the charts face shows now, mid-move included, for <c>--motion-check</c>.</summary>
    public PopupChartsFace.Shown ChartsReadout => chartsFace.Readout;

    /// <summary>Presses the segment that is not on, for <c>--fold-check</c>.</summary>
    public void ToggleMeasureForVerification() =>
        (_options.Count > 0 && _options[0].Selected ? overallSegment : outputSegment).IsChecked = true;

    /// <summary>
    /// Presses the flip tag by raising the <c>Click</c> the mouse and the keyboard both end in, at
    /// the moment <c>--motion-check</c> chooses.
    /// </summary>
    public void ClickFlipForVerification() => flipTag.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent, flipTag));

    /// <summary>
    /// What a flip or a fold has put on screen, for <c>--motion-check</c>. A collapsed face is reset to full
    /// opacity when the flip settles, so only a visible face's opacity is worth reading.
    /// </summary>
    public FlipReadout Readout => new(
        _showingModels, _flipSettle is not null,
        chartsFaceHost.Visibility, chartsFaceHost.Opacity,
        modelFaceHost.Visibility, modelFaceHost.Opacity,
        _faceHeight.IsMoving || !double.IsNaN(faces.Height) || modelFace.Tables.IsFolding || !double.IsNaN(modelFaceHost.Height),
        faces.ClipToBounds || modelFaceHost.ClipToBounds);

    /// <summary>See <see cref="Readout"/>.</summary>
    public readonly record struct FlipReadout(
        bool ShowingModels, bool Flipping,
        Visibility Charts, double ChartsOpacity,
        Visibility Models, double ModelsOpacity,
        bool HeightPinned, bool Clipped);

    public void Populate(LocalBlockContent content)
    {
        _highlightOffset.BeginAnimation(TranslateTransform.XProperty, null);
        highlight.BeginAnimation(FrameworkElement.WidthProperty, null);

        // Every open shows the remembered view settled, whatever a closed panel was in the middle of.
        SettleFaces();
        _faceHeight.Apply(expanded: true);
        faces.ClipToBounds = false;
        ResetCue();

        ShowWords(content);
        ShowFace(content);
        PlaceHighlight();
    }

    /// <summary>
    /// The switch was pressed: the words change at once, because a figure is real from its first
    /// frame, while the highlight, the rings and the chart's bars move to the new view from
    /// wherever they are on screen, or the tables fold to it. The flip tag lands here too.
    /// Everything happens at once with Windows' animations off.
    /// </summary>
    public void SwitchTo(LocalBlockContent content)
    {
        var turning = _showingModels != content.ShowsModels;

        ShowWords(content);
        SlideHighlight();

        if (turning && PanelMotion.Runs(WpfMotion.AnimationsOn, FaceInMs))
        {
            Turn(content);
            return;
        }

        // The switch pressed mid-flip: the block keeps turning and lands on the new measure.
        if (!turning && _flipSettle is not null)
        {
            Retarget(content);
            return;
        }

        if (turning)
        {
            ShowFace(content);
        }
        else if (content.ShowsModels)
        {
            // Re-fits and re-docks for itself, before its height moves.
            _filled.Models = content.Measure;
            modelFace.Tables.SwitchTo(content.Breakdown);
            return;
        }
        else
        {
            ChangeMeasure(content);
        }

        // On either face: the models can come in another order, which the legend may wrap differently.
        refitForPendingGrowth(0);
        redock();
    }

    /// <summary>A frame of the press at <paramref name="atMs"/> after it, for a verification render.</summary>
    public void ApplyPartialSwitch(LocalBlockContent content, double atMs)
    {
        var fromX = _highlightOffset.X;
        var fromWidth = highlight.Width;

        ShowWords(content);
        PlaceHighlight();

        var travel = PanelMotion.Decelerate.ValueAt(atMs / HighlightMs);
        _highlightOffset.X = fromX + (_highlightOffset.X - fromX) * travel;
        highlight.Width = fromWidth + (highlight.Width - fromWidth) * travel;

        if (content.ShowsModels)
        {
            modelFace.Tables.ApplyPartialSwitch(content.Breakdown, atMs);
        }
        else
        {
            chartsFace.ApplyPartialSwitch(content.Charts, atMs);
        }
    }

    /// <summary>The block's half of the fills that play as the panel arrives; the plan bars are <see cref="PopupMeter.Arrive"/>.</summary>
    public void Arrive()
    {
        if (_showingModels)
        {
            modelFace.FillIn(PanelMotion.ModelRowOpenStartMs);
        }
        else
        {
            chartsFace.FillIn(PanelMotion.Ms(PanelMotion.DoughnutSweepOpenDelayBaseMs), PanelMotion.ChartBarStartMs);
        }
    }

    private void ShowWords(LocalBlockContent content)
    {
        var (charts, breakdown, footerView) = (content.Charts, content.Breakdown, content.Footer);

        title.Text = charts.Title.ToUpperInvariant();
        AutomationProperties.SetName(title, charts.Title);
        subtitle.Text = content.ShowsModels ? breakdown.Subtitle : charts.Subtitle;
        flipTag.Content = content.ShowsModels ? breakdown.FlipLabel : charts.FlipLabel;

        // Under the face and flush right, so it ends beneath the 31-day figures it qualifies.
        PopupText.SetLine(windowCaveat, content.ShowsModels ? breakdown.WindowCaveat : charts.WindowCaveat);
        PopupText.SetLine(scopeNote, content.Note ?? "");
        footerCaveat.Text = footerView.Caveat;

        _options = footerView.Options;
        _populating = true;
        outputSegment.Content = _options[0].Label;
        outputSegment.IsChecked = _options[0].Selected;
        overallSegment.Content = _options[1].Label;
        overallSegment.IsChecked = _options[1].Selected;
        _populating = false;
    }

    /// <summary>Shows the face the view asks for, filled and at rest.</summary>
    private void ShowFace(LocalBlockContent content)
    {
        modelFace.Tables.EndFold();
        _showingModels = content.ShowsModels;
        chartsFaceHost.Visibility = _showingModels ? Visibility.Collapsed : Visibility.Visible;
        modelFaceHost.Visibility = _showingModels ? Visibility.Visible : Visibility.Collapsed;

        FillFace(content);
    }

    private void FillFace(LocalBlockContent content)
    {
        if (content.ShowsModels)
        {
            _filled.Models = content.Measure;
            modelFace.Tables.Populate(content.Breakdown);
        }
        else
        {
            _filled.Charts = content.Measure;
            chartsFace.Populate(content.Charts);
        }
    }

    /// <summary>
    /// The face on show or coming takes the other measure's figures: the charts moving from where
    /// they are, the tables at once, because the block is turning and its height is spoken for.
    /// </summary>
    private void ChangeMeasure(LocalBlockContent content)
    {
        if (content.ShowsModels)
        {
            FillFace(content);
        }
        else
        {
            _filled.Charts = content.Measure;
            chartsFace.SwitchTo(content.Charts);
        }
    }

    /// <summary>
    /// Turns the block to the view's face from whatever is on screen: the tile's crossfade, with
    /// the height moving to the new face's and the panel re-docking on every frame of it.
    ///
    /// <para>A face still visible is one a press caught leaving, so it comes back from where it
    /// is, with its contents and arrivals left running, and takes only a measure it has missed.
    /// Only a face that has fully left is filled and fills in again. A turn ends the tables'
    /// fold.</para>
    /// </summary>
    private void Turn(LocalBlockContent content)
    {
        modelFace.Tables.EndFold();

        var (coming, comingShift, going, goingShift) = content.ShowsModels
            ? (modelFaceHost, _modelShift, chartsFaceHost, _chartsShift)
            : (chartsFaceHost, _chartsShift, modelFaceHost, _modelShift);

        // Charts to breakdown: the charts leave upward and the tables arrive from below.
        var travel = content.ShowsModels ? PanelMotion.TileFaceTravelDip : -PanelMotion.TileFaceTravelDip;

        // Read before Prepare stops the height, which is the one reporting it.
        var from = _faceHeight.Current.Height;
        var fresh = coming.Visibility != Visibility.Visible;

        _showingModels = content.ShowsModels;
        _faceHeight.Prepare(from);
        faces.ClipToBounds = true;

        if (fresh)
        {
            Place(coming, UIElement.OpacityProperty, 0);
            Place(comingShift, TranslateTransform.YProperty, travel);
            coming.Visibility = Visibility.Visible;
            FillFace(content);
        }

        var behind = !fresh && content.Measure != (content.ShowsModels ? _filled.Models : _filled.Charts);
        if (behind)
        {
            ChangeMeasure(content);
        }

        coming.IsHitTestVisible = true;
        going.IsHitTestVisible = false;

        MoveHeightTo(coming, from, tablesFilled: content.ShowsModels && (fresh || behind));

        var flip = ++_flip;

        // Completed MUST be attached before BeginAnimation: WPF animates its own copy of the
        // timeline, so a handler added afterwards is on an object nothing will ever raise.
        var fadeOut = WpfMotion.DelayedFade(going.Opacity, 0, FaceOutMs, 0, PanelMotion.Accelerate);
        fadeOut.Completed += (_, _) => Retire(flip, going);
        going.BeginAnimation(UIElement.OpacityProperty, fadeOut);
        goingShift.BeginAnimation(TranslateTransform.YProperty, WpfMotion.PixelTravel(
            owner, goingShift.Y, -travel, FaceOutMs, 0, PanelMotion.Accelerate));

        coming.BeginAnimation(UIElement.OpacityProperty, WpfMotion.DelayedFade(
            coming.Opacity, 1, FaceInMs, FaceInDelayMs, PanelMotion.Decelerate));
        comingShift.BeginAnimation(TranslateTransform.YProperty, WpfMotion.PixelTravel(
            owner, comingShift.Y, 0, FaceInMs, FaceInDelayMs, PanelMotion.Decelerate));

        TurnMark(_showingModels ? 1 : -1);

        var lastMs = Math.Max(FaceInDelayMs + FaceInMs, Math.Max(MarkTurnMs, FlipHeightMs));
        if (fresh)
        {
            lastMs = Math.Max(lastMs, _showingModels
                ? modelFace.FillIn(PanelMotion.ModelRowStartMs)
                : chartsFace.FillIn(PanelMotion.Ms(PanelMotion.DoughnutSweepDelayBaseMs), PanelMotion.ChartBarBackStartMs));
        }

        // A timer rather than a last Completed because which part ends last depends on the
        // direction and on the number of rows. It is also the backstop for the Completed above:
        // without it a missed one leaves a face hit-testable at zero opacity, showing hover cards
        // for rows nobody can see.
        _flipSettle?.Stop();
        _flipSettle = new DispatcherTimer(DispatcherPriority.Normal)
        {
            Interval = TimeSpan.FromMilliseconds(lastMs + SettleMarginMs),
        };
        _flipSettle.Tick += (_, _) => SettleFaces();
        _flipSettle.Start();
    }

    /// <summary>
    /// The measure changed while the block is turning: the coming face takes the new figures at
    /// once, because a figure is real from its first frame, and the height aims at its new height.
    /// </summary>
    private void Retarget(LocalBlockContent content)
    {
        var from = _faceHeight.Current.Height;
        _faceHeight.Prepare(from);
        faces.ClipToBounds = true;

        ChangeMeasure(content);
        MoveHeightTo(_showingModels ? modelFaceHost : chartsFaceHost, from, tablesFilled: _showingModels);
    }

    /// <summary>
    /// Re-fits the panel for the height the face is about to take, before anything is laid out at
    /// the far end of the move, and then moves the pinned height there.
    /// </summary>
    /// <param name="tablesFilled">
    /// Whether the tables were filled just now: at rest, so they may be rebuilt for the density.
    /// Rows coming back or leaving can be mid-fade, and a rebuild would snap them.
    /// </param>
    private void MoveHeightTo(FrameworkElement face, double from, bool tablesFilled)
    {
        modelFace.Tables.HoldRows = !tablesFilled;
        refitForPendingGrowth(NaturalHeight(face) - from);
        owner.UpdateLayout();
        redock();

        // Again, because the re-fit may have changed the density the face is built at.
        _faceHeight.Resize(from, NaturalHeight(face));
        modelFace.Tables.HoldRows = true;
    }

    private double NaturalHeight(FrameworkElement face)
    {
        face.Measure(new Size(faces.ActualWidth, double.PositiveInfinity));
        return face.DesiredSize.Height;
    }

    /// <summary>Takes the face that has finished leaving off the screen and away from the pointer.</summary>
    private void Retire(int flip, FrameworkElement going)
    {
        if (flip == _flip)
        {
            going.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>The finished faces, with nothing in flight: the end of a flip, and every open.</summary>
    private void SettleFaces()
    {
        _flip++;
        _flipSettle?.Stop();
        _flipSettle = null;

        Place(chartsFaceHost, UIElement.OpacityProperty, 1);
        Place(_chartsShift, TranslateTransform.YProperty, 0);
        Place(modelFaceHost, UIElement.OpacityProperty, 1);
        Place(_modelShift, TranslateTransform.YProperty, 0);

        chartsFaceHost.Visibility = _showingModels ? Visibility.Collapsed : Visibility.Visible;
        chartsFaceHost.IsHitTestVisible = true;
        modelFaceHost.Visibility = _showingModels ? Visibility.Visible : Visibility.Collapsed;
        modelFaceHost.IsHitTestVisible = true;

        modelFace.Tables.ReleaseRows();
    }

    /// <summary>Assigns at once. Released first, or a held end value would ignore the assignment.</summary>
    private static void Place(DependencyObject target, DependencyProperty property, double value)
    {
        ((IAnimatable)target).BeginAnimation(property, null);
        target.SetValue(property, value);
    }

    /// <summary>
    /// Draws the chart against the height the fit gave it. Separate from <see cref="Populate"/>
    /// because it needs the canvas's laid-out width.
    /// </summary>
    public void DrawChart()
    {
        if (!_showingModels)
        {
            chartsFace.DrawChart();
        }
    }

    public void ApplyDensity(PanelDensity density)
    {
        var scale = density.SpacingScale;
        var padding = PanelMetrics.BlockPaddingYDip * scale;
        block.Padding = new Thickness(0, padding, 0, padding);

        footer.Margin = new Thickness(0, FooterGapDip * scale, 0, 0);

        chartsFace.ApplyDensity(density);
        modelFace.Tables.ApplyDensity(scale);
    }

    private void Choose(int option)
    {
        // A populate turning a segment on is the window saying what is already chosen.
        if (!_populating && _options.Count > option)
        {
            choose(_options[option].Choice);
        }
    }

    /// <summary>The flip tag was pressed: the current view with the other face, stored and shown like a press on the switch.</summary>
    private void Flip()
    {
        if (_options.FirstOrDefault(o => o.Selected)?.Choice is { } current)
        {
            choose(current with { Face = _showingModels ? PanelFace.Totals : PanelFace.Models });
        }
    }

    /// <summary>
    /// Puts the lit fill behind the segment that is on. Not before layout: a segment with no
    /// size yet has nowhere to say it is, and its first <c>SizeChanged</c> comes back here.
    /// </summary>
    private void PlaceHighlight()
    {
        var segment = LitSegment;
        if (segment.ActualWidth <= 0)
        {
            return;
        }

        _highlightOffset.X = HighlightX(segment);
        highlight.Width = segment.ActualWidth;
        highlight.SetResourceReference(
            Border.BackgroundProperty, segment.IsKeyboardFocused ? "TilePressed" : "BarTrack");
    }

    /// <summary>
    /// The lit fill slides to the segment now on, from wherever it has got to. Reading the
    /// properties gives the on-screen value mid-slide, and <see cref="PlaceHighlight"/> writes the
    /// resting one beneath, so nothing is left to release when the slide ends.
    /// </summary>
    private void SlideHighlight()
    {
        var segment = LitSegment;
        var fromX = _highlightOffset.X;
        var fromWidth = highlight.Width;

        PlaceHighlight();

        if (PanelMotion.Runs(WpfMotion.AnimationsOn, HighlightMs) && segment.ActualWidth > 0)
        {
            _highlightOffset.BeginAnimation(
                TranslateTransform.XProperty, WpfMotion.Travel(fromX, HighlightX(segment), HighlightMs));
            highlight.BeginAnimation(
                FrameworkElement.WidthProperty, WpfMotion.Travel(fromWidth, segment.ActualWidth, HighlightMs));
        }
    }

    private RadioButton LitSegment => _options.Count > 1 && _options[1].Selected ? overallSegment : outputSegment;

    private double HighlightX(RadioButton segment) =>
        segment.TranslatePoint(new Point(0, 0), (UIElement)highlight.Parent).X;

    /// <summary>
    /// A segment's hover fill, on the lit one never: the lit fill is the highlight, and a hover
    /// over it would read as though the selection had moved.
    /// </summary>
    private static void UpdateHoverFill(RadioButton segment, bool animate)
    {
        var fill = (Border)segment.Template.FindName("HoverFill", segment);
        Fade(fill, segment.IsMouseOver && segment.IsChecked != true, animate);
    }

    /// <summary>A hover layer in or out, from where it has got to.</summary>
    private static void Fade(UIElement layer, bool lit, bool animate)
    {
        var from = layer.Opacity;
        var to = lit ? 1.0 : 0.0;
        var ms = PanelMotion.Ms(lit ? PanelMotion.HoverFillInBaseMs : PanelMotion.HoverFillOutBaseMs);

        layer.Opacity = to;
        layer.BeginAnimation(UIElement.OpacityProperty, animate && PanelMotion.Runs(WpfMotion.AnimationsOn, ms)
            ? WpfMotion.Travel(from, to, ms, curve: lit ? PanelMotion.Decelerate : PanelMotion.Accelerate)
            : null);
    }

    /// <summary>
    /// The pointer over the block says it can be turned: the tag brightens, its mark makes the
    /// flip's half turn, and a faint outline shows the extent of what would turn.
    /// </summary>
    private void ShowCue(bool on)
    {
        if (on == _cueOn)
        {
            return;
        }

        _cueOn = on;
        Fade(_tagFill, on, animate: true);
        Fade(hoverCue, on, animate: true);
        TurnMark(on ? 1 : -1);

        var ms = PanelMotion.Ms(on ? PanelMotion.HoverFillInBaseMs : PanelMotion.HoverFillOutBaseMs);
        var from = _tagText.Color;
        var to = Colour(on ? "TextPrimary" : "TextMuted");
        _tagText.Color = to;
        _tagText.BeginAnimation(SolidColorBrush.ColorProperty, PanelMotion.Runs(WpfMotion.AnimationsOn, ms)
            ? WpfMotion.TravelColor(from, to, ms, on ? PanelMotion.Decelerate : PanelMotion.Accelerate)
            : null);
    }

    /// <summary>The cue at rest in this open's theme, which is what every panel opens with.</summary>
    private void ResetCue()
    {
        _cueOn = false;
        _markTurns = 0;
        Place(_markTurn, RotateTransform.AngleProperty, 0);
        Fade(_tagFill, lit: false, animate: false);
        Fade(hoverCue, lit: false, animate: false);

        _tagText.BeginAnimation(SolidColorBrush.ColorProperty, null);
        _tagText.Color = Colour("TextMuted");

        var outline = ((SolidColorBrush)owner.FindResource("PanelBorder")).Clone();
        outline.Opacity = CueOutlineStrength;
        hoverCue.BorderBrush = outline;
    }

    /// <summary>
    /// A half turn of the mark, from where it has got to. Counted rather than aimed at an angle,
    /// because the hover and the flip each make one and either can arrive during the other.
    /// </summary>
    private void TurnMark(int halfTurns)
    {
        _markTurns += halfTurns;
        var from = _markTurn.Angle;
        var to = _markTurns * HalfTurnDegrees;

        _markTurn.Angle = to;
        _markTurn.BeginAnimation(RotateTransform.AngleProperty, PanelMotion.Runs(WpfMotion.AnimationsOn, MarkTurnMs)
            ? WpfMotion.Travel(from, to, MarkTurnMs)
            : null);
    }

    private System.Windows.Media.Color Colour(string key) => ((SolidColorBrush)owner.FindResource(key)).Color;
}
