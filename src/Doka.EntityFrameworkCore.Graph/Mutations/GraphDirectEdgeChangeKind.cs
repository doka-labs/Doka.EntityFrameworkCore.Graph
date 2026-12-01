namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Classifies a verified direct edge change.</summary>
[PublicAPI]
public enum GraphDirectEdgeChangeKind
{
    /// <summary>A logical edge was added.</summary>
    Added,

    /// <summary>A logical edge was removed.</summary>
    Removed,

    /// <summary>Mapped edge data changed.</summary>
    DataChanged,

    /// <summary>Mapped edge availability changed.</summary>
    AvailabilityChanged,

    /// <summary>Mapped edge duration changed.</summary>
    DurationChanged,

    /// <summary>Mapped edge cost changed.</summary>
    CostChanged,
}
