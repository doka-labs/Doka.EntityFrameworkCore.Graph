namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies physical model facts without owning graph meaning or data access.</summary>
internal interface IGraphProviderModelPolicy
{
    string ProviderName { get; }

    void AddFinalizingConvention(
        ConventionSet conventions,
        IModelFinalizingConvention convention
    );

    void Qualify(
        GraphBoundDefinition definition
    );

    /// <summary>Qualifies creation of an optional full-value ordered index under the model profile.</summary>
    /// <remarks>Returning false never weakens a mandatory identity or changes native sorting.</remarks>
    bool CanCreateOptionalIndex(
        IReadOnlyList<IConventionProperty> properties
    );

    GraphProviderModelFacts Capture(
        GraphBoundDefinition definition
    );

    IReadOnlyList<GraphAdjacencyCheckRequirement> AdjacencyChecks(
        GraphBoundAdjacency adjacency
    );

    GraphNativeValueFacts CaptureFixedAddress(
        IConventionProperty property
    );

    GraphNativeValueFacts CaptureLiteral(
        GraphConstantValue literal
    );

    /// <summary>Identifies server identity from the provider's finalized generation strategy.</summary>
    bool IsServerIdentity(
        IConventionProperty property
    );

    /// <summary>Captures a lossless native coordinate representation for a qualified address family.</summary>
    /// <remarks>Preserves native equality and every member's capacity; this is metadata, not row protection.</remarks>
    GraphNativeValueFacts CaptureAddressFamily(
        IReadOnlyList<GraphBoundKeyComponent> members
    );

    string ComponentLiteralCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphConstantValue literal
    );

    string? OwnerKindCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphKind kind
    );

    bool OwnerKindColumnsMatch(
        IConventionProperty owner,
        IConventionProperty principal,
        GraphConstantValue directed,
        GraphConstantValue undirected
    );

    string Fingerprint(
        GraphModelDescriptor descriptor
    );
}
