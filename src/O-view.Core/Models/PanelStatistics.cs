using OView.Core.Pricing;
using OView.Core.Storage;

namespace OView.Core.Models;

/// <summary>One graph slot: a day the reader had, and what is honestly known about it.</summary>
/// <param name="Date">
/// The <b>local</b> calendar date, so each bar is the day the user remembers having rather
/// than a UTC day shifted against it (issue #211). Local days are 23 or 25 hours twice a
/// year; the boundaries come from <see cref="LocalDays"/> rather than from 24-hour steps.
/// </param>
/// <param name="PreInstall">
/// True for days before the first recorded day. These have NO data, not zero data,
/// the UI renders them as an explicit empty region, never zero-height bars
/// (ADR-0006; CLAUDE.md rule 6).
/// </param>
/// <param name="OutputTokens">
/// Output tokens for the day, <b>not</b> everything billed on it (issue #253). Named for
/// what it holds: the field was <c>TotalTokens</c>, and a bar sized by output under a name
/// promising a total is the mislabelling issue #210 was about, pointed at the graph.
/// </param>
/// <param name="BilledTokens">
/// Everything billed on the day, all four token kinds, for the Overall view of the graph
/// where <paramref name="OutputTokens"/> serves the Output view. A trailing parameter with a
/// default so a series built before this field existed keeps compiling; zero there reads as
/// no usage, which is what such a series meant.
/// </param>
public sealed record DayUsage(
    DateOnly Date, long OutputTokens, bool PreInstall, long BilledTokens = 0);

/// <summary>
/// Everything the popup's tiles and graph need, computed from the rollup store.
/// "Est." values price tokens at public API rates, not money charged; the UI must
/// keep the Est. prefix. An <see cref="UsageValueStatus.Unavailable"/> estimate means an
/// unpriced model was involved and the tile shows unknown rather than a partial sum presented
/// as a total.
/// </summary>
/// <param name="RecordedDays">
/// How many days of the window O-view has data <b>for</b>, every day from the first day it
/// ever recorded onward, whether or not there was usage on it.
///
/// <para>A day inside that era with no usage is a <i>genuine zero</i> and counts. Only days
/// before the store began are missing, which is the same line
/// <see cref="DayUsage.PreInstall"/> draws for the graph, deliberately, so the caveat and
/// the chart beneath it cannot say different things (issue #142).</para>
/// </param>
public sealed record PanelStatistics(
    long TokensToday,
    long Tokens31Days,
    int RecordedDays,
    int WindowDays,
    IReadOnlyList<DayUsage> DailySeries,
    long CreditTokens31Days,
    DivergenceResult? Divergence = null)
{
    /// <summary>
    /// <see cref="TokensToday"/>, paired with its <see cref="UsageValueStatus"/>. Token counts
    /// in this app are always read from recorded transcripts, never modelled, so this is
    /// <see cref="UsageValueStatus.Real"/> whenever <see cref="Build"/> sets it, an unpriced
    /// model changes what can be said about the money beside it, never about the count itself.
    /// </summary>
    public TokenCount TokensTodayCount { get; init; }

    /// <summary>
    /// What today's tokens would have cost at published API rates:
    /// <see cref="UsageValueStatus.Unavailable"/> when nothing in the window could be priced,
    /// <see cref="UsageValueStatus.Estimated"/> otherwise, the same split
    /// <see cref="EstimateTotal"/> already returns, carried onto the figure itself rather than
    /// left for a reader to re-derive from a null.
    ///
    /// <para>Unavailable unless <see cref="Build"/> prices it, so a statistics record built
    /// without money in mind reads as "nothing was priced" rather than as a known zero.</para>
    /// </summary>
    public EstimatedUsd EstTodayValue { get; init; } = EstimatedUsd.Priced(null);

    /// <inheritdoc cref="TokensTodayCount"/>
    public TokenCount Tokens31DaysCount { get; init; }

    /// <inheritdoc cref="EstTodayValue"/>
    public EstimatedUsd Est31DaysValue { get; init; } = EstimatedUsd.Priced(null);

    /// <summary>
    /// What only today's output tokens would have cost, the Output view's figure beside
    /// <see cref="EstTodayValue"/>, which keeps pricing everything. Unavailable by the same
    /// rule: nothing in the window could be priced, never a zero standing in for it.
    /// </summary>
    public EstimatedUsd EstTodayOutputValue { get; init; } = EstimatedUsd.Priced(null);

    /// <inheritdoc cref="EstTodayOutputValue"/>
    public EstimatedUsd Est31DaysOutputValue { get; init; } = EstimatedUsd.Priced(null);

    /// <inheritdoc cref="TokensTodayCount"/>
    public TokenCount CreditTokens31DaysCount { get; init; }

    /// <inheritdoc cref="EstTodayValue"/>
    public EstimatedUsd EstCredit31DaysValue { get; init; } = EstimatedUsd.Priced(null);

    /// <summary>
    /// What the current session window's off-plan work would have cost.
    /// <see cref="UsageValueStatus.Unavailable"/> both when the window turned out not to be
    /// off-plan (nothing was priced, by design, see <see cref="WithDivergence"/>) and when it
    /// is off-plan but nothing in it could be priced; a reader of this figure already has to
    /// check <see cref="IsOffPlan"/> before it means anything, so the two cases need no further
    /// distinction here.
    /// </summary>
    public EstimatedUsd EstOffPlanValue { get; init; } = EstimatedUsd.Priced(null);

    /// <inheritdoc cref="TokensTodayCount"/>
    public TokenCount TtlUnrecordedCacheWritesCount { get; init; }

    /// <summary>
    /// Model IDs seen in the window that have no published rate, so their tokens are
    /// excluded from the Est. figures. Surfaced in the UI rather than silently dropped,
    /// and, crucially, they no longer void the whole total: a single unrecognised model
    /// (a newly released Claude, say) used to blank both "Est. value" tiles entirely.
    /// </summary>
    public IReadOnlyList<string> UnpricedModels { get; init; } = [];

    /// <summary>
    /// Per-model split behind <see cref="TokensToday"/> and <see cref="EstTodayValue"/>
    /// (GitHub issue #37). The rollups already arrive at (date × model) grain, so this
    /// costs one extra grouping over figures in hand, no second query, and nothing to
    /// fetch when a tile is clicked.
    /// </summary>
    public IReadOnlyList<ModelSlice> ModelsToday { get; init; } = [];

    /// <summary>Per-model split behind the 31-day figures. See <see cref="ModelsToday"/>.</summary>
    public IReadOnlyList<ModelSlice> Models31Days { get; init; } = [];

    /// <summary>
    /// Everything billed today, split by token kind, the whole
    /// <see cref="TokenComposition.Output"/> of which is <see cref="TokensToday"/>.
    ///
    /// <para><b>This is a superset of the tile above it, not a decomposition of it</b>
    /// (issue #253). The tile headlines output; this says what else was billed alongside it,
    /// which on a Claude Code workload is roughly nine times as much again in cached prompt
    /// re-reads. The panel labels the two differently for that reason, see
    /// <c>PanelText.TokensUsedTodayLabel</c> in Presentation.</para>
    /// </summary>
    public TokenComposition CompositionToday { get; init; } = TokenComposition.Empty;

    /// <summary>Everything billed in the 31-day window. See <see cref="CompositionToday"/>.</summary>
    public TokenComposition Composition31Days { get; init; } = TokenComposition.Empty;

    /// <summary>
    /// Which models get their own colour, in slot order, one answer for the whole panel
    /// so a model wears the same colour on every tile. Derived from the 31-day window
    /// because it is the superset the other tiles draw from.
    /// </summary>
    public IReadOnlyList<string> ModelColourOrder { get; init; } = [];

    /// <summary>
    /// The rate card the Est. figures were priced from, so the panel can name its date and its
    /// provenance rather than presenting a figure whose rates the reader cannot trace.
    /// </summary>
    public RateCard Rates { get; init; } = ModelCatalog.Bundled;

    /// <summary>
    /// Whether <see cref="Rates"/> was old enough on the day these figures were built to be
    /// worth saying so beside them (<see cref="RateCard.StaleAfter"/>).
    ///
    /// <para>Decided in <see cref="Build"/>, which is the only place that knows both the card
    /// and the reader's own today, so the caveat cannot be rendered against a different day
    /// from the figures it qualifies.</para>
    /// </summary>
    public bool RatesAreStale { get; init; }

    /// <summary>
    /// Cache-write tokens in the 31-day window whose TTL was never recorded, priced at the
    /// 5-minute rate (GitHub issue #255).
    ///
    /// <para>Non-zero only for rows a build before the split ingested, out of reach of the
    /// re-ingest that recovers everything still on disk. The panel names the assumption where
    /// it applies rather than letting the figure stand on its own; zero means every write in
    /// the window carries its own TTL and there is nothing to caveat.</para>
    /// </summary>
    public long TtlUnrecordedCacheWrites { get; init; }

    /// <summary>
    /// Whether the window is only partially covered by recorded history.
    ///
    /// <para>ADR-0006 makes the panel state this: a small 31-day figure with no caveat
    /// reads as low usage rather than as short history. The sentence itself, "3 of 31
    /// days recorded", is built from <see cref="RecordedDays"/> and <see cref="WindowDays"/>
    /// in Presentation's TokenText.CoverageNote, which is panel copy and not this type's
    /// concern; this property only reports the fact the sentence is about.</para>
    ///
    /// <para><b><see cref="RecordedDays"/> counts days O-view has data <i>for</i>, not days
    /// with usage on them</b> (GitHub issue #142). Counting the latter inverted the caveat's
    /// whole purpose: a user who took a week off was told "18 of 31 days recorded", their
    /// history read as short when it was complete and their usage was simply low, which is
    /// precisely the misreading ADR-0006 wrote this label to prevent.</para>
    /// </summary>
    public bool HasPartialHistory => RecordedDays < WindowDays;

    /// <summary>True when work in the current session window is not drawing from the plan.</summary>
    public bool IsOffPlan => Divergence?.IsOffPlan == true;

    /// <summary>True when any credit-billed usage was recorded in the 31-day window.</summary>
    public bool HasCreditUsage => CreditTokens31Days > 0;

    /// <summary>
    /// Adds divergence analysis for the current session window. Kept separate from
    /// <see cref="Build"/> because it needs the plan-meter series, which lives in the
    /// provider layer, Core stays free of file-format knowledge here.
    /// </summary>
    /// <param name="meterAge">
    /// Age of the newest sample in <paramref name="planPercentsInWindow"/>. A series that has
    /// stopped being written is flat whatever the user is doing, so it is passed through rather
    /// than assumed current, see <see cref="DivergenceDetector.MaxMeterAge"/>.
    /// </param>
    public PanelStatistics WithDivergence(
        RollupStore store, DateTimeOffset windowStartUtc, IReadOnlyList<int> planPercentsInWindow,
        TimeSpan meterAge)
    {
        var windowUsage = store.GetUsageSince(windowStartUtc);
        var outputTokens = windowUsage.Sum(r => r.Tokens.Output);
        var result = DivergenceDetector.Evaluate(planPercentsInWindow, outputTokens, meterAge);

        // Only price the window when it is actually off-plan: otherwise this figure
        // would read as money spent when it is plan usage costing nothing marginal.
        var estOffPlan = result.IsOffPlan ? EstimateTotal(windowUsage) : null;

        return this with
        {
            Divergence = result,
            EstOffPlanValue = EstimatedUsd.Priced(estOffPlan),
        };
    }

    /// <param name="zone">
    /// The timezone the window is measured in, <b>always passed, never defaulted</b>.
    /// Reaching for <see cref="TimeZoneInfo.Local"/> in here would make every figure depend on
    /// whichever machine ran the code, which in the test suite means assertions that pass or
    /// fail by geography (the hazard issue #212 is about). The heads and
    /// <c>UsageEngineOptions</c> name it at the edge, where a display concern belongs.
    /// </param>
    public static PanelStatistics Build(
        RollupStore store, DateTimeOffset utcNow, TimeZoneInfo zone, int windowDays = 31)
    {
        var today = LocalDays.DateOf(utcNow, zone);
        var windowStart = today.AddDays(-(windowDays - 1));

        // Half-open over instants rather than a pair of dates: the window is 31 LOCAL days,
        // and the run of UTC time it covers is 30 × 24h plus however long the two DST days in
        // it actually were.
        var rollups = store.GetDailyRollups(
            LocalDays.StartUtc(windowStart, zone), LocalDays.EndUtc(today, zone), zone);
        var todayRollups = rollups.Where(r => r.Date == today).ToList();

        // Where recorded history begins, read as an instant and dated here, a store older
        // than the window means no day in the window is pre-install. Asking the ledger for its
        // oldest row replaces re-aggregating all of history to take the minimum of it.
        var firstRecorded = store.EarliestActivityUtc() is { } earliest
            ? LocalDays.DateOf(earliest, zone)
            : (DateOnly?)null;

        // Output tokens, like every other figure the panel headlines (issue #253). The bar
        // heights and the week-relative colour intensity both come from this, so the graph
        // and the tiles above it are measuring one thing.
        var byDate = rollups
            .GroupBy(r => r.Date)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Tokens.Output));

        // Everything billed, for the Overall view of the same graph. Grouped from the same
        // rollups so the two series cannot cover different days.
        var billedByDate = rollups
            .GroupBy(r => r.Date)
            .ToDictionary(g => g.Key, g => g.Sum(r => r.Tokens.Total));

        var series = new List<DayUsage>(windowDays);
        for (var day = windowStart; day <= today; day = day.AddDays(1))
        {
            var preInstall = firstRecorded is null || day < firstRecorded;
            series.Add(new DayUsage(
                day, byDate.GetValueOrDefault(day), preInstall, billedByDate.GetValueOrDefault(day)));
        }

        // Coverage is derived from the series rather than counted again in SQL (issue #142).
        // The store could only ever answer "how many days had usage", which is a different
        // question and the wrong one, and it disagreed with the graph rendered directly
        // beneath the label, from this same data. One derivation cannot disagree with itself.
        var recordedDays = series.Count(d => !d.PreInstall);

        // 31-day credit spend (GitHub issue #3): the estimated API-rate value of usage
        // on models that bill as extra usage rather than drawing from the plan window.
        // A retroactive per-model estimate, see CreditBilledModels for why this is
        // inferred, not read, and what it can miss.
        var creditRollups = rollups.Where(r => CreditBilledModels.IsCreditBilled(r.Model)).ToList();

        var est31 = EstimateTotal(rollups, out var unpriced);

        // Each figure is computed once here and wrapped once below, never two separate
        // computations of the same thing, which is exactly the trap a second, independent
        // typed path would be.
        var tokensToday = todayRollups.Sum(r => r.Tokens.Output);
        var estToday = EstimateTotal(todayRollups);
        var estTodayOutput = EstimateOutputTotal(todayRollups);
        var est31Output = EstimateOutputTotal(rollups);
        var tokens31Days = rollups.Sum(r => r.Tokens.Output);
        var creditTokens31Days = creditRollups.Sum(r => r.Tokens.Output);
        var estCredit31Days = EstimateTotal(creditRollups);
        var ttlUnrecordedCacheWrites = rollups.Sum(r => r.Tokens.CacheWriteTtlUnrecorded);

        // Output tokens throughout (issue #253). The Est. figures beside them are unchanged
        // and still price ALL four kinds, the token tile answers "what did I produce", the
        // value tile answers "what would this have cost", and they are allowed to be built
        // from different inputs precisely because each one names what it is.
        return new PanelStatistics(
            tokensToday,
            tokens31Days,
            recordedDays,
            windowDays,
            series,
            creditTokens31Days)
        {
            UnpricedModels = unpriced,
            // The card is carried on the result rather than looked up again at render time:
            // the tiles and the caveat beneath them have to describe the same rates, and "the
            // bundled card" is only the same answer for as long as there is one source.
            Rates = ModelCatalog.Bundled,
            RatesAreStale = ModelCatalog.Bundled.IsStaleOn(today),
            TtlUnrecordedCacheWrites = ttlUnrecordedCacheWrites,
            ModelsToday = SliceByModel(todayRollups),
            Models31Days = SliceByModel(rollups),
            ModelColourOrder = ModelBreakdown.ColourOrder(SliceByModel(rollups)),
            // Same rollups the totals above are summed from, split by token kind rather
            // than by model, so the composition cannot disagree with the figure it explains.
            CompositionToday = TokenComposition.From(todayRollups),
            Composition31Days = TokenComposition.From(rollups),
            TokensTodayCount = TokenCount.Measured(tokensToday),
            EstTodayValue = EstimatedUsd.Priced(estToday),
            EstTodayOutputValue = EstimatedUsd.Priced(estTodayOutput),
            Est31DaysOutputValue = EstimatedUsd.Priced(est31Output),
            Tokens31DaysCount = TokenCount.Measured(tokens31Days),
            Est31DaysValue = EstimatedUsd.Priced(est31),
            CreditTokens31DaysCount = TokenCount.Measured(creditTokens31Days),
            EstCredit31DaysValue = EstimatedUsd.Priced(estCredit31Days),
            TtlUnrecordedCacheWritesCount = TokenCount.Measured(ttlUnrecordedCacheWrites),
        };
    }

    /// <summary>
    /// Collapses rollups to one row per model. The store's grain is already (date ×
    /// model × modifiers × prompt tier), so this only drops the date. Each bucket keeps
    /// its own tier and is priced at it before the buckets are added, so a model with requests
    /// either side of its threshold is not priced as if all of them were on one side.
    ///
    /// A model's estimate is unavailable only when NOTHING of its usage could be priced, which
    /// for a single model means its rate is unknown. That is deliberately the same rule
    /// <see cref="EstimateTotal"/> applies to the whole window: unknown stays unknown and
    /// gets named, rather than being folded in as a zero that would understate the total.
    /// </summary>
    private static IReadOnlyList<ModelSlice> SliceByModel(IReadOnlyList<DailyRollup> rollups) =>
        rollups
            .GroupBy(r => r.Model, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var tokens = g.Sum(r => r.Tokens.Output);
                var estUsd = EstimateTotal(g.ToList());
                var estOutputUsd = EstimateOutputTotal(g.ToList());
                return new ModelSlice(g.Key, ModelDisplayName.For(g.Key), tokens)
                {
                    TokensCount = TokenCount.Measured(tokens),
                    EstUsdValue = EstimatedUsd.Priced(estUsd),
                    AllTokensCount = TokenCount.Measured(g.Sum(r => r.Tokens.Total)),
                    EstOutputUsdValue = EstimatedUsd.Priced(estOutputUsd),
                };
            })
            .OrderByDescending(s => s.Tokens)
            .ToList();

    /// <summary>
    /// Sums the priced rollups. Null only when there was something to price and NOTHING
    /// could be priced, an honest "unknown". Otherwise it returns the priced subtotal and
    /// reports the excluded models via <paramref name="unpriced"/>, so the UI can state the
    /// gap instead of blanking. Previously any single unpriced model returned null, which
    /// meant one unrecognised model id voided both Est. tiles even when 99% of the tokens
    /// were priceable (CLAUDE.md rule 6 is "explain the uncertainty", not "show nothing").
    /// </summary>
    private static decimal? EstimateTotal(IReadOnlyList<DailyRollup> rollups, out IReadOnlyList<string> unpriced) =>
        SumPriced(rollups, r => CostEstimator.EstimateUsd(r.Model, r.Tokens, r.Modifiers, tier: r.Tier), out unpriced);

    /// <summary>
    /// <see cref="EstimateTotal(IReadOnlyList{DailyRollup})"/> for output tokens alone. The
    /// same null rule, so an unpriced model stays unknown in the Output view as well.
    /// </summary>
    private static decimal? EstimateOutputTotal(IReadOnlyList<DailyRollup> rollups) =>
        SumPriced(rollups, r => CostEstimator.EstimateOutputUsd(r.Model, r.Tokens, r.Modifiers, tier: r.Tier), out _);

    private static decimal? SumPriced(
        IReadOnlyList<DailyRollup> rollups,
        Func<DailyRollup, decimal?> price,
        out IReadOnlyList<string> unpriced)
    {
        decimal total = 0;
        var priced = 0;
        var missing = new List<string>();

        foreach (var r in rollups)
        {
            if (price(r) is { } usd)
            {
                total += usd;
                priced++;
            }
            else if (!missing.Contains(r.Model, StringComparer.OrdinalIgnoreCase))
            {
                missing.Add(r.Model);
            }
        }

        unpriced = missing;
        return rollups.Count > 0 && priced == 0 ? null : total;
    }

    /// <summary>Overload for callers that don't surface the excluded-model list.</summary>
    private static decimal? EstimateTotal(IReadOnlyList<DailyRollup> rollups) =>
        EstimateTotal(rollups, out _);

}
