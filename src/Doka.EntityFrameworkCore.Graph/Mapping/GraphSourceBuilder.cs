namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Describes shared graph scope, source predicates, proof roles, and typed data for a mapped row source.
/// </summary>
/// <typeparam name="TSelf">The concrete source builder type retained for fluent role composition.</typeparam>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>
/// A source has one declaration per role and mapped entity type. Repeating an equivalent assignment
/// is idempotent; conflicting roles throw. Source predicates combine with AND. Named properties are
/// resolved only after the host finishes mapping; this API never creates a property or entity.
/// </remarks>
[PublicAPI]
public abstract class GraphSourceBuilder<TSelf, TEntity>
    where TSelf : GraphSourceBuilder<TSelf, TEntity>
    where TEntity : class
{
    internal GraphSourceBuilder(
        GraphSourceDeclaration source
    )
    {
        Source = source;
    }

    internal GraphSourceDeclaration Source { get; }

    /// <summary>
    /// Assigns the graph-instance key role from an existing mapped value or explicit mapped components.
    /// </summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasGraphKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Source.GraphKey = GraphDeclarationMerge.Select(
            Source.GraphKey,
            GraphPropertySelection.Create(property),
            "GraphKey");

        return (TSelf)this;
    }

    /// <summary>
    /// Assigns the graph-instance key role from an existing mapped value or explicit mapped components.
    /// </summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="existingProperty">
    /// The name of an already mapped EF property, including explicit shadow or field-backed properties.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasGraphKey<TKey>(
        string existingProperty
    )
    {
        Source.GraphKey = GraphDeclarationMerge.Select(
            Source.GraphKey,
            GraphPropertySelection.Create<TEntity, TKey>(existingProperty),
            "GraphKey");

        return (TSelf)this;
    }

    /// <summary>
    /// Assigns the graph-instance key role from an existing mapped value or explicit mapped components.
    /// </summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasGraphKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Source.GraphKey = GraphDeclarationMerge.Select(
            Source.GraphKey,
            GraphComponentSelection.Create(shape, parts),
            "GraphKey");

        return (TSelf)this;
    }

    /// <summary>Assigns an existing mapped host version as an optimistic proof role.</summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasVersion<TValue>(
        Expression<Func<TEntity, TValue>> property
    )
    {
        Source.Version = GraphDeclarationMerge.Select(
            Source.Version,
            GraphPropertySelection.Create(property),
            "Version");

        return (TSelf)this;
    }

    /// <summary>Assigns an existing mapped host version as an optimistic proof role.</summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="existingProperty">
    /// The name of an already mapped EF property, including explicit shadow or field-backed properties.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasVersion<TValue>(
        string existingProperty
    )
    {
        Source.Version = GraphDeclarationMerge.Select(
            Source.Version,
            GraphPropertySelection.Create<TEntity, TValue>(existingProperty),
            "Version");

        return (TSelf)this;
    }

    /// <summary>
    /// Assigns an existing mapped lifetime identity to distinguish deletion and recreation from a stale proof.
    /// </summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasIncarnation<TValue>(
        Expression<Func<TEntity, TValue>> property
    )
    {
        Source.Incarnation = GraphDeclarationMerge.Select(
            Source.Incarnation,
            GraphPropertySelection.Create(property),
            "Incarnation");

        return (TSelf)this;
    }

    /// <summary>
    /// Assigns an existing mapped lifetime identity to distinguish deletion and recreation from a stale proof.
    /// </summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="existingProperty">
    /// The name of an already mapped EF property, including explicit shadow or field-backed properties.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasIncarnation<TValue>(
        string existingProperty
    )
    {
        Source.Incarnation = GraphDeclarationMerge.Select(
            Source.Incarnation,
            GraphPropertySelection.Create<TEntity, TValue>(existingProperty),
            "Incarnation");

        return (TSelf)this;
    }

    /// <summary>Restricts which mapped host rows participate in this graph source.</summary>
    /// <param name="predicate">
    /// The qualified expression for this query, traversal restriction, source, or effect selection.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf WhereSource(
        Expression<Func<TEntity, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);

        if (!Source.SourcePredicates.Exists(existing => GraphDeclarationMerge.Equivalent(existing, predicate)))
        {
            Source.SourcePredicates.Add(predicate);
        }

        return (TSelf)this;
    }

    /// <summary>
    /// Describes a named typed data rule over existing mapped fields, invoking only its callback here.
    /// </summary>
    /// <typeparam name="TData">
    /// The explicitly mapped typed data shape; it is not a required complete host entity.
    /// </typeparam>
    /// <param name="mapping">
    /// The named typed data, exact cost, or duration role explicitly selected for this operation.
    /// </param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public TSelf HasData<TData>(
        GraphData<TData> mapping,
        Action<GraphDataBuilder<TEntity, TData>> configure
    )
    {
        ArgumentNullException.ThrowIfNull(mapping);
        ArgumentNullException.ThrowIfNull(configure);
        var existing = Source.Data.Find(item => StringComparer.Ordinal.Equals(item.Name, mapping.Name));

        if (existing is not null
            && existing.DataType != typeof(TData))
        {
            throw new InvalidOperationException("A data role name cannot select different payload types.");
        }

        var declaration = existing is GraphDataDeclaration<TData> typed
            ? (GraphDataDeclaration<TData>)typed.Clone()
            : new GraphDataDeclaration<TData>(mapping.Name);

        configure(new GraphDataBuilder<TEntity, TData>(declaration));

        if (existing is not null)
        {
            Source.Data.Remove(existing);
        }

        Source.Data.Add(declaration);

        return (TSelf)this;
    }
}
