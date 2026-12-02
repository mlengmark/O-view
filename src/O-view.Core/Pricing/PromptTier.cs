namespace OView.Core.Pricing;

/// <summary>
/// Which of a model's two prices a request pays. A rate row with no long-prompt row has one
/// price and every request is <see cref="Standard"/> to it, whatever its length.
/// </summary>
public enum PromptTier
{
    /// <summary>The lower price: a prompt up to and including the row's threshold.</summary>
    Standard,

    /// <summary>The higher price: a prompt longer than the row's threshold.</summary>
    Long,
}

/// <summary>
/// How long a request's prompt was, and so which <see cref="PromptTier"/> it pays.
///
/// <para>Anthropic prices some models by prompt length per request, and the page is explicit
/// about what counts: "A request's prompt length counts all of its input tokens, including
/// cache reads and cache writes." So cache traffic moves a request across the line: a
/// 2,000-token question on top of a 120,000-token cache read is a long prompt. Output tokens do
/// not count, they are not part of the prompt.</para>
///
/// <para><b>This is per request, and a <see cref="TokenSplit"/> is only one request's tokens
/// when the caller says it is.</b> Summing a day of requests and asking its tier would call
/// every busy day long.</para>
/// </summary>
public static class PromptLength
{
    /// <summary>
    /// The prompt tokens of one request: input, every cache write whatever its TTL, and cache
    /// reads. Output is not included.
    /// </summary>
    public static long Of(TokenSplit request) => request.Input + request.CacheWrite + request.CacheRead;

    /// <summary>
    /// The tier one request pays on <paramref name="rates"/>: <see cref="PromptTier.Long"/> when
    /// the row has a threshold and the prompt is over it, otherwise <see cref="PromptTier.Standard"/>.
    /// A prompt of exactly the threshold is not over it.
    /// </summary>
    public static PromptTier TierOf(ModelRates rates, TokenSplit request) =>
        rates.LongPromptAboveTokens is { } above && Of(request) > above
            ? PromptTier.Long
            : PromptTier.Standard;
}
