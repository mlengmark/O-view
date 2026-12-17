using System.Text.Json.Serialization;

namespace OView.Core.Models;

/// <summary>
/// What the panel's figures and chart count. Named in Core because the setting that
/// remembers the choice and the Presentation that applies it must agree on the two values
/// without either referencing the other.
/// </summary>
public enum PanelMeasure
{
    /// <summary>
    /// Output tokens only, priced at the output rate only. The default for a fresh install:
    /// it answers "what did I produce".
    /// </summary>
    Output,

    /// <summary>
    /// Everything billed, priced in full, which is what "Est. value" has always meant. It
    /// answers "what did this cost to run", cached prompt re-reads included.
    /// </summary>
    Overall,
}

/// <summary>
/// Which side of the local block is showing. The settings file stores the words
/// <c>Totals</c> and <c>Models</c>, as v1.3.4 wrote them, so a saved view opens on the same
/// face after an upgrade and a downgrade alike: the first face keeps the first word and the
/// second keeps the second, whatever the members are now called.
/// </summary>
public enum PanelFace
{
    /// <summary>The doughnuts, their legend and the chart.</summary>
    [JsonStringEnumMemberName("Totals")]
    Charts,

    /// <summary>The table of every model, with its total, and in Overall the table of token kinds.</summary>
    [JsonStringEnumMemberName("Models")]
    Breakdown,
}
