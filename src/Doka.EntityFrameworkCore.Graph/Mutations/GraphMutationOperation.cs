namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects a delivered writer operation for metadata-only support inspection.</summary>
[PublicAPI]
public enum GraphMutationOperation
{
    /// <summary>Inspects idempotent single-edge addition with the current mapping and typed claims.</summary>
    EnsureEdge,

    /// <summary>Inspects explicit node participation with the current mapping.</summary>
    EnsureNode,

    /// <summary>Inspects explicit independent creation with mapped native identity generation.</summary>
    CreateEdge,

    /// <summary>Inspects explicit atomic callbacks under one shared Host rollback boundary.</summary>
    AtomicGroup,
}
