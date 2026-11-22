namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the model invariant that prevented graph binding.</summary>
[PublicAPI]
public enum GraphMappingFailureReason
{
    /// <summary>The declaration does not form a complete supported graph model.</summary>
    InvalidModel,

    /// <summary>The requested access has no declaration in this actual EF model.</summary>
    MissingMapping,

    /// <summary>A role's canonical type differs from the access or another source.</summary>
    CanonicalKeyTypeMismatch,

    /// <summary>A selected name or expression does not identify an existing mapped property.</summary>
    UnmappedProperty,

    /// <summary>A navigation does not supply the complete selected endpoint identity.</summary>
    EndpointIdentityMismatch,

    /// <summary>Private and host proof roles claim the same proof component.</summary>
    PrivateProofConflict,

    /// <summary>Private proof storage omits its table or every proof component.</summary>
    PrivateProofIncomplete,

    /// <summary>A data assignment attempts to overwrite a graph-controlled role.</summary>
    ProtectedWrite,

    /// <summary>A writable graph-owned row has no source for a required destination.</summary>
    RequiredValueMissing,

    /// <summary>A native facet has not been qualified for the requested model obligation.</summary>
    NativeFacetUnsupported,

    /// <summary>An existing store object conflicts with a required graph schema object.</summary>
    SchemaConflict,

    /// <summary>A callback or expression cannot be reconstructed by the declared compiled profile.</summary>
    CompiledProfileUnsupported,

    /// <summary>The primitive manifest is malformed or uses an unknown format.</summary>
    InvalidManifest,

    /// <summary>A later convention changed metadata after graph qualification.</summary>
    ModelChangedAfterQualification,

    /// <summary>A declaration captures a context or another operation-owned service.</summary>
    ContextCapture,
}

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
