namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes node identity, optional host projections, ordering, validity, and transfer roles.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public partial class NodeBuilder<TEntity>
    : GraphSourceBuilder<NodeBuilder<TEntity>, TEntity>
    where TEntity : class
{
    internal NodeBuilder(
        GraphSourceDeclaration source
    ) : base(source)
    {
        Declaration = source.Node ??= new GraphNodeDeclaration();
    }

    private GraphNodeDeclaration Declaration { get; }

    private void AddProjection(
        Type type,
        LambdaExpression expression,
        LambdaExpression? appliesTo,
        bool optional
    )
    {
        ArgumentNullException.ThrowIfNull(expression);
        var existing = Declaration.Projections.Find(item => item.EntityType == type
            && GraphDeclarationMerge.Equivalent(item.AppliesTo, appliesTo));

        if (existing is not null)
        {
            if (existing.IsOptional != optional
                || !GraphDeclarationMerge.Equivalent(existing.Expression, expression))
            {
                throw new InvalidOperationException("A host entity projection is already configured differently.");
            }

            return;
        }

        Declaration.Projections.Add(new GraphEntityProjectionDeclaration(type, expression, appliesTo, optional));
    }

    /// <summary>Assigns the node key within a graph instance from a mapped value or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> HasNodeKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.Key = GraphDeclarationMerge.Select(
            Declaration.Key,
            GraphPropertySelection.Create(property),
            "NodeKey");

        return this;
    }

    /// <summary>Assigns the node key within a graph instance from a mapped value or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="existingProperty">
    /// The name of an already mapped EF property, including explicit shadow or field-backed properties.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> HasNodeKey<TKey>(
        string existingProperty
    )
    {
        Declaration.Key = GraphDeclarationMerge.Select(
            Declaration.Key,
            GraphPropertySelection.Create<TEntity, TKey>(existingProperty),
            "NodeKey");

        return this;
    }

    /// <summary>Assigns the node key within a graph instance from a mapped value or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> HasNodeKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.Key = GraphDeclarationMerge.Select(
            Declaration.Key,
            GraphComponentSelection.Create(shape, parts),
            "NodeKey");

        return this;
    }

    /// <summary>Assigns a required host entity projection, optionally restricted to matching node kinds.</summary>
    /// <typeparam name="TProjection">The explicit projection type selected by this declaration.</typeparam>
    /// <param name="entity">
    /// The mapped host entity projection or EF metadata entity inspected by this declaration.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> HasEntity<TProjection>(
        Expression<Func<TEntity, TProjection>> entity
    )
        where TProjection : class
    {
        AddProjection(typeof(TProjection), entity, null, false);

        return this;
    }

    /// <summary>Assigns a required host entity projection, optionally restricted to matching node kinds.</summary>
    /// <typeparam name="TProjection">The explicit projection type selected by this declaration.</typeparam>
    /// <param name="entity">
    /// The mapped host entity projection or EF metadata entity inspected by this declaration.
    /// </param>
    /// <param name="appliesTo">
    /// The explicit node-kind applicability predicate for the selected host entity projection.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> HasEntity<TProjection>(
        Expression<Func<TEntity, TProjection>> entity,
        Expression<Func<TEntity, bool>> appliesTo
    )
        where TProjection : class
    {
        AddProjection(typeof(TProjection), entity, appliesTo, false);

        return this;
    }

    /// <summary>
    /// Assigns an explicitly optional host entity projection without changing structural node existence.
    /// </summary>
    /// <typeparam name="TProjection">The explicit projection type selected by this declaration.</typeparam>
    /// <param name="entity">
    /// The mapped host entity projection or EF metadata entity inspected by this declaration.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> HasOptionalEntity<TProjection>(
        Expression<Func<TEntity, TProjection?>> entity
    )
        where TProjection : class
    {
        AddProjection(typeof(TProjection), entity, null, true);

        return this;
    }

    /// <summary>
    /// Assigns an explicitly optional host entity projection without changing structural node existence.
    /// </summary>
    /// <typeparam name="TProjection">The explicit projection type selected by this declaration.</typeparam>
    /// <param name="entity">
    /// The mapped host entity projection or EF metadata entity inspected by this declaration.
    /// </param>
    /// <param name="appliesTo">
    /// The explicit node-kind applicability predicate for the selected host entity projection.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> HasOptionalEntity<TProjection>(
        Expression<Func<TEntity, TProjection?>> entity,
        Expression<Func<TEntity, bool>> appliesTo
    )
        where TProjection : class
    {
        AddProjection(typeof(TProjection), entity, appliesTo, true);

        return this;
    }

    /// <summary>
    /// Describes a default node order with necessary uniqueness components completed by the mapping contract.
    /// </summary>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> DefaultOrder(
        Action<GraphOrderBuilder<TEntity>> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);
        configure(new GraphOrderBuilder<TEntity>(Declaration.Order));

        return this;
    }

    /// <summary>Describes node temporal availability separately from structural existence.</summary>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> Validity(
        Action<GraphValidityBuilder<TEntity>> configure
    )
    {
        ArgumentNullException.ThrowIfNull(configure);
        var validity = Declaration.Validity?.Clone() ?? new GraphValidityDeclaration();
        configure(new GraphValidityBuilder<TEntity>(validity));
        Declaration.Validity = validity;

        return this;
    }

    /// <summary>Assigns minimum transfer time and an optional per-node maximum wait for temporal journeys.</summary>
    /// <param name="minimum">The mapped nonnegative minimum transfer duration at a node.</param>
    /// <param name="maximum">The mapped optional per-node maximum wait.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public NodeBuilder<TEntity> TransferRules(
        Expression<Func<TEntity, TimeSpan>> minimum,
        Expression<Func<TEntity, TimeSpan?>> maximum
    )
    {
        Declaration.MinimumTransfer = GraphDeclarationMerge.Select(
            Declaration.MinimumTransfer,
            minimum,
            "MinimumTransfer");

        Declaration.MaximumWait = GraphDeclarationMerge.Select(Declaration.MaximumWait, maximum, "MaximumWait");

        return this;
    }
}

/// <summary>Retains node identity, entity projection, ordering and temporal role declarations.</summary>
internal sealed class GraphNodeDeclaration
{
    internal GraphSelection? Key { get; set; }
    internal List<GraphEntityProjectionDeclaration> Projections { get; private set; } = [];
    internal List<GraphOrderDeclaration> Order { get; private set; } = [];
    internal GraphValidityDeclaration? Validity { get; set; }
    internal LambdaExpression? MinimumTransfer { get; set; }
    internal LambdaExpression? MaximumWait { get; set; }
    internal List<GraphNodeIndexDeclaration>? Indexes { get; set; }

    internal GraphNodeDeclaration Clone()
    {
        var copy = (GraphNodeDeclaration)MemberwiseClone();
        copy.Projections = [.. Projections];
        copy.Order = [.. Order];
        copy.Validity = Validity?.Clone();
        copy.Indexes = Indexes?.ConvertAll(index => index.Clone());

        return copy;
    }
}

/// <summary>Keeps host entity projection and participation applicability independent.</summary>
internal sealed record GraphEntityProjectionDeclaration(
    Type EntityType,
    LambdaExpression Expression,
    LambdaExpression? AppliesTo,
    bool IsOptional
);
