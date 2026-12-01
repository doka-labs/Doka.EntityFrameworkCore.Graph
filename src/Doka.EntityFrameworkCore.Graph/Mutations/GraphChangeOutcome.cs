namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Distinguishes a persisted change from an already matching value.</summary>
[PublicAPI]
public enum GraphChangeOutcome
{
    /// <summary>The operation changed stored state.</summary>
    Changed,

    /// <summary>The requested state already matched.</summary>
    Unchanged,
}
