namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes single-interval or explicitly chosen multi-window and recurrence availability sources.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public sealed class GraphValidityBuilder<TEntity>
    where TEntity : class
{
    private readonly GraphValidityDeclaration _declaration;

    internal GraphValidityBuilder(
        GraphValidityDeclaration declaration
    )
    {
        _declaration = declaration;
    }

    /// <summary>Assigns one half-open availability interval with optional unbounded endpoints.</summary>
    /// <param name="start">
    /// The existing mapped inclusive-start expression or required start-node key accepted by this declaration.
    /// </param>
    /// <param name="end">
    /// The existing mapped exclusive-end expression; a null value represents an unbounded upper side.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphValidityBuilder<TEntity> SingleInterval(
        Expression<Func<TEntity, DateTime?>> start,
        Expression<Func<TEntity, DateTime?>> end
    )
    {
        if (_declaration.IsMultiple)
        {
            throw new InvalidOperationException(
                "A validity role cannot select both single and multiple interval forms.");
        }

        _declaration.Start = GraphDeclarationMerge.Select(
            _declaration.Start,
            GraphPropertySelection.Create(start),
            "Validity.Start");

        _declaration.End = GraphDeclarationMerge.Select(
            _declaration.End,
            GraphPropertySelection.Create(end),
            "Validity.End");

        return this;
    }

    /// <summary>
    /// Assigns explicit interval presence so absent availability remains distinct from an unbounded interval.
    /// </summary>
    /// <param name="present">
    /// The mapped interval-presence expression distinguishing no interval from an unbounded interval.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphValidityBuilder<TEntity> HasPresence(
        Expression<Func<TEntity, bool>> present
    )
    {
        _declaration.Presence = GraphDeclarationMerge.Select(
            _declaration.Presence,
            GraphPropertySelection.Create(present),
            "Validity.Presence");

        return this;
    }

    /// <summary>Explicitly selects multi-window availability rather than the single-interval standard.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphValidityBuilder<TEntity> MultipleIntervals()
    {
        if (_declaration.Start is not null
            || _declaration.End is not null)
        {
            throw new InvalidOperationException(
                "A validity role cannot select both single and multiple interval forms.");
        }

        _declaration.IsMultiple = true;

        return this;
    }

    /// <summary>Describes additional finite interval rows associated with the same graph object.</summary>
    /// <typeparam name="TRow">The existing EF-mapped row source for interval or recurrence data.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphValidityBuilder<TEntity> Intervals<TRow>(
        Action<GraphWindowRowBuilder<TRow>> configure
    )
        where TRow : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        var source = GraphSourceSelection.Get(_declaration.Windows, typeof(TRow), GraphSourceKind.Window);
        configure(new GraphWindowRowBuilder<TRow>(source));

        return this;
    }

    /// <summary>Describes intervals rows from one explicitly named EF source.</summary>
    /// <typeparam name="TRow">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphValidityBuilder<TEntity> Intervals<TRow>(
        string entityTypeName,
        Action<GraphWindowRowBuilder<TRow>> configure
    )
        where TRow : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        var source = GraphSourceSelection.Get(
            _declaration.Windows,
            typeof(TRow),
            GraphSourceKind.Window,
            entityTypeName);

        configure(new GraphWindowRowBuilder<TRow>(source));

        return this;
    }

    /// <summary>Describes a structured recurrence source, expanded only under the temporal query contract.</summary>
    /// <typeparam name="TRow">The existing EF-mapped row source for interval or recurrence data.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphValidityBuilder<TEntity> Recurring<TRow>(
        Action<GraphRecurrenceRowBuilder<TRow>> configure
    )
        where TRow : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        var source = GraphSourceSelection.Get(_declaration.Recurrences, typeof(TRow), GraphSourceKind.Recurrence);
        configure(new GraphRecurrenceRowBuilder<TRow>(source));

        return this;
    }

    /// <summary>Describes recurring rows from one explicitly named EF source.</summary>
    /// <typeparam name="TRow">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphValidityBuilder<TEntity> Recurring<TRow>(
        string entityTypeName,
        Action<GraphRecurrenceRowBuilder<TRow>> configure
    )
        where TRow : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        var source = GraphSourceSelection.Get(
            _declaration.Recurrences,
            typeof(TRow),
            GraphSourceKind.Recurrence,
            entityTypeName);

        configure(new GraphRecurrenceRowBuilder<TRow>(source));

        return this;
    }
}

/// <summary>Retains one validity form and its independently mapped window and recurrence sources.</summary>
internal sealed class GraphValidityDeclaration
{
    internal bool IsMultiple { get; set; }
    internal GraphPropertySelection? Start { get; set; }
    internal GraphPropertySelection? End { get; set; }
    internal GraphPropertySelection? Presence { get; set; }
    internal List<GraphSourceDeclaration> Windows { get; private set; } = [];
    internal List<GraphSourceDeclaration> Recurrences { get; private set; } = [];

    internal GraphValidityDeclaration Clone()
    {
        var copy = (GraphValidityDeclaration)MemberwiseClone();
        copy.Windows = Windows.ConvertAll(source => source.Clone());
        copy.Recurrences = Recurrences.ConvertAll(source => source.Clone());

        return copy;
    }
}
