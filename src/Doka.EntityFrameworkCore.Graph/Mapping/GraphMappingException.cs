namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports a graph model qualification failure before graph data is accessed.</summary>
[PublicAPI]
public sealed class GraphMappingException : GraphException
{
    /// <summary>Creates an otherwise unclassified graph model error.</summary>
    /// <param name="message">The violated mapping contract.</param>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is null.</exception>
    public GraphMappingException(
        string message
    ) : this(GraphMappingFailureReason.InvalidModel, message) { }

    /// <summary>Creates a classified graph model error.</summary>
    /// <param name="reason">The failed mapping invariant.</param>
    /// <param name="message">The violated mapping contract.</param>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="reason" /> is unknown.</exception>
    /// <exception cref="ArgumentNullException"><paramref name="message" /> is null.</exception>
    public GraphMappingException(
        GraphMappingFailureReason reason,
        string message
    ) : base(GraphErrorCode.ConfigurationInvalid, message)
    {
        if (!Enum.IsDefined(reason))
        {
            throw new ArgumentOutOfRangeException(nameof(reason));
        }

        Reason = reason;
    }

    /// <summary>Gets the failed mapping invariant.</summary>
    public GraphMappingFailureReason Reason { get; }

    /// <summary>Gets the stable diagnostic code for this failure category.</summary>
    public string DiagnosticCode => Reason switch
    {
        GraphMappingFailureReason.CanonicalKeyTypeMismatch => "GX-MODEL-CANON",
        GraphMappingFailureReason.PrivateProofConflict => "GX-PRIVATE-CONFLICT",
        GraphMappingFailureReason.PrivateProofIncomplete => "GX-PRIVATE-INCOMPLETE",
        GraphMappingFailureReason.CompiledProfileUnsupported => "GX-COMPILED-PROFILE",
        GraphMappingFailureReason.InvalidManifest => "GX-MANIFEST",
        GraphMappingFailureReason.ModelChangedAfterQualification => "GX-MODEL-CHANGED",
        _ => "GX-MODEL-"
            + Reason
                .ToString()
                .ToUpperInvariant(),
    };
}
