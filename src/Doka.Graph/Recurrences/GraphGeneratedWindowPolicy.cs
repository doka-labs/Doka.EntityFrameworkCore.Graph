namespace Doka.Graph;

/// <summary>Selects the response to an empty or reversed generated calendar window.</summary>
[PublicAPI]
public enum GraphGeneratedWindowPolicy
{
    /// <summary>No policy has been selected; preparation rejects this value.</summary>
    Unspecified,

    /// <summary>Omits only the unusable selected window partner.</summary>
    SkipOccurrence,

    /// <summary>Reports an unusable selected window while preserving its distinct reason.</summary>
    Error,
}
