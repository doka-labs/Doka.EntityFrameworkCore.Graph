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

/// <summary>Distinguishes a missing required reference from an existing but unreachable target.</summary>
[PublicAPI]
public sealed class GraphReferenceException : GraphException
{
    /// <summary>Creates a missing-reference failure for the required graph role.</summary>
    /// <param name="role">The role of the missing operand.</param>
    /// <param name="message">The explanation without any requirement to include key values.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="role" /> is unknown.</exception>
    public GraphReferenceException(
        GraphReferenceRole role,
        string message
    ) : base(GraphErrorCode.RequiredReferenceMissing, message)
    {
        if (role is not (GraphReferenceRole.Graph or GraphReferenceRole.Node or GraphReferenceRole.Edge))
        {
            throw new ArgumentOutOfRangeException(nameof(role));
        }

        Role = role;
    }

    /// <summary>Gets the role whose required reference was missing.</summary>
    public GraphReferenceRole Role { get; }
}
