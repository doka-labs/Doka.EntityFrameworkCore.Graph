namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects one atomic operation on an owner's availability contributions.</summary>
[PublicAPI]
public enum GraphAvailabilityMutationOperation
{
    /// <summary>Replaces graph-controlled availability and explicitly clears recurrence contributions.</summary>
    Replace,

    /// <summary>Adds availability without changing existing recurrence contributions.</summary>
    Extend,

    /// <summary>Withdraws coverage while retaining the owning node or edge.</summary>
    Withdraw,
}
