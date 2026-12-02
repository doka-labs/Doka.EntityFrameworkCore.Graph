namespace Doka.EntityFrameworkCore.Graph.MySql;

internal abstract partial class MySqlGraphWorkset<TNodeKey>
{
    private IQueryable<MySqlGraphWorksetNodeRow> CurrentQuery()
    {
        var after = _continuation;
        var until = DiscoveryRounds
            ? _roundEnd
            : long.MaxValue;

        var root = Root(CurrentTable)
            .Where(row => EF.Property<long>(row, "Sequence") > after
                && EF.Property<long>(row, "Sequence") <= until)
            .OrderBy(row => EF.Property<long>(row, "Sequence"));

        var rowParameter = Expression.Parameter(typeof(Dictionary<string, object>), "frontier");
        var components = Expression.NewArrayInit(
            typeof(object),
            Key.Components.Select((_, index) =>
                Expression.Convert(
                    MySqlGraphProjection.Property(
                        rowParameter,
                        _row.FindProperty("K" + index.ToString(CultureInfo.InvariantCulture))!),
                    typeof(object))));

        var projected = Expression.New(
            typeof(MySqlGraphWorksetNodeRow)
                .GetConstructors()
                .Single(),
            components,
            MySqlGraphProjection.Property(rowParameter, _row.FindProperty("Sequence")!));

        return MySqlGraphSourceQuery.Select<MySqlGraphWorksetNodeRow>(
            root,
            Expression.Lambda(projected, rowParameter));
    }

    private int CurrentCapacity(
        int maximum
    )
    {
        var capacity = maximum;

        if (Session.Execution.RemainingRetainedRecords is { } remaining)
        {
            // WHY: Raw scalar rows and the completed canonical portion overlap until its reader is closed.
            capacity = (int)Math.Min(capacity, Math.Max(0, (remaining - 2) / 2));
        }

        return capacity;
    }

    /// <summary>Composes the canonical keys of one read and charges them until the portion finishes.</summary>
    private GraphWorksetPortion<TNodeKey> Portion(
        MySqlGraphRows<MySqlGraphWorksetNodeRow> rows
    )
    {
        Session.Execution.Retain((long)rows.Count + 1);

        try
        {
            var nodes = new TNodeKey[rows.Count];

            for (var index = 0; index < nodes.Length; index++)
            {
                nodes[index] = _compose(rows[index].Components);
            }

            var first = rows[0].Sequence;
            var last = rows[^1].Sequence;
            var portion = new GraphWorksetPortion<TNodeKey>(
                nodes,
                first,
                last,
                () =>
                {
                    Array.Clear(nodes);
                    Session.Execution.Release((long)nodes.Length + 1);
                    _portionActive = false;
                });

            _portionActive = true;
            _continuation = last;

            return portion;
        }
        catch
        {
            Session.Execution.Release((long)rows.Count + 1);

            throw;
        }
    }

    internal override async ValueTask<GraphWorksetPortion<TNodeKey>?> ReadCurrentAsync(
        int maximum,
        CancellationToken cancellationToken
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);
        EnsureLive(cancellationToken);

        if (_portionActive)
        {
            throw new InvalidOperationException("The current workset portion must finish before advancing.");
        }

        var query = CurrentQuery();
        var capacity = CurrentCapacity(maximum);

        if (capacity == 0)
        {
            var exists = await query
                .AnyAsync(cancellationToken)
                .ConfigureAwait(false);

            Session.Validate(cancellationToken);

            if (exists)
            {
                throw Session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
            }

            _currentExhausted = true;

            return null;
        }

        using var rows = await MySqlGraphRows<MySqlGraphWorksetNodeRow>
            .ReadAsync(
                query,
                Session.Execution,
                capacity,
                cancellationToken)
            .ConfigureAwait(false);

        Session.Validate(cancellationToken);

        if (rows is null
            || rows.Count == 0)
        {
            _currentExhausted = true;

            return null;
        }

        return Portion(rows);
    }

    internal override async ValueTask<bool> AdvanceAsync(
        CancellationToken cancellationToken
    )
    {
        EnsureLive(cancellationToken);

        if (_portionActive || !_currentExhausted)
        {
            throw new InvalidOperationException("Every Current portion must be exhausted before a role exchange.");
        }

        if (DiscoveryRounds)
        {
            _continuation = _roundEnd;
            _roundEnd = _sequence;
            _currentCount = _nextCount;
            _nextCount = 0;
            _currentExhausted = false;

            return _currentCount != 0;
        }

        var removed = await MySqlGraphCommand
            .ExecuteAsync(
                Session,
                $$"""DELETE FROM {{CurrentTable}} WHERE {{ScopePredicate()}}""",
                ScopeParameters(),
                cancellationToken)
            .ConfigureAwait(false);

        if (removed != _currentCount)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The operation's Current ownership changed during graph execution.");
        }

        Session.Execution.Release(_currentCount);
        _currentCount = _nextCount;
        _nextCount = 0;
        (CurrentTable, NextTable) = (NextTable, CurrentTable);
        _continuation = 0;
        _currentExhausted = false;

        return _currentCount != 0;
    }
}
