using OView.Core.Models;

namespace OView.Presentation.Panel;

/// <summary>
/// The charts face's chart: one column per day, the week marks with their dates, and the label
/// on the last column. Columns are the shared <see cref="PanelGraphColumnView"/>, heights as
/// fractions of the busiest day, with no bar on a day before install (rule 6).
/// </summary>
public sealed record PanelLocalChartView(
    IReadOnlyList<PanelGraphColumnView> Columns,
    IReadOnlyList<PanelLocalWeekMarkView> WeekMarks,
    string TodayLabel);

/// <summary>
/// One week line, on a Monday: the column it stands at the left edge of, and the date written
/// beside it, <c>13 Oct</c>. It carries no reset hover, the hover cards are the bars' own.
/// </summary>
public sealed record PanelLocalWeekMarkView(int Column, string DateLabel);

/// <summary>The breakdown face's kind table: its column headings and a row per token kind.</summary>
/// <param name="Headers">One per column, the label column first.</param>
public sealed record PanelLocalTableView(
    IReadOnlyList<string> Headers,
    IReadOnlyList<PanelLocalRowView> Rows);

/// <summary>
/// One token kind's row. <paramref name="Cells"/> follows the heading after the label: a
/// figure, then its share of the window's total, for each window, already worded.
/// </summary>
/// <param name="Kind">The token kind whose colour chip leads the row.</param>
public sealed record PanelLocalRowView(TokenKind Kind, string Label, IReadOnlyList<string> Cells);
