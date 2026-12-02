using OView.Core.Models;
using OView.Core.Pricing;

namespace OView.Core.Tests;

/// <summary>
/// The catalog replaced three hand-maintained tables keyed on the same prefixes
/// (GitHub issue #56). These tests pin the properties that made keeping them in sync a
/// manual job, a row that is half-filled, or a caption that names a different set than
/// the classifier matches, must fail here rather than in front of a user.
/// </summary>
public class ModelCatalogTests
{
    [Theory]
    [InlineData("claude-opus-5", "Opus 5")]
    [InlineData("claude-opus-4-8", "Opus 4.8")]
    [InlineData("claude-fable-5", "Fable 5")]
    [InlineData("claude-haiku-4-5", "Haiku 4.5")]
    [InlineData("claude-opus-5-5", "Opus 5.5")]
    [InlineData("claude-sonnet-5-5", "Sonnet 5.5")]
    [InlineData("claude-fable-5-2", "Fable 5.2")]
    [InlineData("claude-fable-5-1", "Fable 5.1")]
    [InlineData("claude-mythos-5-2", "Mythos 5.2")]
    [InlineData("claude-mythos-5-1", "Mythos 5.1")]
    [InlineData("claude-sonnet-5", "Sonnet 5")]
    [InlineData("claude-sonnet-4-6", "Sonnet 4.6")]
    [InlineData("claude-sonnet-4-5", "Sonnet 4.5")]
    [InlineData("claude-sonnet-4", "Sonnet 4")]
    public void Find_ResolvesKnownModels(string model, string expectedName)
    {
        Assert.Equal(expectedName, ModelCatalog.Find(model)?.DisplayName);
    }

    [Fact]
    public void Find_MatchesDatedSnapshots()
    {
        // Transcripts carry dated ids; they must resolve to the base model's row.
        Assert.Equal("Opus 5", ModelCatalog.Find("claude-opus-5-20260501")?.DisplayName);
    }

    [Theory]
    [InlineData("claude-opus-5-5-20260501", "Opus 5.5")]
    [InlineData("claude-sonnet-5-5-20260501", "Sonnet 5.5")]
    [InlineData("claude-fable-5-2-20260501", "Fable 5.2")]
    [InlineData("claude-fable-5-1-20260501", "Fable 5.1")]
    [InlineData("claude-mythos-5-2-20260501", "Mythos 5.2")]
    [InlineData("claude-sonnet-4-6-20260501", "Sonnet 4.6")]
    [InlineData("claude-sonnet-4-5-20250929", "Sonnet 4.5")]
    [InlineData("claude-sonnet-4-20250514", "Sonnet 4")]
    public void Find_ResolvesADatedSnapshotToItsOwnRow(string model, string expectedName)
    {
        Assert.Equal(expectedName, ModelCatalog.Find(model)?.DisplayName);
    }

    [Fact]
    public void Find_NeverResolvesAPointRelease_ToTheModelItStartsWith()
    {
        // A bare prefix rule named Opus 5.5 work "Opus 5" and priced it at Opus 5's rates.
        Assert.NotEqual("Opus 5", ModelCatalog.Find("claude-opus-5-5")?.DisplayName);
        Assert.NotEqual("Opus 5", ModelCatalog.Find("claude-opus-5-5-20260501")?.DisplayName);
        Assert.NotEqual("Sonnet 5", ModelCatalog.Find("claude-sonnet-5-5")?.DisplayName);
        Assert.NotEqual("Fable 5", ModelCatalog.Find("claude-fable-5-2")?.DisplayName);
        Assert.NotEqual("Sonnet 4", ModelCatalog.Find("claude-sonnet-4-6")?.DisplayName);
    }

    [Theory]
    [InlineData("claude-opus-5-6")]
    [InlineData("claude-sonnet-5-6")]
    [InlineData("claude-fable-5-3")]
    [InlineData("claude-mythos-5-3")]
    [InlineData("claude-sonnet-4-7")]
    [InlineData("claude-opus-6")]
    public void Find_ReadsAVersionNewerThanAnyRow_AsUnrecognised(string model)
    {
        Assert.Null(ModelCatalog.Find(model));
        Assert.Null(CostEstimator.EstimateUsd(model, TokenSplit.Empty with { Input = 1_000_000 }));
    }

    [Theory]
    [InlineData("claude-haiku-5-5")]
    [InlineData("claude-haiku-5-5-20260501")]
    [InlineData("CLAUDE-HAIKU-5-5")]
    public void Find_NamesHaiku55_WithItsBillingClassAndBothPrices(string model)
    {
        // Anthropic prices Haiku 5.5 by prompt length per request, so the row carries both
        // prices and the threshold, each as the page publishes it.
        var entry = ModelCatalog.Find(model);

        Assert.NotNull(entry);
        Assert.Equal("Haiku 5.5", entry.DisplayName);
        Assert.Equal(BillingClass.Plan, entry.Billing);
        var rates = Assert.IsType<ModelRates>(entry.Rates);
        Assert.Equal(new ModelRates(0.10m, 0.50m, 0.125m, 0.20m, 0.01m), rates with { LongPrompt = null, LongPromptAboveTokens = null });
        Assert.Equal(new ModelRates(0.50m, 2.50m, 0.625m, 1.00m, 0.05m), rates.LongPrompt);
        Assert.Equal(100_000, rates.LongPromptAboveTokens);
        Assert.Null(rates.Fast);
        Assert.Null(rates.LongPrompt!.Fast);
        Assert.Equal("Haiku 5.5", ModelDisplayName.For(model));

        // A million input tokens of one short request, then of one long one.
        var input = TokenSplit.Empty with { Input = 1_000_000 };
        Assert.Equal(0.10m, CostEstimator.EstimateUsd(model, input));
        Assert.Equal(0.50m, CostEstimator.EstimateUsd(model, input, tier: PromptTier.Long));
    }

    [Fact]
    public void Find_ReadsBareHaiku5_AsUnrecognised_NotAsHaiku55()
    {
        Assert.Null(ModelCatalog.Find("claude-haiku-5"));
        Assert.Null(CostEstimator.EstimateUsd("claude-haiku-5", TokenSplit.Empty with { Input = 1_000_000 }));
    }

    [Theory]
    [InlineData("claude-opus-5-5", 4.00, 20.00, 5.00, 8.00, 0.20)]
    [InlineData("claude-sonnet-5-5", 2.00, 10.00, 2.50, 4.00, 0.10)]
    [InlineData("claude-fable-5-2", 8.00, 40.00, 10.00, 16.00, 0.20)]
    [InlineData("claude-mythos-5-2", 8.00, 40.00, 10.00, 16.00, 0.20)]
    [InlineData("claude-fable-5-1", 10.00, 50.00, 12.50, 20.00, 0.25)]
    [InlineData("claude-mythos-5-1", 10.00, 50.00, 12.50, 20.00, 0.25)]
    [InlineData("claude-fable-5", 10.00, 50.00, 12.50, 20.00, 1.00)]
    [InlineData("claude-sonnet-4-6", 3.00, 15.00, 3.75, 6.00, 0.30)]
    [InlineData("claude-sonnet-4-5", 3.00, 15.00, 3.75, 6.00, 0.30)]
    public void EachRow_CarriesItsOwnPublishedRates(
        string model, double input, double output, double write5m, double write1h, double read)
    {
        var rates = ModelCatalog.Find(model)!.Rates!;

        Assert.Equal(
            ((decimal)input, (decimal)output, (decimal)write5m, (decimal)write1h, (decimal)read),
            (rates.InputPerMTok, rates.OutputPerMTok, rates.CacheWrite5mPerMTok,
             rates.CacheWrite1hPerMTok, rates.CacheReadPerMTok));
    }

    [Theory]
    [InlineData("claude-fable-5-2", BillingClass.Credit)]
    [InlineData("claude-fable-5-1", BillingClass.Credit)]
    [InlineData("claude-mythos-5-2", BillingClass.Credit)]
    [InlineData("claude-mythos-5-1", BillingClass.Credit)]
    [InlineData("claude-opus-5-5", BillingClass.Plan)]
    [InlineData("claude-sonnet-5-5", BillingClass.Plan)]
    [InlineData("claude-sonnet-4-6", BillingClass.Plan)]
    public void EachNewRow_HasItsBillingClass(string model, BillingClass expected)
    {
        Assert.Equal(expected, ModelCatalog.Find(model)?.Billing);
    }

    [Fact]
    public void Find_ReturnsNull_ForUnrecognisedModel()
    {
        // No row means no guess: the UI shows the raw id and names it as unpriced,
        // rather than inventing a name or a rate from the pattern (rule 6).
        Assert.Null(ModelCatalog.Find("claude-brandnew-9"));
        Assert.Null(ModelCatalog.Find("unknown"));
    }

    [Fact]
    public void Find_DoesNotDependOnDeclarationOrder()
    {
        // The three predecessor tables matched with FirstOrDefault and relied on being
        // written "most-specific first", which made declaration order load-bearing
        // without saying so. A name now matches exactly or with a dated suffix, so no row
        // can shadow another wherever it sits.
        var entry = ModelCatalog.Find("claude-opus-4-8");

        Assert.Equal("claude-opus-4-8", entry?.Prefix);
        Assert.Equal("Opus 4.8", entry?.DisplayName);
    }

    [Fact]
    public void EveryEntry_IsFullySpecified()
    {
        // The failure the catalog exists to prevent: a model added to one table and
        // forgotten in another. One row now means it cannot be partially added, and
        // this asserts no row was left with a placeholder.
        foreach (var billing in new[] { BillingClass.Plan, BillingClass.Credit })
        {
            foreach (var entry in ModelCatalog.InClass(billing))
            {
                Assert.StartsWith("claude-", entry.Prefix, StringComparison.Ordinal);
                Assert.NotEmpty(entry.DisplayName);
                Assert.NotEqual(entry.Prefix, entry.DisplayName);
                // Every published column, not just the two the table used to carry. A row
                // half-filled in the new columns would price cache traffic at zero, which
                // is a confident wrong number rather than a visible gap (issue #255).
                var rates = Assert.IsType<ModelRates>(entry.Rates);

                Assert.True(rates.InputPerMTok > 0, $"{entry.Prefix} has no input rate");
                Assert.True(rates.OutputPerMTok > 0, $"{entry.Prefix} has no output rate");
                Assert.True(rates.CacheWrite5mPerMTok > 0, $"{entry.Prefix} has no 5m cache-write rate");
                Assert.True(rates.CacheWrite1hPerMTok > 0, $"{entry.Prefix} has no 1h cache-write rate");
                Assert.True(rates.CacheReadPerMTok > 0, $"{entry.Prefix} has no cache-read rate");

                // A tiered row is whole at both lengths, and its long prices exceed the short
                // ones: a long row half-filled would price long prompts' cache at zero.
                if (rates.LongPrompt is { } longRow)
                {
                    Assert.NotNull(rates.LongPromptAboveTokens);
                    Assert.True(longRow.InputPerMTok > rates.InputPerMTok, $"{entry.Prefix} long input");
                    Assert.True(longRow.OutputPerMTok > rates.OutputPerMTok, $"{entry.Prefix} long output");
                    Assert.True(longRow.CacheWrite5mPerMTok > 0, $"{entry.Prefix} has no long 5m cache-write rate");
                    Assert.True(longRow.CacheWrite1hPerMTok > 0, $"{entry.Prefix} has no long 1h cache-write rate");
                    Assert.True(longRow.CacheReadPerMTok > 0, $"{entry.Prefix} has no long cache-read rate");
                }
            }
        }
    }

    [Fact]
    public void EveryModel_IsNameable_AndPricedOnlyWhenItHasRates()
    {
        // CostEstimator and ModelDisplayName read the same rows, so a model that can be
        // priced can always be named. Previously these were separate tables and either
        // could be missing while the other was present.
        foreach (var entry in ModelCatalog.InClass(BillingClass.Plan)
                     .Concat(ModelCatalog.InClass(BillingClass.Credit)))
        {
            // A row with no rates is named and unpriced: the one way the two may differ.
            Assert.Equal(entry.Rates is not null, CostEstimator.EstimateUsd(
                entry.Prefix, TokenSplit.Empty with { Input = 1_000_000 }) is not null);
            Assert.Equal(entry.DisplayName, ModelDisplayName.For(entry.Prefix));
        }
    }

    // CreditDisplayList_* moved to PanelTextTests.cs, the caption they check is built in
    // Presentation now, from CreditBilledModels.Models.
}
