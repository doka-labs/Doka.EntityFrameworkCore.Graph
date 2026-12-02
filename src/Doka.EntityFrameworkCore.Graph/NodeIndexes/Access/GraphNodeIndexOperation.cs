namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the explicit lifecycle operation being qualified for a named node index.</summary>
[PublicAPI]
public enum GraphNodeIndexOperation
{
    /// <summary>Opens or reads an already initialized index generation.</summary>
    Read,

    /// <summary>Builds and publishes a new complete generation.</summary>
    Refresh,

    /// <summary>Explicitly removes a nonactive persisted generation.</summary>
    Retire,

    /// <summary>Ends active publication and removes index-owned persisted data.</summary>
    Drop,
}
