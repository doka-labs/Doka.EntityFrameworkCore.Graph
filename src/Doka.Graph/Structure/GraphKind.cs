namespace Doka.Graph;

/// <summary>Defines which structural edge kinds a graph definition accepts.</summary>
[PublicAPI]
public enum GraphKind
{
    /// <summary>Accepts directed edges; reverse traversal does not create a reverse edge.</summary>
    Directed,

    /// <summary>Accepts undirected edges whose endpoints have no structural order.</summary>
    Undirected,

    /// <summary>Accepts independent directed and undirected edges between the same endpoints.</summary>
    Mixed,
}
