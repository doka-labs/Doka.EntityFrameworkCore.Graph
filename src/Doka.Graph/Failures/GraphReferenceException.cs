namespace Doka.Graph;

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
