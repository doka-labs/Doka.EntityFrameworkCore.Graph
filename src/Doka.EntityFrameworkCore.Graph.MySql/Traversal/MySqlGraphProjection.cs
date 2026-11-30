namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Retains only a bounded original locator before any traversal admission is examined.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphCandidate(
    object?[] Locator
);

/// <summary>Owns bounded materialized scalar rows and their reservations after the native reader has closed.</summary>
internal sealed class MySqlGraphRows<TRow> : IDisposable
{
    private readonly GraphExecutionScope _execution;
    private bool _detached;
    private MySqlGraphOrdinarySourceRead.Page? _nativePage;
    private long _owned;
    private List<TRow>? _rows;

    private MySqlGraphRows(
        GraphExecutionScope execution,
        List<TRow> rows,
        int capacity
    )
    {
        _execution = execution;
        _rows = rows;
        _owned = rows.Count;
        Capacity = capacity;
    }

    private MySqlGraphRows(
        MySqlGraphOrdinarySourceRead.Page nativePage,
        List<TRow> rows
    )
    {
        _execution = nativePage.Frame.Execution;
        _nativePage = nativePage;
        _rows = rows;
        Capacity = nativePage.Capacity;
    }

    internal int Count => CurrentRows.Count;
    internal int Capacity { get; }

    /// <summary>Gets current actual List backing slots, distinct from the requested read reservation.</summary>
    internal int BackingCapacity => _rows?.Capacity ?? 0;

    internal IReadOnlyList<TRow> Rows => CurrentRows;

    internal TRow this[
        int index
    ] => CurrentRows[index];

    private List<TRow> CurrentRows
    {
        get
        {
            if (_nativePage is { } native)
            {
                native.RequireCurrent(native.Frame, native.Source);
            }

            return _rows!;
        }
    }

    public void Dispose()
    {
        if (_nativePage is { } native)
        {
            _nativePage = null;
            _rows = null;
            native.Dispose();

            return;
        }

        if (_rows is null)
        {
            return;
        }

        _rows.Clear();
        _rows = null;
        _execution.Release(_owned + 1);
        _owned = 0;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <summary>Owns only the genuine native page's exact model view and its existing reservations.</summary>
    internal static MySqlGraphRows<object?[]> FromNativePage(
        MySqlGraphOrdinarySourceRead.Page nativePage
    ) => new(nativePage, nativePage.ClaimModelRows());

    /// <summary>Reserves before EF can materialize; zero capacity performs only a nonmaterializing EOF proof.</summary>
    internal static ValueTask<MySqlGraphRows<TRow>?> ReadAsync(
        IQueryable<TRow> query,
        GraphExecutionScope execution,
        int maximum,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(query, execution, maximum, null, cancellationToken);

    /// <summary>Observes only this actual mutation lease's EF execution through the shared row reader.</summary>
    internal static ValueTask<MySqlGraphRows<TRow>?> ReadAsync(
        IQueryable<TRow> query,
        GraphExecutionScope execution,
        int maximum,
        MySqlGraphSessionLease lease,
        CancellationToken cancellationToken
    ) => ReadCoreAsync(query, execution, maximum, lease, cancellationToken);

    /// <summary>Shapes only a genuine point relation through sealed native inputs and the original reader.</summary>
    internal static ValueTask<MySqlGraphRows<TRow>?> ReadPointsAsync(
        IQueryable<TRow> query,
        GraphExecutionScope execution,
        int maximum,
        MySqlGraphDirectQuery.PointRelation relation,
        MySqlGraphMutationScope.NativeObservation actualObservation,
        CancellationToken cancellationToken
    ) => ReadDependencyAsync(
        query,
        execution,
        maximum,
        MySqlGraphNativeReadDependency.FromPoints(relation),
        actualObservation,
        cancellationToken);

    /// <summary>Shapes through the same native input seal using the exact dependency and scalar loan.</summary>
    internal static async ValueTask<MySqlGraphRows<TRow>?> ReadDependencyAsync(
        IQueryable<TRow> query,
        GraphExecutionScope execution,
        int maximum,
        MySqlGraphNativeReadDependency dependency,
        MySqlGraphMutationScope.NativeObservation actualObservation,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(maximum);
        var frame = dependency.Frame;
        actualObservation.RequireScalarCurrent(frame, cancellationToken);
        dependency.RequireCurrent();
        dependency.RequireQueryProvider(query.Provider);

        if (!execution.SharesExecution(frame.Execution))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The typed point projection belongs to another actual execution or query provider.");
        }

        using var observation = frame.Lease.ObserveTypedEfQuery(dependency);
        var capacity = maximum;

        if (execution.RemainingRetainedRecords is { } remaining)
        {
            capacity = (int)Math.Min(capacity, Math.Max(0, remaining - 1));
        }

        IAsyncDisposable? enumeratorOwner = null;
        List<TRow>? rows = null;
        Exception? failure = null;
        var reserved = false;

        try
        {
            if (capacity == 0)
            {
                var probe = query
                    .Select(_ => 1)
                    .Take(1)
                    .AsAsyncEnumerable()
                    .GetAsyncEnumerator(cancellationToken);

                enumeratorOwner = probe;

                if (await probe
                    .MoveNextAsync()
                    .ConfigureAwait(false))
                {
                    throw execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                }
            }
            else
            {
                execution.Retain((long)capacity + 1);
                reserved = true;
                rows = [];
                var enumerator = query
                    .Take(capacity)
                    .AsAsyncEnumerable()
                    .GetAsyncEnumerator(cancellationToken);

                enumeratorOwner = enumerator;

                while (await enumerator
                    .MoveNextAsync()
                    .ConfigureAwait(false))
                {
                    actualObservation.RequireScalarCurrent(frame, cancellationToken);

                    if (rows.Count >= capacity)
                    {
                        throw new GraphQueryException(
                            GraphQueryFailureReason.QualificationUndetermined,
                            "The typed point projection exceeded its actual bounded row layout.");
                    }

                    rows.Add(enumerator.Current);
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
            observation.RecordTypedIteration(primary);
        }

        observation.BeginTypedCleanup();
        var efCleanup = await GraphReadCleanup
            .CaptureAsync(enumeratorOwner, null)
            .ConfigureAwait(false);

        failure = await observation
            .FinishTypedAsync(failure, efCleanup)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                actualObservation.RequireScalarCurrent(frame, cancellationToken);
                dependency.RequireCurrent();

                if (rows is not null)
                {
                    var result = new MySqlGraphRows<TRow>(execution, rows, capacity);
                    execution.Release(capacity - rows.Count);
                    reserved = false;

                    return result;
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }
        }

        rows?.Clear();

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(frame.Boundary, execution, (long)capacity + 1, failure);
        }

        GraphReadCleanup.Throw(failure);

        return null;
    }

    private static async ValueTask<MySqlGraphRows<TRow>?> ReadCoreAsync(
        IQueryable<TRow> query,
        GraphExecutionScope execution,
        int maximum,
        MySqlGraphSessionLease? lease,
        CancellationToken cancellationToken
    )
    {
        execution.Checkpoint(cancellationToken);
        var capacity = maximum;

        if (execution.RemainingRetainedRecords is { } remaining)
        {
            capacity = (int)Math.Min(capacity, Math.Max(0, remaining - 1));
        }

        if (capacity == 0)
        {
            using var observation = lease?.ObserveEfQueryExecution() ?? default;

            if (await query
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            return null;
        }

        execution.Retain((long)capacity + 1);
        var reserved = true;

        try
        {
            using var observation = lease?.ObserveEfQueryExecution() ?? default;
            var rows = await query
                .Take(capacity)
                .ToListAsync(cancellationToken)
                .ConfigureAwait(false);

            execution.Checkpoint(cancellationToken);
            var result = new MySqlGraphRows<TRow>(execution, rows, capacity);
            execution.Release(capacity - rows.Count);
            reserved = false;

            return result;
        }
        finally
        {
            if (reserved)
            {
                execution.Release((long)capacity + 1);
            }
        }
    }

    /// <summary>Transfers the first row's existing reservation to a longer-lived local owner.</summary>
    internal TRow DetachFirst()
    {
        if (_nativePage is not null
            || _detached
            || _rows is null
            || _rows.Count == 0)
        {
            throw new InvalidOperationException("The bounded first row cannot be transferred twice.");
        }

        var value = _rows[0];
        _rows[0] = default!;
        _owned--;
        _detached = true;

        return value;
    }
}

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Projects an existing node's stored canonical representative and admission fact.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphNodeRow<TNodeKey>(
    TNodeKey Key,
    bool Admitted,
    object?[] Locator
)
    where TNodeKey : notnull;

/// <summary>Projects endpoint facts without inventing a simple edge identity for missing native endpoints.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal record MySqlGraphEdgeRow<TNodeKey>(
    TNodeKey Source,
    TNodeKey Target,
    EdgeKind Kind,
    bool SourceExists,
    bool TargetExists,
    bool SourceAdmitted,
    bool TargetAdmitted,
    bool EdgeAdmitted,
    int SourceClaims,
    int TargetClaims
) : IGraphFeatureEdgeFacts<TNodeKey>
    where TNodeKey : notnull;

/// <summary>Adds the actual mapped original identity only when the definition is a multigraph.</summary>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed record MySqlGraphEdgeRow<TNodeKey, TEdgeKey>(
    TNodeKey Source,
    TNodeKey Target,
    TEdgeKey Key,
    EdgeKind Kind,
    bool SourceExists,
    bool TargetExists,
    bool SourceAdmitted,
    bool TargetAdmitted,
    bool EdgeAdmitted,
    int SourceClaims,
    int TargetClaims
) : MySqlGraphEdgeRow<TNodeKey>(
    Source,
    Target,
    Kind,
    SourceExists,
    TargetExists,
    SourceAdmitted,
    TargetAdmitted,
    EdgeAdmitted,
    SourceClaims,
    TargetClaims)
    where TNodeKey : notnull
    where TEdgeKey : notnull;
