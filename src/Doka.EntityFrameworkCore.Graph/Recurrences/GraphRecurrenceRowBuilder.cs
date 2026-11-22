namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes structured recurrence rows and their explicit clearing and exception roles.</summary>
/// <typeparam name="TEntity">The existing EF-mapped host row or explicitly selected host entity type.</typeparam>
/// <remarks>Records typed model declarations. Finalization qualifies them against the completed host model.</remarks>
[PublicAPI]
public class GraphRecurrenceRowBuilder<TEntity>
    : GraphSourceBuilder<GraphRecurrenceRowBuilder<TEntity>, TEntity>
    where TEntity : class
{
    internal GraphRecurrenceRowBuilder(
        GraphSourceDeclaration source
    ) : base(source)
    {
        Declaration = source.Recurrence ??= new GraphRecurrenceDeclaration();
    }

    private GraphRecurrenceDeclaration Declaration { get; }

    /// <summary>Assigns the recurrence's owning node key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> HasNodeKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.NodeKey = GraphDeclarationMerge.Select(
            Declaration.NodeKey,
            GraphPropertySelection.Create(property),
            "Recurrence.NodeKey");

        return this;
    }

    /// <summary>Assigns the recurrence's owning node key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> HasNodeKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.NodeKey = GraphDeclarationMerge.Select(
            Declaration.NodeKey,
            GraphComponentSelection.Create(shape, parts),
            "Recurrence.NodeKey");

        return this;
    }

    /// <summary>Assigns the recurrence's owning edge key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> HasEdgeKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.EdgeKey = GraphDeclarationMerge.Select(
            Declaration.EdgeKey,
            GraphPropertySelection.Create(property),
            "Recurrence.EdgeKey");

        return this;
    }

    /// <summary>Assigns the recurrence's owning edge key from mapped values or explicit components.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> HasEdgeKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.EdgeKey = GraphDeclarationMerge.Select(
            Declaration.EdgeKey,
            GraphComponentSelection.Create(shape, parts),
            "Recurrence.EdgeKey");

        return this;
    }

    /// <summary>Assigns the recurrence identity used by associated exception rows.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> HasRuleKey<TKey>(
        Expression<Func<TEntity, TKey>> property
    )
    {
        Declaration.RuleKey = GraphDeclarationMerge.Select(
            Declaration.RuleKey,
            GraphPropertySelection.Create(property),
            "Recurrence.RuleKey");

        return this;
    }

    /// <summary>Assigns the recurrence identity used by associated exception rows.</summary>
    /// <typeparam name="TKey">The mapped or selected key type used by this declaration.</typeparam>
    /// <typeparam name="TParts">The explicitly assigned mapped component shape of a key.</typeparam>
    /// <param name="shape">
    /// The explicit key decomposition and composition associated with the mapped component shape.
    /// </param>
    /// <param name="parts">The existing mapped component expressions that supply this key role.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> HasRuleKey<TKey, TParts>(
        GraphKeyShape<TKey, TParts> shape,
        Expression<Func<TEntity, TParts>> parts
    )
        where TKey : notnull
    {
        Declaration.RuleKey = GraphDeclarationMerge.Select(
            Declaration.RuleKey,
            GraphComponentSelection.Create(shape, parts),
            "Recurrence.RuleKey");

        return this;
    }

    /// <summary>Explicitly declares deletion of this recurrence row when its availability source is cleared.</summary>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> OnClearDeleteRow()
    {
        if (Declaration.ClearAssignments.Count != 0)
        {
            throw new InvalidOperationException("A recurrence clear action cannot both delete and update its row.");
        }

        Declaration.ClearDeleteRow = true;

        return this;
    }

    /// <summary>
    /// Explicitly declares a mapped field assignment that disables this recurrence source when cleared.
    /// </summary>
    /// <typeparam name="TValue">The selected mapped value or typed assignment value type.</typeparam>
    /// <param name="property">The existing mapped property or typed data field assigned to this role.</param>
    /// <param name="value">
    /// The explicit typed assignment, cost, constant, or input value; no library replacement is inferred.
    /// </param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> OnClearSet<TValue>(
        Expression<Func<TEntity, TValue>> property,
        TValue value
    )
    {
        if (Declaration.ClearDeleteRow)
        {
            throw new InvalidOperationException("A recurrence clear action cannot both delete and update its row.");
        }

        var assignment = new GraphConstantDataAssignment<TValue>(GraphPropertySelection.Create(property), value);
        var existing = Declaration.ClearAssignments.Find(item => item.Destination.EquivalentTo(assignment.Destination));

        if (existing is not null
            && !Equals(existing.Constant, assignment.Constant))
        {
            throw new InvalidOperationException("A recurrence clear destination has conflicting assignments.");
        }

        if (existing is null)
        {
            Declaration.ClearAssignments.Add(assignment);
        }

        return this;
    }

    /// <summary>
    /// Describes a structured recurrence expression instead of delegating semantics to an opaque string parser.
    /// </summary>
    /// <param name="rule">The explicit structured recurrence expression over the existing mapped row.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> Read(
        Expression<Func<TEntity, GraphRecurrence>> rule
    )
    {
        Declaration.Read = GraphDeclarationMerge.Select(Declaration.Read, rule, "Recurrence.Read");

        return this;
    }

    /// <summary>Describes exception windows associated with each recurrence rule.</summary>
    /// <typeparam name="TException">The existing EF-mapped exception-window row type.</typeparam>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> Exceptions<TException>(
        Action<GraphWindowRowBuilder<TException>> configure
    )
        where TException : class
    {
        ArgumentNullException.ThrowIfNull(configure);
        var source = GraphSourceSelection.Get(Declaration.Exceptions, typeof(TException), GraphSourceKind.Window);
        configure(new GraphWindowRowBuilder<TException>(source));

        return this;
    }

    /// <summary>Describes exceptions rows from one explicitly named EF source.</summary>
    /// <typeparam name="TException">The exact CLR type of the selected EF entity root.</typeparam>
    /// <param name="entityTypeName">The actual EF entity name, including a shared-type entity's configured
    /// name.</param>
    /// <param name="configure">The callback that records explicitly selected graph roles.</param>
    /// <returns>This builder for fluent declaration composition.</returns>
    public GraphRecurrenceRowBuilder<TEntity> Exceptions<TException>(
        string entityTypeName,
        Action<GraphWindowRowBuilder<TException>> configure
    )
        where TException : class
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(entityTypeName);
        ArgumentNullException.ThrowIfNull(configure);
        var source = GraphSourceSelection.Get(
            Declaration.Exceptions,
            typeof(TException),
            GraphSourceKind.Window,
            entityTypeName);

        configure(new GraphWindowRowBuilder<TException>(source));

        return this;
    }
}

/// <summary>Retains structured core recurrence construction and explicit clear and exception mappings.</summary>
internal sealed class GraphRecurrenceDeclaration
{
    internal GraphSelection? NodeKey { get; set; }
    internal GraphSelection? EdgeKey { get; set; }
    internal GraphSelection? RuleKey { get; set; }
    internal LambdaExpression? Read { get; set; }
    internal bool ClearDeleteRow { get; set; }
    internal List<GraphDataAssignment> ClearAssignments { get; private set; } = [];
    internal List<GraphSourceDeclaration> Exceptions { get; private set; } = [];

    internal GraphRecurrenceDeclaration Clone()
    {
        var copy = (GraphRecurrenceDeclaration)MemberwiseClone();
        copy.ClearAssignments = [.. ClearAssignments];
        copy.Exceptions = Exceptions.ConvertAll(source => source.Clone());

        return copy;
    }
}
