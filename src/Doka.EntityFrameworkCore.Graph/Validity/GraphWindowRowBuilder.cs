namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Describes interval rows associated with a node, edge, or recurrence rule in the same graph instance.
/// </summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public class GraphWindowRowBuilder<TEntity>
    : GraphSourceBuilder<GraphWindowRowBuilder<TEntity>, TEntity>
    where TEntity : class
{
    internal GraphWindowRowBuilder(
        GraphSourceDeclaration source
    ) : base(source)
    {
        Declaration = source.Window ??= new GraphWindowDeclaration();
    }

    private GraphWindowDeclaration Declaration { get; }

    /// <summary>Explicitly selects graph-owned interval rows for their mutation lifecycle.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> GraphOwnedRows()
    {
        Source.GraphOwned = true;

        return this;
    }

    /// <summary>Assigns the owning node key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> HasNodeKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.NodeKey = GraphDeclarationMerge.Select(
            Declaration.NodeKey,
            GraphPropertySelection.Create(property),
            "Window.NodeKey");

        return this;
    }

    /// <summary>Assigns the owning node key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> HasNodeKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.NodeKey = GraphDeclarationMerge.Select(
            Declaration.NodeKey,
            GraphComponentSelection.Create(shape, parts),
            "Window.NodeKey");

        return this;
    }

    /// <summary>Assigns the owning edge key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> HasEdgeKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.EdgeKey = GraphDeclarationMerge.Select(
            Declaration.EdgeKey,
            GraphPropertySelection.Create(property),
            "Window.EdgeKey");

        return this;
    }

    /// <summary>Assigns the owning edge key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> HasEdgeKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.EdgeKey = GraphDeclarationMerge.Select(
            Declaration.EdgeKey,
            GraphComponentSelection.Create(shape, parts),
            "Window.EdgeKey");

        return this;
    }

    /// <summary>Assigns the recurrence rule key for exception interval rows.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> HasRuleKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.RuleKey = GraphDeclarationMerge.Select(
            Declaration.RuleKey,
            GraphPropertySelection.Create(property),
            "Window.RuleKey");

        return this;
    }

    /// <summary>Assigns the recurrence rule key for exception interval rows.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> HasRuleKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.RuleKey = GraphDeclarationMerge.Select(
            Declaration.RuleKey,
            GraphComponentSelection.Create(shape, parts),
            "Window.RuleKey");

        return this;
    }

    /// <summary>Assigns the row's half-open interval with null endpoints representing unbounded sides.</summary>
    /// <param name="start">
    /// The existing mapped inclusive-start expression or required start-node key accepted by this declaration.
    /// </param>
    /// <param name="end">
    /// The existing mapped exclusive-end expression; a null value represents an unbounded upper side.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphWindowRowBuilder<TEntity> HasWindow(
        Expression<Func<TEntity, DateTime?>> start,
        Expression<Func<TEntity, DateTime?>> end
    )
    {
        Declaration.Start = GraphDeclarationMerge.Select(
            Declaration.Start,
            GraphPropertySelection.Create(start),
            "Window.Start");

        Declaration.End = GraphDeclarationMerge.Select(
            Declaration.End,
            GraphPropertySelection.Create(end),
            "Window.End");

        return this;
    }
}

/// <summary>Retains explicit owner and range roles for one active window or exception row source.</summary>
internal sealed class GraphWindowDeclaration
{
    internal GraphSelection? NodeKey { get; set; }
    internal GraphSelection? EdgeKey { get; set; }
    internal GraphSelection? RuleKey { get; set; }
    internal GraphPropertySelection? Start { get; set; }
    internal GraphPropertySelection? End { get; set; }
    internal GraphWindowDeclaration Clone() => (GraphWindowDeclaration)MemberwiseClone();
}
