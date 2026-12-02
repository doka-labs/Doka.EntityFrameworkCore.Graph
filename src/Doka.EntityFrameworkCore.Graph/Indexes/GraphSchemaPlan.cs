namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Contains transient convention metadata and the distinct obligations to reconcile.</summary>
internal sealed record GraphSchemaPlan(
    GraphBoundDefinition Definition,
    GraphProviderModelFacts ProviderFacts,
    IReadOnlyList<GraphIndexRequirement> Indexes,
    IReadOnlyList<GraphPrincipalKeyRequirement> Keys,
    IReadOnlyList<GraphForeignKeyRequirement> ForeignKeys,
    IReadOnlyList<GraphPrivateProofRequirement> PrivateProofs,
    IReadOnlyList<GraphOwnerKindCheckRequirement> KindChecks,
    IReadOnlyList<GraphSchemaIntegrityObligation> IntegrityObligations,
    IGraphProviderModelPolicy Policy,
    IReadOnlyList<GraphAdjacencyCheckRequirement>? AdjacencyChecks = null
);
