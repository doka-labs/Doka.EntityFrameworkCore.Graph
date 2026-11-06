namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalNodeWorkset<TNodeKey>
    where TNodeKey : notnull
{
    /// <inheritdoc />
    internal override async ValueTask SeedAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_visited.Count != 0)
        {
            throw new InvalidOperationException("An operation node frontier can be seeded only once.");
        }

        if (_discoveryRounds)
        {
            await SeedDiscoveryAsync(key, cancellationToken)
                .ConfigureAwait(false);

            return;
        }

        Execution.Retain(3);
        _retained += 2;

        try
        {
            var parameters = ScopeParameters();
            parameters.Add(Parameter("Sequence", checked(++_sequence)));
            var values = GraphRelationalProjection.Split(_key, key);

            for (var index = 0; index < values.Length; index++)
            {
                parameters.Add(Parameter("K" + index.ToString(CultureInfo.InvariantCulture), values[index]));
            }

            var columns = Columns();
            var suffix = " ("
                + Join(columns)
                + ") VALUES ("
                + string.Join(", ", columns.Select(ParameterName))
                + ")";

            foreach (var role in new[] { _visited, _current })
            {
                await ExecuteAsync(
                        "INSERT INTO " + role.Address + suffix,
                        parameters,
                        affected =>
                        {
                            RequireCount(affected, 1);
                            role.Count++;
                        },
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }
        finally
        {
            Execution.Release(1);
        }
    }

    /// <inheritdoc />
    internal override async ValueTask<bool> AddNextAsync(
        TNodeKey key,
        CancellationToken cancellationToken
    ) =>
        await AddNextBatchAsync(new[] { key }, cancellationToken)
            .ConfigureAwait(false)
        != 0;

    /// <inheritdoc />
    internal override async ValueTask<long> AddNextBatchAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        if (_discoveryRounds)
        {
            return await AppendDiscoveryAsync(keys, cancellationToken)
                .ConfigureAwait(false);
        }

        long total = 0;
        var scopeCount = ScopeParameters()
            .Count;

        var nativeCapacity = (_dialect.MaximumParameters(_session) - scopeCount - 2) / (_key.Components.Count + 1);

        if (nativeCapacity <= 0)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "One complete node-frontier input exceeds the native command parameter capacity.");
        }

        for (var offset = 0; offset < keys.Length;)
        {
            var count = Math.Min(Math.Min(128, nativeCapacity), keys.Length - offset);

            if (Execution.RemainingRetainedRecords is { } remaining)
            {
                var available = (int)Math.Min(count, Math.Max(0, (remaining - 1) / 2));

                if (available == 0)
                {
                    if (!await AlreadyVisitedAsync(keys.Slice(offset, count), cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                    }

                    offset += count;

                    continue;
                }

                count = available;
            }

            total = checked(total
                + await AppendAsync(keys.Slice(offset, count), cancellationToken)
                    .ConfigureAwait(false));

            offset += count;
        }

        return total;
    }

    private async ValueTask<long> AppendAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        var capacity = keys.Length;
        Execution.Retain(2L * capacity + 1);
        _retained = checked(_retained + 2L * capacity);

        try
        {
            var parameters = ScopeParameters();
            var before = _sequence;
            var input = Inputs(keys, parameters);
            var columns = Columns();
            var key = KeyColumns()
                .ToArray();

            var ranked = "SELECT "
                + Quote("inputs")
                + ".*, ROW_NUMBER() OVER (PARTITION BY "
                + Join(key)
                + " ORDER BY "
                + Quote("Sequence")
                + ") AS "
                + Quote("DiscoveryRank")
                + " FROM ("
                + input
                + ") AS "
                + Quote("inputs");

            var selected = columns.Select(column => column == "Sequence" || column.StartsWith('K')
                ? Quote("candidate") + "." + Quote(column)
                : ParameterName(column));

            long added = 0;

            // WHY: Full native coordinates are partitioned before admission. A CLR set would
            // change custom-collation identity, and input ordinals alone cannot identify duplicates.
            await ExecuteAsync(
                    "INSERT INTO "
                    + _next.Address
                    + " ("
                    + Join(columns)
                    + ") SELECT "
                    + string.Join(", ", selected)
                    + " FROM ("
                    + ranked
                    + ") AS "
                    + Quote("candidate")
                    + " WHERE "
                    + Quote("DiscoveryRank")
                    + " = 1 AND NOT EXISTS (SELECT 1 FROM "
                    + _next.Address
                    + " AS "
                    + Quote("known")
                    + " WHERE "
                    + Scope("known")
                    + " AND "
                    + EqualKeys("known", "candidate")
                    + ") AND NOT EXISTS (SELECT 1 FROM "
                    + _visited.Address
                    + " AS "
                    + Quote("seen")
                    + " WHERE "
                    + Scope("seen")
                    + " AND "
                    + EqualKeys("seen", "candidate")
                    + ")",
                    parameters,
                    affected =>
                    {
                        if (affected < 0
                            || affected > capacity)
                        {
                            throw new GraphQueryException(
                                GraphQueryFailureReason.QualificationUndetermined,
                                "The native frontier returned an impossible newly admitted row count.");
                        }

                        added = affected;
                        _next.Count = checked(_next.Count + added);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var range = Scope()
                + " AND "
                + Quote("Sequence")
                + " > @dgp_after AND "
                + Quote("Sequence")
                + " <= @dgp_until";

            parameters = ScopeParameters();
            parameters.Add(Parameter("Sequence", before, "after"));
            parameters.Add(Parameter("Sequence", _sequence, "until"));
            await ExecuteAsync(
                    "INSERT INTO "
                    + _visited.Address
                    + " ("
                    + Join(columns)
                    + ") SELECT "
                    + Join(columns)
                    + " FROM "
                    + _next.Address
                    + " WHERE "
                    + range,
                    parameters,
                    affected =>
                    {
                        RequireCount(affected, added);
                        _visited.Count = checked(_visited.Count + added);
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var unused = 2L * (capacity - added);
            Execution.Release(unused);
            _retained -= unused;

            return added;
        }
        finally
        {
            Execution.Release(1);
        }
    }

    private async ValueTask<bool> AlreadyVisitedAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        var parameters = ScopeParameters();
        var input = Inputs(keys, parameters);
        var sql = "SELECT CASE WHEN NOT EXISTS (SELECT 1 FROM ("
            + input
            + ") AS "
            + Quote("candidate")
            + " WHERE NOT EXISTS (SELECT 1 FROM "
            + _visited.Address
            + " AS "
            + Quote("seen")
            + " WHERE "
            + Scope("seen")
            + " AND "
            + EqualKeys("seen", "candidate")
            + ")) THEN 1 ELSE 0 END";

        return await GraphRelationalWorkspaceCommand
            .TruthAsync(
                _session,
                Execution,
                sql,
                parameters,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private string Inputs(
        ReadOnlyMemory<TNodeKey> keys,
        List<GraphRelationalWorkspaceParameter> parameters
    )
    {
        var rows = new string[keys.Length];

        for (var row = 0; row < rows.Length; row++)
        {
            var suffix = row.ToString(CultureInfo.InvariantCulture);
            var sequence = "s" + suffix;
            parameters.Add(Parameter("Sequence", checked(++_sequence), sequence));
            var fields = new List<string> { ParameterName(sequence) + " AS " + Quote("Sequence") };
            var values = GraphRelationalProjection.Split(_key, keys.Span[row]);

            for (var index = 0; index < values.Length; index++)
            {
                var column = "K" + index.ToString(CultureInfo.InvariantCulture);
                var name = suffix + "_" + column;
                parameters.Add(Parameter(column, values[index], name));
                var native = _facts[column];
                fields.Add(
                    "CAST("
                    + ParameterName(name)
                    + " AS "
                    + native.ColumnType
                    + ")"
                    + _dialect.CollationSql(native, _sql)
                    + " AS "
                    + Quote(column));
            }

            rows[row] = "SELECT " + string.Join(", ", fields);
        }

        return string.Join(" UNION ALL ", rows);
    }

    private string EqualKeys(
        string left,
        string right
    ) => string.Join(
        " AND ",
        KeyColumns()
            .Select(column =>
                Quote(left) + "." + Quote(column) + " = " + Quote(right) + "." + Quote(column)));

    /// <inheritdoc />
    internal override async ValueTask<bool> AdvanceAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_portionActive)
        {
            throw new InvalidOperationException("A retained Current portion must finish before frontier exchange.");
        }

        if (_discoveryRounds)
        {
            _roundStart = _roundEnd;
            _roundEnd = _sequence;
            _continuation = _roundStart;
            var hasNext = _roundAdded != 0;
            _roundAdded = 0;

            return hasNext;
        }

        var current = _current;
        var predicate = Scope();
        await ExecuteChangedAsync(
                "DELETE FROM " + current.Address + " WHERE " + predicate,
                ScopeParameters(),
                new GraphRelationalWorkspacePopulation(current.Address, predicate, current.Count, current.Count, false),
                affected =>
                {
                    RequireCount(affected, current.Count);
                    Execution.Release(current.Count);
                    _retained -= current.Count;
                    current.Count = 0;
                },
                cancellationToken)
            .ConfigureAwait(false);

        _current = _next;
        _next = current;
        _continuation = 0;

        return _current.Count != 0;
    }
}
