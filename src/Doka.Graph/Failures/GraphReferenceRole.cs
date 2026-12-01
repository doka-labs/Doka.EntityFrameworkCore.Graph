namespace Doka.Graph;

/// <summary>Identifies the graph role of a missing required operand.</summary>
[PublicAPI]
public enum GraphReferenceRole
{
    /// <summary>The required graph instance is missing.</summary>
    Graph,

    /// <summary>The required node is absent from the qualified graph population.</summary>
    Node,

    /// <summary>The required edge is absent from the qualified graph population.</summary>
    Edge,
}
