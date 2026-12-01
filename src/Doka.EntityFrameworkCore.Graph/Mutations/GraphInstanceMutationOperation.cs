namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects an explicit instance lifecycle operation for metadata inspection.</summary>
[PublicAPI]
public enum GraphInstanceMutationOperation
{
    /// <summary>Reads declared version and incarnation proof without ending or clearing the instance.</summary>
    ReadVersion,

    /// <summary>Removes logical edges while preserving nodes and the instance.</summary>
    ClearEdges,

    /// <summary>Ends a graph-owned instance and its declared graph consequences.</summary>
    End,

    /// <summary>Coordinates the actual Host lifecycle callback and verifies instance end.</summary>
    EndUsingHost,
}
