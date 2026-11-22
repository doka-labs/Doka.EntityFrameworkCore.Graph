namespace Doka.Graph;

/// <summary>Classifies graph-owned failures independently from ordinary query and mutation outcomes.</summary>
[PublicAPI]
public enum GraphErrorCode
{
    /// <summary>The graph definition or its host mapping is inconsistent.</summary>
    ConfigurationInvalid,

    /// <summary>A required operand does not exist in its qualified graph scope.</summary>
    RequiredReferenceMissing,

    /// <summary>The requested operation and options have no qualified execution path.</summary>
    OperationUnsupported,

    /// <summary>A required runtime host, schema or initialized-proof prerequisite is missing.</summary>
    ExecutionPrerequisiteMissing,

    /// <summary>An exact query could not complete within an effective search budget.</summary>
    BudgetExceeded,

    /// <summary>A scope-bound source or operation value is used after its declared lifetime.</summary>
    LifetimeExpired,

    /// <summary>A page position has an invalid format, value, version or query binding.</summary>
    InvalidPosition,

    /// <summary>An imported version proof has an invalid format, value, role or declared binding.</summary>
    InvalidVersionProof,

    /// <summary>Supplied graph data violates its declared value or semantic contract.</summary>
    InvalidData,

    /// <summary>A mathematically established result cannot be represented by its declared output type.</summary>
    ResultNotRepresentable,

    /// <summary>A graph mutation was rejected for its separately reported machine-readable reason.</summary>
    MutationRejected,
}
