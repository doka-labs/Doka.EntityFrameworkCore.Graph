namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Borrows only genuine native row, point and observed-relation producer lifetimes.</summary>
internal readonly partial struct MySqlGraphNativeReadDependency
{
    // WHY: One closed owner reference keeps new borrowed variants from widening every native row's token.
    private readonly object? _owner;

    /// <summary>Identifies only the actual borrowed observed-population capability.</summary>
    internal MySqlGraphObservedRelation.ObservedQueryInputs? ObservedInputs => _owner
        as MySqlGraphObservedRelation.ObservedQueryInputs;

    private MySqlGraphNativeReadDependency(
        MySqlGraphDirectQuery.PointRelation points
    )
    {
        _owner = points;
    }

    private MySqlGraphNativeReadDependency(
        RowInputs row
    )
    {
        _owner = row;
    }

    private MySqlGraphNativeReadDependency(
        MySqlGraphWriteProtection.ObservedCopy copy
    )
    {
        _owner = copy;
    }

    private MySqlGraphNativeReadDependency(
        MySqlGraphObservedRelation.ObservedQueryInputs inputs
    )
    {
        _owner = inputs;
    }

    internal MySqlGraphMutationScope Frame => _owner switch
    {
        MySqlGraphDirectQuery.PointRelation points => points.Frame,
        RowInputs row => row.Frame,
        MySqlGraphWriteProtection.ObservedCopy copy => copy.Frame,
        MySqlGraphObservedRelation.ObservedQueryInputs inputs => inputs.Frame,
        _ => throw Invariant("An authoritative typed read requires its genuine dependency owner."),
    };

    /// <summary>Wraps the same published point owner without allocation or additional retained state.</summary>
    internal static MySqlGraphNativeReadDependency FromPoints(
        MySqlGraphDirectQuery.PointRelation points
    )
    {
        points.RequireCurrent(points.Frame, points.Definition);

        return new MySqlGraphNativeReadDependency(points);
    }

    /// <summary>Borrows the exact closed observed-copy envelope without conferring effect permission.</summary>
    internal static MySqlGraphNativeReadDependency FromObservedCopy(
        MySqlGraphWriteProtection.ObservedCopy copy
    )
    {
        copy.RequireCurrent();

        return new MySqlGraphNativeReadDependency(copy);
    }

    /// <summary>Borrows the actual published populations and their original owner or private-row input.</summary>
    internal static MySqlGraphNativeReadDependency FromObservedInputs(
        MySqlGraphObservedRelation.ObservedQueryInputs inputs
    )
    {
        inputs.RequireCurrent();

        return new MySqlGraphNativeReadDependency(inputs);
    }

    /// <summary>Derives private-row operands only through their actual protected native schema relations.</summary>
    internal static RowInputs ObservePrivateRow(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphPhysicalSource.Page page,
        int row,
        IReadOnlyList<MySqlGraphNativeColumnFacts.Relation> relations
    ) => RowInputs.FromPrivate(frame, binding, page, row, relations);

    /// <summary>Derives the complete original source primary key from one genuine ordinary native row.</summary>
    internal static RowInputs ObserveSourceRow(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        MySqlGraphOrdinarySourceRead.Page page,
        int row
    ) => RowInputs.FromSource(frame, binding, page, row);

    /// <summary>Borrows a physical parent's complete native PK without asserting logical source
    /// participation.</summary>
    internal static RowInputs ObservePhysicalParentRow(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        GraphSourceDescriptor parent,
        MySqlGraphPhysicalSource.Page page,
        int row
    ) => RowInputs.FromPhysicalParent(frame, binding, parent, page, row);

    internal void RequireCurrent()
    {
        switch (_owner)
        {
            case MySqlGraphDirectQuery.PointRelation points:
                points.RequireCurrent(points.Frame, points.Definition);

                break;
            case RowInputs row:
                row.RequireCurrent();

                break;
            case MySqlGraphWriteProtection.ObservedCopy copy:
                copy.RequireCurrent();

                break;
            case MySqlGraphObservedRelation.ObservedQueryInputs inputs:
                inputs.RequireCurrent();

                break;
            case null:
                break;
            default:
                throw Invariant("The native read dependency has no recognized actual owner.");
        }
    }

    internal void RequireCurrent(
        MySqlGraphMutationScope frame,
        GraphModelDescriptor definition
    )
    {
        switch (_owner)
        {
            case MySqlGraphDirectQuery.PointRelation points:
                points.RequireCurrent(frame, definition);

                break;
            case RowInputs row:
                row.RequireCurrent(frame, definition);

                break;
            case MySqlGraphWriteProtection.ObservedCopy copy:
                if (!ReferenceEquals(copy.Frame, frame)
                    || !ReferenceEquals(copy.Definition, definition))
                {
                    throw Invariant("The observed copy belongs to another actual frame or graph definition.");
                }

                copy.RequireCurrent();

                break;
            case MySqlGraphObservedRelation.ObservedQueryInputs inputs:
                inputs.RequireCurrent(frame, definition);

                break;
            case null:
                break;
            default:
                throw Invariant("The native read dependency has no recognized actual owner.");
        }
    }

    internal void RequireQueryProvider(
        IQueryProvider provider
    )
    {
        if (_owner is MySqlGraphObservedRelation.ObservedQueryInputs inputs)
        {
            inputs.RequireQueryProvider(provider);

            return;
        }

        RequireCurrent();
        var expected = _owner is MySqlGraphDirectQuery.PointRelation points
            ? points.Query.Provider
            : Frame.Lease.Context.GetService<IAsyncQueryProvider>();

        if (!ReferenceEquals(provider, expected))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The authoritative typed projection belongs to another actual EF query provider.");
        }
    }

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
