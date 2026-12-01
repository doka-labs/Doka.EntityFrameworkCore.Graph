namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the exact static path terminal whose complete support is inspected.</summary>
[PublicAPI]
public enum PathQueryOperation
{
    /// <summary>Inspect admissible path finding.</summary>
    Find,

    /// <summary>Inspect minimum-edge path finding.</summary>
    Shortest,

    /// <summary>Inspect explicitly exploratory admissible path finding.</summary>
    ExploreFind,

    /// <summary>Inspect explicitly exploratory minimum-edge path finding.</summary>
    ExploreShortest,
}
