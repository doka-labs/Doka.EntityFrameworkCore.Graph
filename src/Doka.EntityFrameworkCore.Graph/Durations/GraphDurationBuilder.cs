namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Describes constant, per-edge, or finite piecewise duration sources, with FIFO checked only when requested.
/// </summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public sealed class GraphDurationBuilder<TEntity>
    where TEntity : class
{
    private readonly GraphDurationDeclaration _declaration;

    internal GraphDurationBuilder(
        GraphDurationDeclaration declaration
    )
    {
        _declaration = declaration;
    }

    private void RequireForm(
        GraphDurationForm form
    )
    {
        if (_declaration.Form is { } existing
            && existing != form)
        {
            throw new InvalidOperationException("A duration role must select one constant, per-edge or section form.");
        }

        _declaration.Form = form;
    }

    /// <summary>Assigns a common nonnegative constant duration, including zero.</summary>
    /// <param name="duration">
    /// The explicit nonnegative duration expression, constant, or duration builder accepted here.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationBuilder<TEntity> Constant(
        TimeSpan duration
    )
    {
        RequireForm(GraphDurationForm.Constant);
        _ = GraphDurationArithmetic.ConstantTicks(duration);

        if (_declaration.Constant is { } existing
            && existing != duration)
        {
            throw new InvalidOperationException("A duration role cannot select conflicting constants.");
        }

        _declaration.Constant = duration;

        return this;
    }

    /// <summary>Assigns a nonnegative per-edge duration expression.</summary>
    /// <param name="duration">
    /// The explicit nonnegative duration expression, constant, or duration builder accepted here.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationBuilder<TEntity> Read(
        Expression<Func<TEntity, TimeSpan>> duration
    )
    {
        RequireForm(GraphDurationForm.Edge);
        _declaration.Read = GraphDeclarationMerge.Select(_declaration.Read, duration, "Duration.Read");

        return this;
    }

    /// <summary>Assigns an explicit writable destination for fixed per-edge duration replacement.</summary>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationBuilder<TEntity> WriteTo(
        Expression<Func<TEntity, TimeSpan>> property
    )
    {
        _declaration.Write = GraphDeclarationMerge.Select(
            _declaration.Write,
            GraphPropertySelection.Create(property),
            "Duration.Write");

        return this;
    }

    /// <summary>
    /// Describes finite constant or linear sections that determine exactly one duration for every available departure.
    /// </summary>
    /// <typeparam name="TSegment">The existing EF-mapped duration-section row type.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationBuilder<TEntity> Segments<TSegment>(
        Action<GraphDurationRowBuilder<TSegment>> configure
    )
        where TSegment : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        RequireForm(GraphDurationForm.Segments);
        var source = GraphSourceSelection.Get(_declaration.Segments, typeof(TSegment), GraphSourceKind.DurationSection);
        configure(new GraphDurationRowBuilder<TSegment>(source));

        return this;
    }

    /// <summary>Describes segments rows from one explicitly named EF source.</summary>
    /// <typeparam name="TSegment">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphDurationBuilder<TEntity> Segments<TSegment>(
        string entityTypeName,
        Action<GraphDurationRowBuilder<TSegment>> configure
    )
        where TSegment : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        RequireForm(GraphDurationForm.Segments);
        var source = GraphSourceSelection.Get(
            _declaration.Segments,
            typeof(TSegment),
            GraphSourceKind.DurationSection,
            entityTypeName);

        configure(new GraphDurationRowBuilder<TSegment>(source));

        return this;
    }

    /// <summary>
    /// Requests validation of the stronger no-overtaking arrival-time property for actual duration data.
    /// </summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    /// <remarks>Recording this requirement does not prove data-dependent FIFO or duration coverage.</remarks>
    public GraphDurationBuilder<TEntity> RequireFifo()
    {
        _declaration.RequireFifo = true;

        return this;
    }
}

/// <summary>Distinguishes explicitly selected duration forms without a missing-value fallback.</summary>
internal enum GraphDurationForm { Constant, Edge, Segments }

/// <summary>Retains one duration form and the runtime FIFO obligation requested for its current data.</summary>
internal sealed class GraphDurationDeclaration
{
    internal GraphDurationDeclaration(
        string name
    )
    {
        Name = name;
    }

    internal string Name { get; }
    internal GraphDurationForm? Form { get; set; }
    internal TimeSpan? Constant { get; set; }
    internal LambdaExpression? Read { get; set; }
    internal GraphPropertySelection? Write { get; set; }
    internal bool RequireFifo { get; set; }
    internal List<GraphSourceDeclaration> Segments { get; private set; } = [];

    internal GraphDurationDeclaration Clone()
    {
        var copy = (GraphDurationDeclaration)MemberwiseClone();
        copy.Segments = Segments.ConvertAll(source => source.Clone());

        return copy;
    }
}
