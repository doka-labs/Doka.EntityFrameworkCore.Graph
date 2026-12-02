namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies physical model facts without owning graph meaning or data access.</summary>
internal interface IGraphProviderModelPolicy
{
    /// <summary>Gets the EF provider identity whose physical mapping rules this policy qualifies.</summary>
    string ProviderName { get; }

    /// <summary>Registers graph finalization at the provider's required convention boundary.</summary>
    /// <param name="conventions">The Host's convention set being extended.</param>
    /// <param name="convention">The graph convention whose ordering must retain provider metadata authority.</param>
    void AddFinalizingConvention(
        ConventionSet conventions,
        IModelFinalizingConvention convention
    );

    /// <summary>
    /// Requires the bound graph's physical roles and scalar domains to satisfy this provider's rules.
    /// </summary>
    /// <param name="definition">
    /// The bound definition; qualification does not acquire row or transaction authority.
    /// </param>
    void Qualify(
        GraphBoundDefinition definition
    );

    /// <summary>Qualifies creation of an optional full-value ordered index under the model profile.</summary>
    /// <remarks>Returning false never weakens a mandatory identity or changes native sorting.</remarks>
    bool CanCreateOptionalIndex(
        IReadOnlyList<IConventionProperty> properties
    );

    /// <summary>Captures provider-specific finalized model facts used by mapping and execution qualification.</summary>
    /// <param name="definition">The bound graph whose actual Host mapping supplies the facts.</param>
    /// <returns>The provider facts; this is metadata capture rather than a database observation.</returns>
    GraphProviderModelFacts Capture(
        GraphBoundDefinition definition
    );

    /// <summary>Describes native check requirements for the configured private adjacency representation.</summary>
    /// <param name="adjacency">The bound adjacency layout to qualify.</param>
    /// <returns>The constraints required by that layout without changing graph semantics.</returns>
    IReadOnlyList<GraphAdjacencyCheckRequirement> AdjacencyChecks(
        GraphBoundAdjacency adjacency
    );

    /// <summary>Captures the physical scalar domain of an existing mapped address property.</summary>
    /// <param name="property">The finalized property whose mapping and conversion remain authoritative.</param>
    /// <returns>The qualified native value facts for that mapped coordinate.</returns>
    GraphNativeValueFacts CaptureFixedAddress(
        IConventionProperty property
    );

    /// <summary>Captures the provider representation and comparison facts of a declared constant.</summary>
    /// <param name="literal">The typed literal whose declared meaning must be preserved.</param>
    /// <returns>The qualified native facts without treating a CLR comparison as native equality.</returns>
    GraphNativeValueFacts CaptureLiteral(
        GraphConstantValue literal
    );

    /// <summary>Identifies server identity from the provider's finalized generation strategy.</summary>
    bool IsServerIdentity(
        IConventionProperty property
    );

    /// <summary>Renders a value as a native SQL literal of the given column mapping.</summary>
    /// <param name="mapping">The selected mapping of the column the literal is compared with.</param>
    /// <param name="value">The declared value.</param>
    /// <returns>A literal that the server reads as the declared value.</returns>
    string SqlLiteral(
        RelationalTypeMapping mapping,
        object? value
    );

    /// <summary>Identifies a server identity that refuses a supplied value in an ordinary insert.</summary>
    /// <remarks>Graph never switches the server into accepting such values; it rejects the insert instead.</remarks>
    bool RejectsSuppliedIdentity(
        IConventionProperty property
    );

    /// <summary>Captures a lossless native coordinate representation for a qualified address family.</summary>
    /// <remarks>Preserves native equality and every member's capacity; this is metadata, not row protection.</remarks>
    GraphNativeValueFacts CaptureAddressFamily(
        IReadOnlyList<GraphBoundKeyComponent> members
    );

    /// <summary>Builds a provider-qualified check for a physical component bound to a declared literal.</summary>
    /// <param name="entity">The entity supplying the physical store mapping.</param>
    /// <param name="property">The component column to constrain.</param>
    /// <param name="literal">The declared value interpreted through its qualified native representation.</param>
    /// <returns>The check SQL using the provider's identifier and literal rules.</returns>
    string ComponentLiteralCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphConstantValue literal
    );

    /// <summary>Builds the applicable native owner-kind check for the selected graph kind.</summary>
    /// <param name="entity">The entity supplying the owner's physical mapping.</param>
    /// <param name="property">The mapped owner-kind column.</param>
    /// <param name="kind">The declared graph kind.</param>
    /// <returns>The provider check, or null when this mapping requires no additional check.</returns>
    string? OwnerKindCheckSql(
        IConventionEntityType entity,
        IConventionProperty property,
        GraphKind kind
    );

    /// <summary>Checks whether owner and principal columns share the required native kind representation.</summary>
    /// <param name="owner">The private owner column.</param>
    /// <param name="principal">The principal's mapped kind column.</param>
    /// <param name="directed">The configured directed-kind value.</param>
    /// <param name="undirected">The configured undirected-kind value.</param>
    /// <returns>Whether their physical domains and configured representations agree.</returns>
    bool OwnerKindColumnsMatch(
        IConventionProperty owner,
        IConventionProperty principal,
        GraphConstantValue directed,
        GraphConstantValue undirected
    );

    /// <summary>Checks whether the native server accepts a foreign key between two mapped columns.</summary>
    /// <param name="dependent">The referencing column.</param>
    /// <param name="principal">The referenced column.</param>
    /// <returns>Whether a native foreign key between their actual store domains can be satisfied.</returns>
    bool ForeignKeyColumnsMatch(
        IConventionProperty dependent,
        IConventionProperty principal
    );

    /// <summary>Identifies the provider-qualified mapping shape used to distinguish compatible layouts.</summary>
    /// <param name="descriptor">The finalized descriptor whose native shape contributes to the identity.</param>
    /// <returns>The deterministic provider fingerprint; it does not prove current database state.</returns>
    string Fingerprint(
        GraphModelDescriptor descriptor
    );
}
