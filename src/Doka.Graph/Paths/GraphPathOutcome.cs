namespace Doka.Graph;

/// <summary>Distinguishes a proved path from a proved absence of any admissible structural route.</summary>
[PublicAPI]
public enum GraphPathOutcome
{
    /// <summary>A complete admissible path was found.</summary>
    Found,

    /// <summary>The completed search proved that no admissible route exists.</summary>
    NoRoute,
}
