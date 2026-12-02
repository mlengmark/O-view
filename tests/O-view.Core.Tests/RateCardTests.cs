using OView.Core.Models;
using OView.Core.Pricing;

namespace OView.Core.Tests;

/// <summary>
/// The dated rate card and the drift check over it (GitHub issues #255 and #257).
///
/// <para>Two failures produced this mechanism and they fail differently. The cache-write
/// multiplier was a published price collapsed into a constant, which no amount of checking the
/// table's <i>date</i> would have caught. The Sonnet 5 row was a forecast entered as a fact,
/// wrong on the day it was written, so an age check would not have caught that either. Hence a
/// date that is data <b>and</b> a check that compares values.</para>
/// </summary>
public class RateCardTests
{
    [Fact]
    public void TheBundledCardIsDatedAsData_NotAsAComment()
    {
        // The whole point: something in the app can read this, so something can say it.
        Assert.Equal(RateCardSource.Bundled, ModelCatalog.Bundled.Source);
        Assert.Equal(ModelCatalog.AsOf, ModelCatalog.Bundled.AsOf);
        Assert.NotEmpty(ModelCatalog.Bundled.Models);
    }

    [Fact]
    public void StalenessIsMeasuredFromTheCardsOwnDate()
    {
        var card = ModelCatalog.Bundled with { AsOf = new DateOnly(2026, 1, 1) };

        Assert.False(card.IsStaleOn(new DateOnly(2026, 3, 31)));   // 89 days
        Assert.True(card.IsStaleOn(new DateOnly(2026, 4, 2)));     // 91 days
    }

    [Fact]
    public void FindMatchesANameExactlyOrWithADatedSnapshot_ThroughTheCard()
    {
        Assert.Equal("Opus 4.8", ModelCatalog.Bundled.Find("claude-opus-4-8-20260101")?.DisplayName);
        Assert.Equal("Opus 5", ModelCatalog.Bundled.Find("claude-opus-5")?.DisplayName);
        Assert.Null(ModelCatalog.Bundled.Find("claude-brandnew-9"));
    }

    [Theory]
    [InlineData("claude-opus-5-5-2026050")]      // seven digits
    [InlineData("claude-opus-5-5-202605011")]    // nine digits
    [InlineData("claude-opus-5-5-2026050a")]     // not all digits
    [InlineData("claude-opus-5-5-")]
    [InlineData("claude-opus-5-5x")]
    [InlineData("claude-opus-5-5-20260501-v2")]
    public void FindRejectsASuffixThatIsNotADatedSnapshot(string model)
    {
        Assert.Null(ModelCatalog.Bundled.Find(model));
    }

    [Fact]
    public void FindIsCaseInsensitive()
    {
        Assert.Equal("Opus 5.5", ModelCatalog.Bundled.Find("Claude-Opus-5-5")?.DisplayName);
    }

    [Fact]
    public void RatesForFailsToUnknown_ForEveryUnresolvableCase()
    {
        var fast = new UsageModifiers(ModifierValue.Applied, ModifierValue.Standard);
        var card = ModelCatalog.Bundled;

        Assert.Null(card.RatesFor("claude-brandnew-9", UsageModifiers.Standard));
        Assert.Null(card.RatesFor("claude-opus-5", UsageModifiers.From("turbo", null)));
        Assert.Null(card.RatesFor("claude-haiku-4-5", fast));

        Assert.NotNull(card.RatesFor("claude-opus-5", fast));
    }

    // ── the drift check ─────────────────────────────────────────────────────────────

    /// <summary>
    /// The published table's real shape, trimmed to four rows. Kept verbatim, including the
    /// parenthesised availability links and the padding, because those are exactly what a
    /// hand-written fixture would tidy away and a parser would then fail on.
    /// </summary>
    private const string PublishedMarkdown = """
        ## Model pricing

        The following table shows pricing for all Claude models:

        | Model                                                     | Base Input Tokens | 5m Cache Writes | 1h Cache Writes | Cache Hits & Refreshes | Output Tokens |
        | --------------------------------------------------------- | ----------------- | --------------- | --------------- | ---------------------- | ------------- |
        | Claude Fable 5                                            | $10 / MTok        | $12.50 / MTok   | $20 / MTok      | $1 / MTok              | $50 / MTok    |
        | Claude Mythos 5 ([limited availability](https://x/y))      | $10 / MTok        | $12.50 / MTok   | $20 / MTok      | $1 / MTok              | $50 / MTok    |
        | Claude Opus 5                                             | $5 / MTok         | $6.25 / MTok    | $10 / MTok      | $0.50 / MTok           | $25 / MTok    |
        | Claude Sonnet 5                                           | $2 / MTok         | $2.50 / MTok    | $4 / MTok       | $0.20 / MTok           | $10 / MTok    |

        ### Batch processing

        | Model         | Batch input | Batch output |
        | ------------- | ----------- | ------------ |
        | Claude Opus 5 | $2.50 / MTok | $12.50 / MTok |
        """;

    private static readonly DateOnly Today = new(2026, 8, 31);

    [Fact]
    public void ABundledCardThatMatchesThePublishedTableReportsNoDifferences()
    {
        var drift = PublishedRates.Compare(ModelCatalog.Bundled, PublishedMarkdown, Today);

        Assert.NotNull(drift);
        Assert.True(drift.Agrees, drift.Describe());
    }

    /// <summary>
    /// The case the check exists for, reconstructed: the table carrying the cancelled $3/$15
    /// forecast for Sonnet 5. Every column that moved is named, so a reader is told which
    /// figures were wrong rather than only that something was.
    /// </summary>
    [Fact]
    public void AWrongRateIsReportedPerColumn()
    {
        var forecast = ModelCatalog.Bundled with
        {
            Models = ModelCatalog.Bundled.Models
                .Select(e => e.DisplayName == "Sonnet 5"
                    ? e with { Rates = new ModelRates(3.00m, 15.00m, 3.75m, 6.00m, 0.30m) }
                    : e)
                .ToList(),
        };

        var drift = PublishedRates.Compare(forecast, PublishedMarkdown, Today);

        Assert.NotNull(drift);
        Assert.All(drift.Differences, d => Assert.Equal("Sonnet 5", d.Model));
        Assert.Equal(5, drift.Differences.Count);
        var input = drift.Differences.Single(d => d.Column == "input");
        Assert.Equal(3.00m, input.Ours);
        Assert.Equal(2.00m, input.Published);
    }

    /// <summary>
    /// The most important property here: a check that could not be made says so. Reporting
    /// agreement because the page did not parse is the one outcome that would make this
    /// mechanism worse than not having it (rule 6).
    /// </summary>
    [Theory]
    [InlineData("")]
    [InlineData("# Pricing\n\nSee claude.com/pricing.\n")]
    [InlineData("| Model | Batch input | Batch output |\n| --- | --- | --- |\n| Claude Opus 5 | $2.50 / MTok | $12.50 / MTok |")]
    public void APageThatDoesNotParseIsNull_NeverAnEmptyDifferenceList(string markdown)
    {
        Assert.Null(PublishedRates.Compare(ModelCatalog.Bundled, markdown, Today));
    }

    /// <summary>
    /// A model the page does not list is not a difference. The comparison matches on display
    /// name, so a rename upstream has to read as "could not check that row" rather than as a
    /// price change on every column of it.
    /// </summary>
    [Fact]
    public void AModelMissingFromThePublishedTableIsNotReportedAsADifference()
    {
        var drift = PublishedRates.Compare(ModelCatalog.Bundled, PublishedMarkdown, Today);

        Assert.NotNull(drift);
        Assert.True(drift.Agrees);
        // Haiku 4.5 is in the bundled card and not in this fixture's table.
        Assert.Contains(ModelCatalog.Bundled.Models, e => e.DisplayName == "Haiku 4.5");
    }

    private const string HaikuMarkdown = """
        ## Model pricing

        | Model            | Base Input Tokens | 5m Cache Writes | 1h Cache Writes | Cache Hits & Refreshes | Output Tokens |
        | ---------------- | ----------------- | --------------- | --------------- | ---------------------- | ------------- |
        | Claude Haiku 5.5 | $0.10 / MTok      | $0.125 / MTok   | $0.20 / MTok    | $0.01 / MTok           | $0.50 / MTok  |
        | Claude Opus 5    | $5 / MTok         | $6.25 / MTok    | $10 / MTok      | $0.50 / MTok           | $25 / MTok    |
        """;

    /// <summary>
    /// A row with no price has nothing to differ from. Even when the page lists the model, at
    /// a price, it is "not compared", never a price change and never a failed check. No bundled
    /// row is unpriced any more, so the card here has Haiku 5.5's price taken off.
    /// </summary>
    [Fact]
    public void AnUnpricedRowIsNotComparedEvenWhenThePageListsIt()
    {
        Assert.DoesNotContain(ModelCatalog.Bundled.Models, e => e.Rates is null);
        var card = WithHaiku(null);
        Assert.Contains(card.Models, e => e.DisplayName == "Haiku 5.5" && e.Rates is null);

        var drift = PublishedRates.Compare(card, HaikuMarkdown, Today);

        Assert.NotNull(drift);
        Assert.True(drift.Agrees, drift.Describe());
    }

    /// <summary>
    /// An unpriced row must not stand in for a comparison: a page that lists only models the
    /// card holds no price for compared nothing, so the check is null rather than an agreement.
    /// </summary>
    [Fact]
    public void AnUnpricedRowDoesNotCountAsAMatchedModel()
    {
        var unpricedOnly = WithHaiku(null, only: true);

        Assert.Null(PublishedRates.Compare(unpricedOnly, HaikuMarkdown, Today));
    }

    [Fact]
    public void AnUnpricedModelPricesNoRequestOnItsCard_FastOrNot()
    {
        var fast = new UsageModifiers(ModifierValue.Applied, ModifierValue.Standard);
        var card = WithHaiku(null);

        Assert.Null(card.RatesFor("claude-haiku-5-5", default));
        Assert.Null(card.RatesFor("claude-haiku-5-5-20260501", fast));
        Assert.Null(card.RatesFor("claude-haiku-5-5", default, PromptTier.Long));
    }

    /// <summary>
    /// The bundled Haiku 5.5 row: each tier is its own published row, a dated snapshot reads the
    /// same, and fast mode is unknown at both lengths, the page lists no fast price for it.
    /// </summary>
    [Theory]
    [InlineData("claude-haiku-5-5")]
    [InlineData("claude-haiku-5-5-20260501")]
    public void TheBundledHaiku55PricesEachTierAndNoFastRow(string model)
    {
        var fast = new UsageModifiers(ModifierValue.Applied, ModifierValue.Standard);

        Assert.Equal(TieredHaiku, ModelCatalog.Bundled.RatesFor(model, default));
        Assert.Equal(TieredHaiku.LongPrompt, ModelCatalog.Bundled.RatesFor(model, default, PromptTier.Long));
        Assert.Null(ModelCatalog.Bundled.RatesFor(model, fast));
        Assert.Null(ModelCatalog.Bundled.RatesFor(model, fast, PromptTier.Long));
    }

    // ── a model priced by prompt length ─────────────────────────────────────────────

    /// <summary>
    /// The page's own table lines for Haiku 5.5, verbatim, beside one ordinary row. Two rows of one
    /// name, told apart only by the label after it.
    /// </summary>
    private const string TieredMarkdown = """
        ## Model pricing

        | Model | Base input tokens | 5m cache writes | 1h cache writes | Cache hits and refreshes | Output tokens |
        | :---- | :---- | :---- | :---- | :---- | :---- |
        | Claude Opus 5 | $5 / MTok | $6.25 / MTok | $10 / MTok | $0.50 / MTok | $25 / MTok |
        | Claude Haiku 5.5 (for prompts up to 100,000 tokens) | $0.10 / MTok | $0.125 / MTok | $0.20 / MTok | $0.01 / MTok | $0.50 / MTok |
        | Claude Haiku 5.5 (for prompts over 100,000 tokens) | $0.50 / MTok | $0.625 / MTok | $1 / MTok | $0.05 / MTok | $2.50 / MTok |
        """;

    private const string ShortHaikuLine =
        "| Claude Haiku 5.5 (for prompts up to 100,000 tokens) | $0.10 / MTok | $0.125 / MTok | $0.20 / MTok | $0.01 / MTok | $0.50 / MTok |";

    private const string LongHaikuLine =
        "| Claude Haiku 5.5 (for prompts over 100,000 tokens) | $0.50 / MTok | $0.625 / MTok | $1 / MTok | $0.05 / MTok | $2.50 / MTok |";

    /// <summary>Haiku 5.5 at the page's prices, both tiers and the threshold.</summary>
    private static readonly ModelRates TieredHaiku =
        new(0.10m, 0.50m, 0.125m, 0.20m, 0.01m,
            LongPrompt: new ModelRates(0.50m, 2.50m, 0.625m, 1.00m, 0.05m),
            LongPromptAboveTokens: 100_000);

    /// <summary>The bundled card with Haiku 5.5's row replaced, and optionally nothing else.</summary>
    private static RateCard WithHaiku(ModelRates? rates, bool only = false) => ModelCatalog.Bundled with
    {
        Models = ModelCatalog.Bundled.Models
            .Where(e => !only || e.DisplayName == "Haiku 5.5")
            .Select(e => e.DisplayName == "Haiku 5.5" ? e with { Rates = rates } : e)
            .ToList(),
    };

    private static RateCard WithWrongOpus5(RateCard card) => card with
    {
        Models = card.Models
            .Select(e => e.DisplayName == "Opus 5"
                ? e with { Rates = e.Rates! with { InputPerMTok = 6.00m } }
                : e)
            .ToList(),
    };

    /// <summary>
    /// Both tiers are read, threshold included. Before, the long row overwrote the short one, so a
    /// card at the page's prices would have reported its short row as five price changes.
    /// </summary>
    [Fact]
    public void ATieredCardRowAtThePagesPricesAgreesWithBothTiers()
    {
        var drift = PublishedRates.Compare(WithHaiku(TieredHaiku, only: true), TieredMarkdown, Today);

        // Not null: Haiku 5.5 was the only model, so a non-null result means it was compared.
        Assert.NotNull(drift);
        Assert.True(drift.Agrees, drift.Describe());
    }

    [Fact]
    public void AShortTierDifferenceIsReportedPerColumn_AndNamesItsTier()
    {
        var card = WithHaiku(TieredHaiku with { InputPerMTok = 0.20m });

        var drift = PublishedRates.Compare(card, TieredMarkdown, Today);

        Assert.NotNull(drift);
        var delta = Assert.Single(drift.Differences);
        Assert.Equal(new RateDelta("Haiku 5.5", "input, prompts up to 100,000 tokens", 0.20m, 0.10m), delta);
    }

    [Fact]
    public void ALongTierDifferenceIsReportedPerColumn_AndNamesItsTier()
    {
        var card = WithHaiku(TieredHaiku with
        {
            LongPrompt = TieredHaiku.LongPrompt! with { OutputPerMTok = 3.00m, CacheReadPerMTok = 0.06m },
        });

        var drift = PublishedRates.Compare(card, TieredMarkdown, Today);

        Assert.NotNull(drift);
        Assert.Equal(
            new[]
            {
                new RateDelta("Haiku 5.5", "cache read, prompts over 100,000 tokens", 0.06m, 0.05m),
                new RateDelta("Haiku 5.5", "output, prompts over 100,000 tokens", 3.00m, 2.50m),
            },
            drift.Differences);
    }

    /// <summary>The threshold is a published fact too, and the log names it as tokens, not dollars.</summary>
    [Fact]
    public void ADifferentThresholdIsReportedAsTokens()
    {
        var card = WithHaiku(TieredHaiku with { LongPromptAboveTokens = 200_000 });

        var drift = PublishedRates.Compare(card, TieredMarkdown, Today);

        Assert.NotNull(drift);
        var delta = Assert.Single(drift.Differences);
        Assert.Equal(
            new RateDelta("Haiku 5.5", "long-prompt threshold, tokens", 200_000m, 100_000m, IsPrice: false),
            delta);
        Assert.Contains("long-prompt threshold, tokens ours 200000 published 100000", drift.Describe());
        Assert.DoesNotContain("$200000", drift.Describe());
    }

    /// <summary>
    /// A card row priced the same at every length, against the page's two tiers: comparing it with
    /// either tier would be wrong, so Haiku 5.5 is not compared, and Opus 5 still is.
    /// </summary>
    [Fact]
    public void AnUntieredCardRowIsNotComparedAgainstATieredPageRow()
    {
        var flat = new ModelRates(0.10m, 0.50m, 0.125m, 0.20m, 0.01m);

        Assert.Null(PublishedRates.Compare(WithHaiku(flat, only: true), TieredMarkdown, Today));

        var drift = PublishedRates.Compare(WithWrongOpus5(WithHaiku(flat)), TieredMarkdown, Today);
        Assert.NotNull(drift);
        var delta = Assert.Single(drift.Differences);
        Assert.Equal("Opus 5", delta.Model);
    }

    /// <summary>The other way round: a tiered card row against a page listing one price.</summary>
    [Fact]
    public void ATieredCardRowIsNotComparedAgainstAnUntieredPageRow()
    {
        Assert.Null(PublishedRates.Compare(WithHaiku(TieredHaiku, only: true), HaikuMarkdown, Today));
    }

    /// <summary>
    /// Labels that cannot be read as one "up to" and one "over" pair at one threshold leave Haiku
    /// 5.5 not compared, never compared against whichever row survived; Opus 5 is still compared.
    /// </summary>
    [Theory]
    [InlineData("reworded label",
        "| Claude Haiku 5.5 (for prompts up to 100K tokens) | $0.10 / MTok | $0.125 / MTok | $0.20 / MTok | $0.01 / MTok | $0.50 / MTok |",
        "| Claude Haiku 5.5 (for prompts over 100K tokens) | $0.50 / MTok | $0.625 / MTok | $1 / MTok | $0.05 / MTok | $2.50 / MTok |")]
    [InlineData("short tier alone", ShortHaikuLine, "")]
    [InlineData("long tier alone", "", LongHaikuLine)]
    [InlineData("two thresholds",
        ShortHaikuLine,
        "| Claude Haiku 5.5 (for prompts over 200,000 tokens) | $0.50 / MTok | $0.625 / MTok | $1 / MTok | $0.05 / MTok | $2.50 / MTok |")]
    [InlineData("the same tier twice", ShortHaikuLine, ShortHaikuLine)]
    [InlineData("no labels at all",
        "| Claude Haiku 5.5 | $0.10 / MTok | $0.125 / MTok | $0.20 / MTok | $0.01 / MTok | $0.50 / MTok |",
        "| Claude Haiku 5.5 | $0.50 / MTok | $0.625 / MTok | $1 / MTok | $0.05 / MTok | $2.50 / MTok |")]
    public void TierRowsThatCannotBeReadLeaveTheModelNotCompared(string because, string first, string second)
    {
        var markdown = string.Join('\n', new[]
        {
            "| Model | Base input tokens | 5m cache writes | 1h cache writes | Cache hits and refreshes | Output tokens |",
            "| :---- | :---- | :---- | :---- | :---- | :---- |",
            "| Claude Opus 5 | $5 / MTok | $6.25 / MTok | $10 / MTok | $0.50 / MTok | $25 / MTok |",
            first,
            second,
        }.Where(line => line.Length > 0));

        Assert.True(PublishedRates.Compare(WithHaiku(TieredHaiku, only: true), markdown, Today) is null, because);

        var drift = PublishedRates.Compare(WithWrongOpus5(WithHaiku(TieredHaiku)), markdown, Today);
        Assert.NotNull(drift);
        var delta = Assert.Single(drift.Differences);
        Assert.Equal("Opus 5", delta.Model);
    }

    /// <summary>
    /// Haiku 5.5 as bundled is compared against the page's two tiers, and finds no difference in
    /// either price or in the threshold, with the ordinary row beside it agreeing too.
    /// </summary>
    [Fact]
    public void TheBundledHaikuAgreesWithThePagesTiers()
    {
        var drift = PublishedRates.Compare(ModelCatalog.Bundled, TieredMarkdown, Today);

        Assert.NotNull(drift);
        Assert.True(drift.Agrees, drift.Describe());

        // Compared, not skipped: Haiku 5.5 alone is a match, and it names a difference once its
        // price is wrong.
        Assert.NotNull(PublishedRates.Compare(WithHaiku(TieredHaiku, only: true), TieredMarkdown, Today));
        var wrong = PublishedRates.Compare(
            WithHaiku(ModelCatalog.Bundled.Find("claude-haiku-5-5")!.Rates! with { OutputPerMTok = 0.60m }, only: true),
            TieredMarkdown, Today);
        Assert.NotNull(wrong);
        Assert.Equal("Haiku 5.5", Assert.Single(wrong.Differences).Model);
    }

    [Fact]
    public void ATierlessHaikuRowStaysNotComparedAgainstThePagesTiers()
    {
        Assert.Null(PublishedRates.Compare(WithHaiku(null, only: true), TieredMarkdown, Today));
    }

    /// <summary>
    /// The same table, naming its rows by model id instead of by display name, a page that
    /// parses perfectly and matches nothing.
    /// </summary>
    private const string RenamedMarkdown = """
        ## Model pricing

        | Model          | Base Input Tokens | 5m Cache Writes | 1h Cache Writes | Cache Hits & Refreshes | Output Tokens |
        | -------------- | ----------------- | --------------- | --------------- | ---------------------- | ------------- |
        | claude-opus-5  | $5 / MTok         | $6.25 / MTok    | $10 / MTok      | $0.50 / MTok           | $25 / MTok    |
        | claude-sonnet-5 | $2 / MTok        | $2.50 / MTok    | $4 / MTok       | $0.20 / MTok           | $10 / MTok    |
        """;

    /// <summary>
    /// One missing model is "could not check that row"; every model missing is "could not
    /// check", full stop. Without this the check reports agreement on the strength of zero
    /// comparisons and goes on doing it weekly, a permanent silent pass, which is worse than
    /// no check at all because it reads as evidence.
    /// </summary>
    [Fact]
    public void APageThatMatchesNoModelAtAllIsNull_NotAnAgreement()
    {
        Assert.Null(PublishedRates.Compare(ModelCatalog.Bundled, RenamedMarkdown, Today));
    }

    /// <summary>
    /// Fast mode is published for Fable 5.2, Mythos 5.2, Opus 5.5 and Opus 5. Nothing else has
    /// one, Opus 4.8 included, whose row went when the page stopped listing it. Opus 4.6 is pinned by
    /// name because it briefly carried a fast row at standard rates on the reasoning that it
    /// accepts the flag, accepting a flag is not a published price, and standing the cheaper
    /// rate in for a missing one is the failure this design is written against (issue #257).
    /// </summary>
    private static readonly Dictionary<string, decimal> FastInputPerMTok = new()
    {
        ["claude-opus-5-5"] = 8.00m,
        ["claude-fable-5-2"] = 16.00m,
        ["claude-mythos-5-2"] = 16.00m,
        ["claude-opus-5"] = 10.00m,
    };

    [Theory]
    [InlineData("claude-opus-5-5", true)]
    [InlineData("claude-fable-5-2", true)]
    [InlineData("claude-mythos-5-2", true)]
    [InlineData("claude-opus-5", true)]
    [InlineData("claude-opus-4-8", false)]
    [InlineData("claude-fable-5-1", false)]
    [InlineData("claude-fable-5", false)]
    [InlineData("claude-sonnet-5-5", false)]
    [InlineData("claude-opus-4-7", false)]
    [InlineData("claude-opus-4-6", false)]
    [InlineData("claude-opus-4-5", false)]
    [InlineData("claude-sonnet-5", false)]
    [InlineData("claude-haiku-4-5", false)]
    public void OnlyTheModelsWithAPublishedFastRowCanPriceAFastRequest(string model, bool priced)
    {
        var fast = new UsageModifiers(ModifierValue.Applied, ModifierValue.Standard);
        var rates = ModelCatalog.Bundled.RatesFor(model, fast);

        if (!priced)
        {
            Assert.Null(rates);
            return;
        }

        Assert.NotNull(rates);
        // Priced at the published fast rate, and specifically not at the standard one.
        Assert.Equal(FastInputPerMTok[model], rates.InputPerMTok);
        Assert.NotEqual(ModelCatalog.Bundled.RatesFor(model, UsageModifiers.Standard)!.InputPerMTok,
            rates.InputPerMTok);
    }
    /// <summary>
    /// Every column of each new fast row, because the cache columns are the published
    /// multipliers applied to the fast input rate and a hit is 0.05x on Opus 5.5 but 0.025x on
    /// Fable and Mythos 5.2, so a copied row would be wrong in one column and right in four.
    /// </summary>
    [Theory]
    [InlineData("claude-opus-5-5", 8.00, 40.00, 10.00, 16.00, 0.40)]
    [InlineData("claude-fable-5-2", 16.00, 80.00, 20.00, 32.00, 0.40)]
    [InlineData("claude-mythos-5-2", 16.00, 80.00, 20.00, 32.00, 0.40)]
    public void FastRowsCarryEveryColumn(
        string model, double input, double output, double write5m, double write1h, double read)
    {
        var fast = new UsageModifiers(ModifierValue.Applied, ModifierValue.Standard);
        var rates = ModelCatalog.Bundled.RatesFor(model, fast)!;

        Assert.Equal(
            ((decimal)input, (decimal)output, (decimal)write5m, (decimal)write1h, (decimal)read),
            (rates.InputPerMTok, rates.OutputPerMTok, rates.CacheWrite5mPerMTok,
             rates.CacheWrite1hPerMTok, rates.CacheReadPerMTok));
    }
}
