namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Describes endpoints, edge identity, direction kind, and explicitly selected data, cost, and time roles.
/// </summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
public class EdgeBuilder<TEntity>
    : GraphSourceBuilder<EdgeBuilder<TEntity>, TEntity>
    where TEntity : class
{
    internal EdgeBuilder(
        GraphSourceDeclaration source
    ) : base(source)
    {
        Declaration = source.Edge ??= new GraphEdgeDeclaration();
    }

    private GraphEdgeDeclaration Declaration { get; }

    private void ConfigureCost<TCost>(
        string name,
        bool signed,
        Action<GraphCostBuilder<TEntity, TCost>> configure
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(configure);
        var existing = Declaration.Costs.Find(item => StringComparer.Ordinal.Equals(item.Name, name));

        if (existing is not null
            && (existing.CostType != typeof(TCost) || existing.IsSigned != signed))
        {
            throw new InvalidOperationException("A cost role name cannot select a different type or sign contract.");
        }

        var cost = existing is GraphCostDeclaration<TCost> typed
            ? (GraphCostDeclaration<TCost>)typed.Clone()
            : new GraphCostDeclaration<TCost>(name, signed);

        configure(new GraphCostBuilder<TEntity, TCost>(cost));

        if (existing is not null)
        {
            Declaration.Costs.Remove(existing);
        }

        Declaration.Costs.Add(cost);
    }

    /// <summary>Assigns the source endpoint key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasSource<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.Source = GraphDeclarationMerge.Select(
            Declaration.Source,
            GraphPropertySelection.Create(property),
            "Edge.Source");

        return this;
    }

    /// <summary>Assigns the source endpoint key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="existingProperty">
    /// The name of an already mapped EF property, including explicit shadow or field-backed properties.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasSource<TKey>(
        string existingProperty
    )
    {
        Declaration.Source = GraphDeclarationMerge.Select(
            Declaration.Source,
            GraphPropertySelection.Create<TEntity, TKey>(existingProperty),
            "Edge.Source");

        return this;
    }

    /// <summary>Assigns the source endpoint key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasSource<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.Source = GraphDeclarationMerge.Select(
            Declaration.Source,
            GraphComponentSelection.Create(shape, parts),
            "Edge.Source");

        return this;
    }

    /// <summary>Assigns the target endpoint key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasTarget<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.Target = GraphDeclarationMerge.Select(
            Declaration.Target,
            GraphPropertySelection.Create(property),
            "Edge.Target");

        return this;
    }

    /// <summary>Assigns the target endpoint key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="existingProperty">
    /// The name of an already mapped EF property, including explicit shadow or field-backed properties.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasTarget<TKey>(
        string existingProperty
    )
    {
        Declaration.Target = GraphDeclarationMerge.Select(
            Declaration.Target,
            GraphPropertySelection.Create<TEntity, TKey>(existingProperty),
            "Edge.Target");

        return this;
    }

    /// <summary>Assigns the target endpoint key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasTarget<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.Target = GraphDeclarationMerge.Select(
            Declaration.Target,
            GraphComponentSelection.Create(shape, parts),
            "Edge.Target");

        return this;
    }

    /// <summary>Assigns an independent mapped edge identity for explicit multigraph relationships.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasEdgeKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.Key = GraphDeclarationMerge.Select(
            Declaration.Key,
            GraphPropertySelection.Create(property),
            "Edge.Key");

        return this;
    }

    /// <summary>Assigns an independent mapped edge identity for explicit multigraph relationships.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="existingProperty">
    /// The name of an already mapped EF property, including explicit shadow or field-backed properties.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasEdgeKey<TKey>(
        string existingProperty
    )
    {
        Declaration.Key = GraphDeclarationMerge.Select(
            Declaration.Key,
            GraphPropertySelection.Create<TEntity, TKey>(existingProperty),
            "Edge.Key");

        return this;
    }

    /// <summary>Assigns an independent mapped edge identity for explicit multigraph relationships.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasEdgeKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.Key = GraphDeclarationMerge.Select(
            Declaration.Key,
            GraphComponentSelection.Create(shape, parts),
            "Edge.Key");

        return this;
    }

    /// <summary>Assigns the source through an existing mapped EF node reference.</summary>
    /// <typeparam name="TNode">The existing EF-mapped node row reached by an endpoint navigation.</typeparam>
    /// <param name="navigation">The existing EF navigation to the mapped node supplying the edge endpoint.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasSourceReference<TNode>(
        Expression<Func<TEntity, TNode>> navigation
    )
        where TNode : class
    {
        Declaration.Source = GraphDeclarationMerge.Select(
            Declaration.Source,
            GraphNavigationEndpointSelection.Create(navigation),
            "Edge.Source");

        return this;
    }

    /// <summary>Assigns the target through an existing mapped EF node reference.</summary>
    /// <typeparam name="TNode">The existing EF-mapped node row reached by an endpoint navigation.</typeparam>
    /// <param name="navigation">The existing EF navigation to the mapped node supplying the edge endpoint.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasTargetReference<TNode>(
        Expression<Func<TEntity, TNode>> navigation
    )
        where TNode : class
    {
        Declaration.Target = GraphDeclarationMerge.Select(
            Declaration.Target,
            GraphNavigationEndpointSelection.Create(navigation),
            "Edge.Target");

        return this;
    }

    /// <summary>
    /// Assigns an existing mapped direction discriminator, optionally with explicit values representing directed and
    /// undirected edges.
    /// </summary>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasKind(
        Expression<Func<TEntity, EdgeKind>> property
    )
    {
        var declaration = new GraphEdgeKindDeclaration<TEntity, EdgeKind>(
            property,
            EdgeKind.Directed,
            EdgeKind.Undirected);

        if (Declaration.EdgeKind is { } existing
            && !existing.EquivalentTo(declaration))
        {
            throw new InvalidOperationException("An edge direction discriminator is already configured differently.");
        }

        Declaration.EdgeKind ??= declaration;

        return this;
    }

    /// <summary>
    /// Assigns an existing mapped direction discriminator, optionally with explicit values representing directed and
    /// undirected edges.
    /// </summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <param name="directed">The host value representing directed edges in an explicitly mapped discriminator.</param>
    /// <param name="undirected">
    /// The host value representing undirected edges in an explicitly mapped discriminator.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> HasKind<TValue>(
        Expression<Func<TEntity, TValue>> property,
        TValue directed,
        TValue undirected
    )
    {
        var declaration = new GraphEdgeKindDeclaration<TEntity, TValue>(property, directed, undirected);

        if (Declaration.EdgeKind is { } existing
            && !existing.EquivalentTo(declaration))
        {
            throw new InvalidOperationException("An edge direction discriminator is already configured differently.");
        }

        Declaration.EdgeKind ??= declaration;

        return this;
    }

    /// <summary>Describes edge availability without making unavailable edges structurally absent.</summary>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> Validity(
        Action<GraphValidityBuilder<TEntity>> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);
        var validity = Declaration.Validity?.Clone() ?? new GraphValidityDeclaration();
        configure(new GraphValidityBuilder<TEntity>(validity));
        Declaration.Validity = validity;

        return this;
    }

    /// <summary>Assigns a named exact cost role with explicitly nonnegative or signed semantics.</summary>
    /// <typeparam name="TCost">
    /// The selected exact long or decimal cost type, preserving its role's sign contract.
    /// </typeparam>
    /// <param name="mapping">
    /// The named typed data, exact cost, or duration role explicitly selected for this operation.
    /// </param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> Costs<TCost>(
        GraphCosts<TCost> mapping,
        Action<GraphCostBuilder<TEntity, TCost>> configure
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ConfigureCost(mapping.Name, false, configure);

        return this;
    }

    /// <summary>Assigns a named exact cost role with explicitly nonnegative or signed semantics.</summary>
    /// <typeparam name="TCost">
    /// The selected exact long or decimal cost type, preserving its role's sign contract.
    /// </typeparam>
    /// <param name="mapping">
    /// The named typed data, exact cost, or duration role explicitly selected for this operation.
    /// </param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> Costs<TCost>(
        GraphSignedCosts<TCost> mapping,
        Action<GraphCostBuilder<TEntity, TCost>> configure
    )
        where TCost : struct
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ConfigureCost(mapping.Name, true, configure);

        return this;
    }

    /// <summary>
    /// Assigns an explicitly selected duration role without affecting ordinary static graph operations.
    /// </summary>
    /// <param name="mapping">
    /// The named typed data, exact cost, or duration role explicitly selected for this operation.
    /// </param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> Durations(
        GraphDurations mapping,
        Action<GraphDurationBuilder<TEntity>> configure
    )
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(configure);
        var existing = Declaration.Durations.Find(item => StringComparer.Ordinal.Equals(item.Name, mapping.Name));
        var duration = existing?.Clone() ?? new GraphDurationDeclaration(mapping.Name);
        configure(new GraphDurationBuilder<TEntity>(duration));

        if (existing is not null)
        {
            Declaration.Durations.Remove(existing);
        }

        Declaration.Durations.Add(duration);

        return this;
    }

    /// <summary>Assigns each edge's departure-only or whole-traversal availability rule.</summary>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public EdgeBuilder<TEntity> JourneyAvailabilityRule(
        Expression<Func<TEntity, GraphEdgeAvailabilityRule>> property
    )
    {
        Declaration.AvailabilityRule = GraphDeclarationMerge.Select(
            Declaration.AvailabilityRule,
            GraphPropertySelection.Create(property),
            "JourneyAvailabilityRule");

        return this;
    }
}

/// <summary>Retains endpoint, identity, cost, time and journey roles for one existing edge source.</summary>
internal sealed class GraphEdgeDeclaration
{
    internal GraphSelection? Source { get; set; }
    internal GraphSelection? Target { get; set; }
    internal GraphSelection? Key { get; set; }
    internal GraphEdgeKindDeclaration? EdgeKind { get; set; }
    internal GraphPropertySelection? AvailabilityRule { get; set; }
    internal GraphValidityDeclaration? Validity { get; set; }
    internal List<GraphCostDeclaration> Costs { get; private set; } = [];
    internal List<GraphDurationDeclaration> Durations { get; private set; } = [];

    internal GraphEdgeDeclaration Clone()
    {
        var copy = (GraphEdgeDeclaration)MemberwiseClone();
        copy.Validity = Validity?.Clone();
        copy.Costs = Costs.ConvertAll(cost => cost.Clone());
        copy.Durations = Durations.ConvertAll(duration => duration.Clone());

        return copy;
    }
}

/// <summary>Retains a typed native discriminator and its explicit directed and undirected values.</summary>
internal abstract class GraphEdgeKindDeclaration
{
    protected GraphEdgeKindDeclaration(
        GraphPropertySelection selection,
        GraphConstantDeclaration directed,
        GraphConstantDeclaration undirected
    )
    {
        Selection = selection;
        Directed = directed;
        Undirected = undirected;
    }

    internal GraphPropertySelection Selection { get; }
    internal GraphConstantDeclaration Directed { get; }
    internal GraphConstantDeclaration Undirected { get; }

    internal bool EquivalentTo(
        GraphEdgeKindDeclaration other
    ) => Selection.EquivalentTo(other.Selection)
        && Equals(Directed, other.Directed)
        && Equals(Undirected, other.Undirected);
}

/// <summary>Checks discriminator value types when the mapping is declared.</summary>
internal sealed class GraphEdgeKindDeclaration<TEntity, TValue> : GraphEdgeKindDeclaration
{
    internal GraphEdgeKindDeclaration(
        Expression<Func<TEntity, TValue>> property,
        TValue directed,
        TValue undirected
    )
        : base(
            GraphPropertySelection.Create(property),
            new GraphConstantDeclaration<TValue>(directed),
            new GraphConstantDeclaration<TValue>(undirected)) { }
}
