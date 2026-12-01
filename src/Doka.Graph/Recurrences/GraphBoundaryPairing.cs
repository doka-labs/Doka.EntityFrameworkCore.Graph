namespace Doka.Graph;

/// <summary>Selects the permitted pairing of explicitly retained fold boundaries.</summary>
[PublicAPI]
public enum GraphBoundaryPairing
{
    /// <summary>No pairing has been selected; a required pairing rejects this value.</summary>
    Unspecified,

    /// <summary>Uses the earliest selected start and the latest selected end.</summary>
    Outer,

    /// <summary>Pairs UTC-ranked boundaries, sharing a unique boundary with both partners.</summary>
    Corresponding,
}
