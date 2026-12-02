namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names the complete stored online ownership tuple and its publication coordinates.</summary>
internal enum GraphAdjacencyOnlineCoordinate
{
    /// <summary>Opaque binary ownership token.</summary>
    Token,

    /// <summary>Replacement generation owned by the online operation.</summary>
    Generation,

    /// <summary>Complete active generation preceding the replacement.</summary>
    PreviousGeneration,

    /// <summary>Durably committed online stage.</summary>
    Phase,

    /// <summary>Nonzero commit receipt revision.</summary>
    Revision,

    /// <summary>Currently published generation, independent of online ownership.</summary>
    ActiveGeneration,

    /// <summary>Currently allocated unfinished generation.</summary>
    TargetGeneration,
}
