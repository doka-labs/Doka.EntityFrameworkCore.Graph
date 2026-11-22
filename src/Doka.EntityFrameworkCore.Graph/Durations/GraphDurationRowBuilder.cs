namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes constant or linear duration rows over half-open departure intervals.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public class GraphDurationRowBuilder<TEntity>
    : GraphSourceBuilder<GraphDurationRowBuilder<TEntity>, TEntity>
    where TEntity : class
{
    internal GraphDurationRowBuilder(
        GraphSourceDeclaration source
    ) : base(source)
    {
        Declaration = source.DurationSection ??= new GraphDurationRowDeclaration();
    }

    private GraphDurationRowDeclaration Declaration { get; }

    /// <summary>Explicitly selects graph-owned duration-section rows for replacement operations.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationRowBuilder<TEntity> GraphOwnedRows()
    {
        Source.GraphOwned = true;

        return this;
    }

    /// <summary>Assigns the duration section's owning edge identity.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationRowBuilder<TEntity> HasEdgeKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.EdgeKey = GraphDeclarationMerge.Select(
            Declaration.EdgeKey,
            GraphPropertySelection.Create(property),
            "DurationSection.EdgeKey");

        return this;
    }

    /// <summary>Assigns the duration section's owning edge identity.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationRowBuilder<TEntity> HasEdgeKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.EdgeKey = GraphDeclarationMerge.Select(
            Declaration.EdgeKey,
            GraphComponentSelection.Create(shape, parts),
            "DurationSection.EdgeKey");

        return this;
    }

    /// <summary>Assigns the half-open interval of departure instants governed by this duration section.</summary>
    /// <param name="start">
    /// The existing mapped inclusive-start expression or required start-node key accepted by this declaration.
    /// </param>
    /// <param name="end">
    /// The existing mapped exclusive-end expression; a null value represents an unbounded upper side.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationRowBuilder<TEntity> HasWindow(
        Expression<Func<TEntity, DateTime?>> start,
        Expression<Func<TEntity, DateTime?>> end
    )
    {
        Declaration.Start = GraphDeclarationMerge.Select(
            Declaration.Start,
            GraphPropertySelection.Create(start),
            "DurationSection.Start");

        Declaration.End = GraphDeclarationMerge.Select(
            Declaration.End,
            GraphPropertySelection.Create(end),
            "DurationSection.End");

        return this;
    }

    /// <summary>Assigns whether this row describes a constant or linear duration section.</summary>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationRowBuilder<TEntity> HasKind(
        Expression<Func<TEntity, GraphDurationSectionKind>> property
    )
    {
        Declaration.Kind = GraphDeclarationMerge.Select(
            Declaration.Kind,
            GraphPropertySelection.Create(property),
            "DurationSection.Kind");

        return this;
    }

    /// <summary>
    /// Assigns the constant duration or the linear function's reference value at its explicit origin.
    /// </summary>
    /// <param name="duration">The mapped constant duration or linear reference value.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    /// <remarks>
    /// A linear reference value may be negative outside its departure domain. Shared duration validation
    /// requires the actual function to be nonnegative throughout its declared domain.
    /// </remarks>
    public GraphDurationRowBuilder<TEntity> HasBaseDuration(
        Expression<Func<TEntity, TimeSpan>> duration
    )
    {
        Declaration.BaseDuration = GraphDeclarationMerge.Select(
            Declaration.BaseDuration,
            GraphPropertySelection.Create(duration),
            "DurationSection.BaseDuration");

        return this;
    }

    /// <summary>Assigns the UTC origin used to evaluate the linear duration expression.</summary>
    /// <param name="origin">The mapped UTC origin for evaluating a linear duration section.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationRowBuilder<TEntity> HasLinearOrigin(
        Expression<Func<TEntity, DateTime>> origin
    )
    {
        Declaration.Origin = GraphDeclarationMerge.Select(
            Declaration.Origin,
            GraphPropertySelection.Create(origin),
            "DurationSection.Origin");

        return this;
    }

    /// <summary>
    /// Assigns the exact rational rate in duration ticks per elapsed ticks; calculated fractions round up once per
    /// traversal.
    /// </summary>
    /// <param name="changeTicks">The mapped signed duration-tick numerator of the exact linear rate.</param>
    /// <param name="elapsedTicks">The mapped positive elapsed-tick denominator of the exact linear rate.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationRowBuilder<TEntity> HasLinearRate(
        Expression<Func<TEntity, long>> changeTicks,
        Expression<Func<TEntity, long>> elapsedTicks
    )
    {
        Declaration.ChangeTicks = GraphDeclarationMerge.Select(
            Declaration.ChangeTicks,
            GraphPropertySelection.Create(changeTicks),
            "DurationSection.ChangeTicks");

        Declaration.ElapsedTicks = GraphDeclarationMerge.Select(
            Declaration.ElapsedTicks,
            GraphPropertySelection.Create(elapsedTicks),
            "DurationSection.ElapsedTicks");

        return this;
    }
}

/// <summary>Retains exact constant or affine section roles without proving data-dependent FIFO or coverage.</summary>
internal sealed class GraphDurationRowDeclaration
{
    internal GraphSelection? EdgeKey { get; set; }
    internal GraphPropertySelection? Start { get; set; }
    internal GraphPropertySelection? End { get; set; }
    internal GraphPropertySelection? Kind { get; set; }
    internal GraphPropertySelection? BaseDuration { get; set; }
    internal GraphPropertySelection? Origin { get; set; }
    internal GraphPropertySelection? ChangeTicks { get; set; }
    internal GraphPropertySelection? ElapsedTicks { get; set; }
    internal GraphDurationRowDeclaration Clone() => (GraphDurationRowDeclaration)MemberwiseClone();
}
