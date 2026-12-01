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
