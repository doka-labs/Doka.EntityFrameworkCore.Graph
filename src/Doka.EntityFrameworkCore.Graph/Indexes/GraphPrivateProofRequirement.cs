namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes explicitly selected proof storage without initializing its contents.</summary>
internal sealed record GraphPrivateProofRequirement(
    GraphBoundSource? Source,
    GraphPrivateProofDescriptor Storage,
    IReadOnlyList<IConventionProperty> GraphProperties,
    IReadOnlyList<IConventionProperty> OwnerProperties,
    IReadOnlyList<GraphBoundKeyComponent>? GraphComponents = null,
    IReadOnlyList<GraphBoundKeyComponent>? OwnerComponents = null,
    IReadOnlyList<GraphBoundKey>? InstanceGraphFamily = null
);
