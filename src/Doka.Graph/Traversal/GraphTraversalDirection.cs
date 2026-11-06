namespace Doka.Graph;

/// <summary>Selects the orientation used when expanding a structural graph.</summary>
internal enum GraphTraversalDirection
{
    /// <summary>Follows directed edges from source to target and either orientation of undirected edges.</summary>
    Forward,

    /// <summary>Follows directed edges from target to source and either orientation of undirected edges.</summary>
    Reverse,
}
