namespace Doka.Graph;

/// <summary>Describes replacement activation independently of any earlier phase rollback.</summary>
[PublicAPI]
public enum GraphRebuildActivationState
{
    /// <summary>The replacement's committed activation could not be established.</summary>
    Unknown,

    /// <summary>A qualified observation established that the replacement is not active.</summary>
    NoReplacementActive,

    /// <summary>A qualified observation established that the replacement is active.</summary>
    ReplacementActive,
}
