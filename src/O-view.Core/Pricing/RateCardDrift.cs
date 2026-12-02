using System.Globalization;
using System.Text.RegularExpressions;

namespace OView.Core.Pricing;

/// <summary>One column of one model where the bundled table and the published one disagree.</summary>
/// <param name="IsPrice">
/// False for the one compared value that is not a price, the prompt length where a tiered model's
/// long-prompt row starts, so the log does not print a token count as dollars.
/// </param>
public sealed record RateDelta(string Model, string Column, decimal Ours, decimal Published, bool IsPrice = true);

/// <summary>
/// The result of comparing the bundled rate card against Anthropic's published table.
///
/// <para><b>A difference list, never a rate card.</b> The bundled table stays authoritative
/// until a human confirms a change. A broken parser then produces a false "check pricing"
/// nudge, which is noisy and harmless; a parser that broke while <i>writing</i> rates would
/// produce confident wrong money (GitHub issue #257).</para>
///
/// <para>An empty <see cref="Differences"/> means the two agree. The check having failed is
/// reported as <c>null</c> by the caller, an honest "did not check", never a silent pass.</para>
/// </summary>
public sealed record RateCardDrift(DateOnly CheckedOn, IReadOnlyList<RateDelta> Differences)
{
    public bool Agrees => Differences.Count == 0;

    /// <summary>One line for the log and the diagnostics bundle.</summary>
    public string Describe() => Agrees
        ? $"rate check {CheckedOn:yyyy-MM-dd}: published table agrees"
        : $"rate check {CheckedOn:yyyy-MM-dd}: {Differences.Count} difference(s), "
          + string.Join("; ", Differences.Select(d =>
              string.Create(CultureInfo.InvariantCulture,
                  $"{d.Model} {d.Column} ours {Amount(d, d.Ours)} published {Amount(d, d.Published)}")));

    private static string Amount(RateDelta delta, decimal value) =>
        delta.IsPrice
            ? string.Create(CultureInfo.InvariantCulture, $"${value}")
            : value.ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Reads Anthropic's published pricing table and compares it against a
/// <see cref="RateCard"/>.
///
/// <para>Kept in Core, away from the HTTP that fetches the page, for the same reason
/// <c>UpdateCheck</c> is kept away from <c>ReleaseFeed</c>: the comparison is the part with
/// rules worth pinning, and it is testable against a fixture rather than against a network.</para>
/// </summary>
public static class PublishedRates
{
    /// <summary>
    /// The published table as markdown. It carries all five columns, including the two cache
    /// writes, which is what makes a value-by-value comparison possible at all.
    /// </summary>
    public const string PricingUrl = "https://platform.claude.com/docs/en/about-claude/pricing.md";

    /// <summary>
    /// Compares <paramref name="card"/> against the published markdown, or returns null when
    /// the page could not be understood.
    ///
    /// <para><b>Null rather than a partial answer.</b> A table that parsed to two rows out of
    /// fifteen would report thirteen models as "not published" and read as a wholesale price
    /// change. The floor is deliberately crude, a header naming the five columns, and at
    /// least one model row, because the failure being guarded against is the page's shape
    /// changing, not a single row going missing.</para>
    ///
    /// <para>A row with no price (the bundled card has none today) is <b>not compared</b>: there is nothing to differ
    /// from, so it is neither a price change nor a failed check, and it does not count toward
    /// the "at least one model matched" floor below.</para>
    ///
    /// <para>A model in the card that the page does not list is <b>not</b> a difference. The
    /// published table names models by display name and this matches on that, so a rename
    /// upstream must read as "could not check that row" rather than as a price change. But
    /// <b>no</b> model matching is a failed check rather than an agreement, see below.</para>
    ///
    /// <para><b>A model priced by prompt length is compared tier by tier.</b> The page lists it
    /// as two rows of one name, labelled "for prompts up to" and "for prompts over" a token
    /// count. The short row is compared against the card's row, the long row against the card's
    /// long-prompt row, and the token count against the card's threshold; each difference names
    /// its tier. When only one side is tiered, or the page's labels cannot be read as one pair,
    /// the model is <b>not compared</b>, like a model the page does not list. Comparing one tier
    /// against the other would report the long prices as a fivefold change on every column, and
    /// comparing one tier alone would report agreement about a price the card does not hold.</para>
    ///
    /// <para><b>One blind spot, deliberate and not reported.</b> The fast-mode rates are never
    /// compared at all, because <see cref="ParseTable"/> skips that table by design. Fixing it
    /// would need the card to carry the page's own model ids, which is a larger change than this
    /// check is worth. Sonnet 4, 4.5 and 4.6 are no blind spot: each has a row of its own and is
    /// compared against its own line on the page.</para>
    /// </summary>
    public static RateCardDrift? Compare(RateCard card, string markdown, DateOnly checkedOn)
    {
        if (ParseTable(markdown) is not { Count: > 0 } published)
        {
            return null;
        }

        var differences = new List<RateDelta>();
        var matched = 0;

        foreach (var entry in card.Models)
        {
            if (entry.Rates is not { } ours
                || !published.TryGetValue(entry.DisplayName, out var theirs) || theirs is null
                || !SameShape(ours, theirs))
            {
                continue;
            }

            matched++;
            var model = entry.DisplayName;

            if (ours is { LongPrompt: { } oursLong, LongPromptAboveTokens: { } oursAbove }
                && theirs is { LongPrompt: { } theirsLong, LongPromptAboveTokens: { } theirsAbove })
            {
                var tokens = oursAbove.ToString("N0", CultureInfo.InvariantCulture);
                CompareRow(model, $", prompts up to {tokens} tokens", ours, theirs);
                CompareRow(model, $", prompts over {tokens} tokens", oursLong, theirsLong);
                if (oursAbove != theirsAbove)
                {
                    differences.Add(new RateDelta(
                        model, "long-prompt threshold, tokens", oursAbove, theirsAbove, IsPrice: false));
                }
            }
            else
            {
                CompareRow(model, "", ours, theirs);
            }
        }

        // Not one model name matched, so the comparison compared nothing. Returning an empty
        // difference list here would log "published table agrees" on the strength of zero
        // comparisons, and would go on doing so every week, the permanent silent pass this
        // check exists to prevent. The header parsing only proves the page still has a table
        // of that shape, not that it still names the models we hold.
        return matched > 0 ? new RateCardDrift(checkedOn, differences) : null;

        void CompareRow(string model, string tier, ModelRates ours, ModelRates them)
        {
            Compare(model, "input" + tier, ours.InputPerMTok, them.InputPerMTok);
            Compare(model, "5m cache write" + tier, ours.CacheWrite5mPerMTok, them.CacheWrite5mPerMTok);
            Compare(model, "1h cache write" + tier, ours.CacheWrite1hPerMTok, them.CacheWrite1hPerMTok);
            Compare(model, "cache read" + tier, ours.CacheReadPerMTok, them.CacheReadPerMTok);
            Compare(model, "output" + tier, ours.OutputPerMTok, them.OutputPerMTok);
        }

        void Compare(string model, string column, decimal ours, decimal them)
        {
            if (ours != them)
            {
                differences.Add(new RateDelta(model, column, ours, them));
            }
        }
    }

    /// <summary>
    /// Whether the card's row and the page's can be compared at all: both priced the same at every
    /// prompt length, or both tiered with a threshold. A card row with a long-prompt row and no
    /// threshold has no tier boundary to compare, so it reads as not tiered-and-comparable.
    /// </summary>
    private static bool SameShape(ModelRates ours, ModelRates theirs) =>
        (ours.LongPrompt, theirs.LongPrompt) switch
        {
            (null, null) => true,
            ({ }, { }) => ours.LongPromptAboveTokens is not null,
            _ => false,
        };

    /// <summary>
    /// The model-pricing table, keyed by the display name the page uses, or null when no such
    /// table was found.
    ///
    /// <para>The page carries several tables, batch pricing, fast mode, tool-use token counts,
    /// with the same <c>| Model | … |</c> opening, so the header is matched on all five
    /// column names rather than on the first pipe row. Rows stop at the first line that is not
    /// a table row, which is what keeps a later table from being read as more of this one.</para>
    ///
    /// <para>A model's rows are gathered before they are read, because a model priced by prompt
    /// length is two rows of one name, and reading them one at a time let the second overwrite the
    /// first. A model maps to null when its rows cannot be read as one rate row: a tier label that
    /// does not parse, a tier without its partner, two tiers with different thresholds, or the
    /// same name twice with no tiers at all.</para>
    /// </summary>
    private static Dictionary<string, ModelRates?>? ParseTable(string markdown)
    {
        var lines = markdown.Split('\n');

        for (var i = 0; i < lines.Length; i++)
        {
            if (!IsModelPricingHeader(lines[i]))
            {
                continue;
            }

            var rows = new List<PublishedRow>();

            // Skip the header and the separator row beneath it.
            for (var r = i + 2; r < lines.Length && lines[r].TrimStart().StartsWith('|'); r++)
            {
                if (ParseRow(lines[r]) is { } row)
                {
                    rows.Add(row);
                }
            }

            return rows.Count > 0
                ? rows.GroupBy(row => row.Model, StringComparer.OrdinalIgnoreCase)
                    .ToDictionary(g => g.Key, g => OneModel([.. g]), StringComparer.OrdinalIgnoreCase)
                : null;
        }

        return null;
    }

    /// <summary>Which prompts a published row prices.</summary>
    private enum TierLabel
    {
        /// <summary>No tier label: every prompt length.</summary>
        Every,

        /// <summary>"for prompts up to N tokens".</summary>
        UpTo,

        /// <summary>"for prompts over N tokens".</summary>
        Over,

        /// <summary>A label that speaks of prompts and does not parse.</summary>
        Unreadable,
    }

    private sealed record PublishedRow(string Model, TierLabel Tier, long Threshold, ModelRates Rates);

    /// <summary>A model's published rows as one rate row, or null when they cannot be one.</summary>
    private static ModelRates? OneModel(PublishedRow[] rows)
    {
        if (rows is [{ Tier: TierLabel.Every } only])
        {
            return only.Rates;
        }

        if (rows is not [var first, var second])
        {
            return null;
        }

        var (shortRow, longRow) = first.Tier == TierLabel.UpTo ? (first, second) : (second, first);
        return shortRow.Tier == TierLabel.UpTo && longRow.Tier == TierLabel.Over
            && shortRow.Threshold == longRow.Threshold
                ? shortRow.Rates with { LongPrompt = longRow.Rates, LongPromptAboveTokens = shortRow.Threshold }
                : null;
    }

    private static bool IsModelPricingHeader(string line)
    {
        var cells = Cells(line);
        return cells.Length == 6
            && cells[0].Equals("Model", StringComparison.OrdinalIgnoreCase)
            && cells[1].Contains("Base Input", StringComparison.OrdinalIgnoreCase)
            && cells[2].Contains("5m Cache", StringComparison.OrdinalIgnoreCase)
            && cells[3].Contains("1h Cache", StringComparison.OrdinalIgnoreCase)
            && cells[4].Contains("Cache Hits", StringComparison.OrdinalIgnoreCase)
            && cells[5].Contains("Output", StringComparison.OrdinalIgnoreCase);
    }

    private static PublishedRow? ParseRow(string line)
    {
        var cells = Cells(line);
        if (cells.Length != 6)
        {
            return null;
        }

        var name = ModelName(cells[0]);
        if (name.Length == 0)
        {
            return null;
        }

        if (Price(cells[1]) is not { } input || Price(cells[2]) is not { } write5m
            || Price(cells[3]) is not { } write1h || Price(cells[4]) is not { } read
            || Price(cells[5]) is not { } output)
        {
            return null;
        }

        var (tier, threshold) = Tier(cells[0]);
        return new PublishedRow(name, tier, threshold, new ModelRates(input, output, write5m, write1h, read));
    }

    /// <summary>
    /// <c>Claude Haiku 5.5 (for prompts over 100,000 tokens)</c> → <c>Over</c>, <c>100000</c>.
    ///
    /// <para>Read from the qualifier alone, after the name, so an availability link is not a tier.
    /// A qualifier that mentions prompts and is not exactly one such label is unreadable rather
    /// than no tier: read as no tier, a reworded label would compare one tier as the whole
    /// model.</para>
    /// </summary>
    private static (TierLabel Tier, long Threshold) Tier(string cell)
    {
        var bracket = cell.IndexOf('(', StringComparison.Ordinal);
        var qualifier = bracket >= 0 ? cell[bracket..] : "";

        var labels = TierCell.Matches(qualifier);
        if (labels is [var label]
            && long.TryParse(label.Groups[2].Value, NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture, out var threshold))
        {
            var over = label.Groups[1].Value.Equals("over", StringComparison.OrdinalIgnoreCase);
            return (over ? TierLabel.Over : TierLabel.UpTo, threshold);
        }

        return qualifier.Contains("prompt", StringComparison.OrdinalIgnoreCase)
            ? (TierLabel.Unreadable, 0)
            : (TierLabel.Every, 0);
    }

    private static readonly Regex TierCell =
        new(@"\(\s*for prompts (up to|over) ([0-9]{1,3}(?:,[0-9]{3})+|[0-9]+) tokens\s*\)",
            RegexOptions.Compiled | RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    /// <summary>The cells of a markdown table row, trimmed, without the leading/trailing pipes.</summary>
    private static string[] Cells(string line)
    {
        var trimmed = line.Trim();
        if (!trimmed.StartsWith('|') || !trimmed.EndsWith('|'))
        {
            return [];
        }

        return trimmed[1..^1].Split('|').Select(c => c.Trim()).ToArray();
    }

    /// <summary>
    /// <c>Claude Opus 4.1 ([retired, …](…))</c> → <c>Opus 4.1</c>.
    ///
    /// <para>The page qualifies several rows with a parenthesised link, and prefixes every name
    /// with "Claude" where <see cref="Models.ModelCatalog"/> does not. Both are stripped so the
    /// comparison is between model names rather than between two spellings of one.</para>
    /// </summary>
    private static string ModelName(string cell)
    {
        var name = cell;
        var bracket = name.IndexOf('(', StringComparison.Ordinal);
        if (bracket >= 0)
        {
            name = name[..bracket];
        }

        name = name.Trim();
        return name.StartsWith("Claude ", StringComparison.OrdinalIgnoreCase)
            ? name["Claude ".Length..].Trim()
            : name;
    }

    /// <summary><c>$12.50 / MTok</c> → <c>12.50</c>. Null when the cell is not a price.</summary>
    private static decimal? Price(string cell)
    {
        var match = PriceCell.Match(cell);
        return match.Success
               && decimal.TryParse(match.Groups[1].Value, NumberStyles.Number,
                   CultureInfo.InvariantCulture, out var value)
            ? value
            : null;
    }

    private static readonly Regex PriceCell =
        new(@"^\$([0-9]+(?:\.[0-9]+)?)\s*/\s*MTok$", RegexOptions.Compiled | RegexOptions.CultureInvariant);
}
