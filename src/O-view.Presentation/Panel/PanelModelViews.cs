namespace OView.Presentation.Panel;

/// <summary>
/// One doughnut: the total in its centre, the caption under it, and a section per model that
/// has a share of it, clockwise from the top in the table's order.
/// </summary>
/// <param name="Total">The window's total, formatted, from the figure the breakdown face's total row also states.</param>
/// <param name="Unit">Beneath the total in the centre: <c>output</c>, or <c>tokens</c> in Overall.</param>
/// <param name="Caption">Under the ring: <c>TODAY</c> or <c>LAST 31 DAYS</c> as words, the head sets the case.</param>
/// <param name="Sections">
/// Only models with something in this window. A model that did nothing today still has its row
/// in the table, and a zero-width section would be invisible with a hover card of its own.
/// </param>
public sealed record PanelModelDoughnutView(
    string Total,
    string Unit,
    string Caption,
    IReadOnlyList<PanelModelSectionView> Sections);

/// <summary>One section of a doughnut and the hover card behind it.</summary>
/// <param name="Row">Which table row this is, so the section takes that row's colour.</param>
/// <param name="Share">This model's fraction of the doughnut's total, 0–1, for the arc. Turning it into degrees and the gap between sections is the head's.</param>
/// <param name="Figure">The card's headline: the model's tokens in this window.</param>
/// <param name="ShareLine">The card's second line: <c>output · 37% of 31 days</c>.</param>
/// <param name="ValueLine">The card's last line: <c>Est. $12.40</c>, or <c>unpriced</c>.</param>
public sealed record PanelModelSectionView(
    int Row,
    double Share,
    string Figure,
    string ShareLine,
    string ValueLine);

/// <summary>The table: its group headings, and a row per model.</summary>
/// <param name="Headers">
/// The five column headings, <c>Model | Tokens | Est. value | Tokens | Est. value</c>.
/// </param>
/// <param name="TodayGroup">The group heading over the first pair of columns.</param>
/// <param name="WindowGroup">The group heading over the second pair.</param>
public sealed record PanelModelTableView(
    IReadOnlyList<string> Headers,
    string TodayGroup,
    string WindowGroup,
    IReadOnlyList<PanelModelRowView> Rows);

/// <summary>
/// One model's row, and the colour its chip, its sections and its card share.
///
/// <para><b>The slot, never the colour</b>, as in <see cref="PanelTileSegmentView.Slot"/>. The
/// three largest models take slots 0 to 2; every model after them is a grey, told apart by
/// <see cref="GreyStep"/>, stepping towards the surface, and by the legend.</para>
/// </summary>
/// <param name="Name">
/// The model's published name, or its raw id when it is not recognised. Carried whole: a long
/// one is cut where it is drawn, by the head's own ellipsis, and <see cref="Id"/> is what the
/// row's tooltip and the hover cards show in full.
/// </param>
/// <param name="Id">The raw model id as recorded.</param>
/// <param name="Slot">0–2 for a chromatic model, or -1 for a grey.</param>
/// <param name="GreyStep">0 for the first grey, counting up; -1 for a chromatic model.</param>
/// <param name="Today">Today's two figures.</param>
/// <param name="Window">The 31-day figures.</param>
public sealed record PanelModelRowView(
    string Name,
    string Id,
    int Slot,
    int GreyStep,
    PanelModelFigureView Today,
    PanelModelFigureView Window);

/// <summary>A model's tokens and estimated value in one window, already worded.</summary>
/// <param name="Tokens">The tokens, or <c>unknown</c> when the store holds no count for them.</param>
/// <param name="Value">The estimated value, or <c>unpriced</c>; never blank and never a zero for a model with no rate.</param>
/// <param name="ValueKnown">False when <paramref name="Value"/> is the word standing in for a missing price, which the head paints muted.</param>
public sealed record PanelModelFigureView(string Tokens, string Value, bool ValueKnown);
