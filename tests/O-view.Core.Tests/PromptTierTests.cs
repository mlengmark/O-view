using OView.Core.Pricing;

namespace OView.Core.Tests;

public class PromptTierTests
{
    private const long Threshold = 100_000;

    private static readonly ModelRates Tiered = new(
        1m, 5m, 1.25m, 2m, 0.1m,
        LongPrompt: new ModelRates(5m, 25m, 6.25m, 10m, 0.5m),
        LongPromptAboveTokens: Threshold);

    private static readonly ModelRates Flat = new(1m, 5m, 1.25m, 2m, 0.1m);

    private static TokenSplit Request(
        long input = 0, long write5m = 0, long write1h = 0, long unrecorded = 0, long read = 0, long output = 0) =>
        new(input, write5m, write1h, unrecorded, read, output);

    [Fact]
    public void ThePromptIsInputPlusEveryCacheWriteAndCacheReads()
    {
        var request = Request(input: 1, write5m: 10, write1h: 100, unrecorded: 1_000, read: 10_000, output: 999_999);

        // Output is not part of the prompt; the four TTL buckets are, whichever one holds a write.
        Assert.Equal(11_111, PromptLength.Of(request));
    }

    [Fact]
    public void ARequestAtTheThresholdIsNotLong_OneTokenOverIs()
    {
        Assert.Equal(PromptTier.Standard, PromptLength.TierOf(Tiered, Request(input: Threshold - 1)));
        Assert.Equal(PromptTier.Standard, PromptLength.TierOf(Tiered, Request(input: Threshold)));
        Assert.Equal(PromptTier.Long, PromptLength.TierOf(Tiered, Request(input: Threshold + 1)));
    }

    /// <summary>
    /// "A request's prompt length counts all of its input tokens, including cache reads and
    /// cache writes." A short question over a long cache read is a long prompt.
    /// </summary>
    [Fact]
    public void CacheReadsAndWritesCountTowardsTheTier()
    {
        Assert.Equal(PromptTier.Long, PromptLength.TierOf(Tiered, Request(input: 2_000, read: 99_000)));
        Assert.Equal(PromptTier.Long, PromptLength.TierOf(Tiered, Request(input: 1, write5m: Threshold)));
        Assert.Equal(PromptTier.Long, PromptLength.TierOf(Tiered, Request(input: 1, write1h: Threshold)));
        Assert.Equal(PromptTier.Long, PromptLength.TierOf(Tiered, Request(input: 1, unrecorded: Threshold)));
        Assert.Equal(PromptTier.Standard, PromptLength.TierOf(Tiered, Request(input: 40_000, read: 60_000)));
    }

    [Fact]
    public void OutputTokensNeverMakeARequestLong() =>
        Assert.Equal(PromptTier.Standard, PromptLength.TierOf(Tiered, Request(input: 10, output: 5_000_000)));

    [Fact]
    public void ARowWithNoThresholdIsStandardAtAnyLength() =>
        Assert.Equal(PromptTier.Standard, PromptLength.TierOf(Flat, Request(input: 5_000_000)));
}
