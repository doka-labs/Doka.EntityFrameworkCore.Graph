namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the exact or exploratory set terminal being qualified.</summary>
[PublicAPI]
public enum SetQueryOperation
{
    /// <summary>Complete list materialization.</summary>
    List,

    /// <summary>Streaming under one owned read lifetime.</summary>
    Stream,

    /// <summary>Exact existence.</summary>
    Any,

    /// <summary>Explicit exact counting.</summary>
    Count,

    /// <summary>Exact offset or seek paging.</summary>
    Page,

    /// <summary>Explicit exploration with qualified partial output.</summary>
    Explore,

    /// <summary>Exploratory paging.</summary>
    ExplorePage,
}
