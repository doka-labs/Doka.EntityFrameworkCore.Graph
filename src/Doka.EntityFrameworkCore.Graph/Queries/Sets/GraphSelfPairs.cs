namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects which source-equals-target pairs a connection query returns.</summary>
internal enum GraphSelfPairs
{
    /// <summary>Returns no self pairs.</summary>
    Excluded,

    /// <summary>Returns every admitted selected end as a pair with itself.</summary>
    All,

    /// <summary>Returns a self pair only when a path of at least one edge leads back to the node.</summary>
    Cyclic,
}
