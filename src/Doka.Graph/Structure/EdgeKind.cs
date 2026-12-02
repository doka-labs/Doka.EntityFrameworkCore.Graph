namespace Doka.Graph;

/// <summary>Identifies the structural direction of an edge independently of its application data.</summary>
[PublicAPI]
public enum EdgeKind
{
    /// <summary>Connects its source to its target in the stored direction.</summary>
    Directed,

    /// <summary>Connects its endpoints in both traversal directions as one edge.</summary>
    Undirected,
}
