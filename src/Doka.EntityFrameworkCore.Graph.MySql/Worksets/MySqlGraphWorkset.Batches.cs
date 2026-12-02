namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal abstract partial class MySqlGraphWorkset<TNodeKey>
{
    internal override async ValueTask<long> AddNextBatchAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        EnsureLive(cancellationToken);
        if (DiscoveryRounds)
        {
            return await AddDiscoveryBatchAsync(keys, cancellationToken)
                .ConfigureAwait(false);
        }

        long total = 0;

        for (var offset = 0; offset < keys.Length;)
        {
            var capacity = Math.Min(128, keys.Length - offset);

            if (Session.Execution.RemainingRetainedRecords is { } remaining)
            {
                var available = (int)Math.Min(capacity, Math.Max(0, (remaining - 1) / 2));

                if (available == 0)
                {
                    if (!await AlreadyVisitedAsync(keys.Slice(offset, capacity), cancellationToken)
                        .ConfigureAwait(false))
                    {
                        throw Session.Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
                    }

                    offset += capacity;

                    continue;
                }

                capacity = available;
            }

            var batch = keys.Slice(offset, capacity);
            total = checked(total
                + await AddBatchAsync(batch, cancellationToken)
                    .ConfigureAwait(false));

            offset += capacity;
        }

        return total;
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async ValueTask<long> AddBatchAsync(
        ReadOnlyMemory<TNodeKey> keys,
        CancellationToken cancellationToken
    )
    {
        var capacity = keys.Length;
        Session.Execution.Retain(2L * capacity + 1);
        var pendingBefore = _pendingUnits;
        _pendingUnits += 2L * capacity;

        try
        {
            var sequenceMapping = _row.FindProperty("Sequence")!.GetRelationalTypeMapping();
            var first = _sequence;
            var columns = Columns();
            var columnSql = string.Join(", ", columns.Select(Quote));

            if (IdentityKeyed)
            {
                var parameters = new List<MySqlGraphParameter>(ScopeParameters());
                var rows = IdentityRows(keys.Span, sequenceMapping, parameters);

                // WHY: A no-op duplicate update preserves the first attempt's Sequence
                // without suppressing other errors.
                await ExecuteBatchCommandAsync(
                        $$"""
                        INSERT INTO {{NextTable}} ({{columnSql}}) VALUES {{string.Join(", ", rows)}}
                         ON DUPLICATE KEY UPDATE {{Quote("Sequence")}} = {{Quote("Sequence")}}
                        """,
                        parameters,
                        cancellationToken)
                    .ConfigureAwait(false);

                parameters.Clear();
                Array.Clear(rows);
            }
            else
            {
                await AppendReferenceCandidatesAsync(keys, columnSql, sequenceMapping, cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: The bounded reservation covers staging+Next first, then Visited+Next after staging is released.
            var (rangeParameters, range, join) = AddedRange(columns, sequenceMapping, first);

            var removed = 0;
            await ExecuteBatchCommandAsync(
                    $$"""
                    DELETE {{Quote("n")}} FROM {{NextTable}} AS {{Quote("n")}} INNER JOIN {{VisitedTable}}
                     AS {{Quote("v")}} ON {{join}} WHERE {{range}}
                    """,
                    rangeParameters,
                    cancellationToken,
                    affected =>
                    {
                        if (affected < 0
                            || affected > capacity)
                        {
                            throw new InvalidOperationException(
                                "Native workset deletion returned an impossible count.");
                        }

                        removed = affected;
                        _pendingUnits -= removed;
                        Session.Execution.Release(removed);
                    })
                .ConfigureAwait(false);

            var inserted = 0;
            await ExecuteBatchCommandAsync(
                    $$"""
                    INSERT INTO {{VisitedTable}} ({{columnSql}}) SELECT {{
                        string.Join(", ", columns.Select(name => Column(name, "n")))
                    }} FROM {{NextTable}} AS
                     {{Quote("n")}} WHERE {{range}}
                    """,
                    rangeParameters,
                    cancellationToken,
                    affected =>
                    {
                        if (affected < 0
                            || affected > capacity - removed)
                        {
                            throw new InvalidOperationException(
                                "Native workset insertion returned an impossible count.");
                        }

                        inserted = affected;
                        _nextCount += inserted;
                        _visitedCount += inserted;
                        _pendingUnits -= 2L * inserted;
                    })
                .ConfigureAwait(false);

            var unused = _pendingUnits - pendingBefore;
            _pendingUnits = pendingBefore;
            Session.Execution.Release(unused);
            Session.Validate(cancellationToken);

            return inserted;
        }
        catch
        {
            // WHY: Unknown native completion keeps its worst-case row ownership reserved until actual cleanup.
            _failed = true;

            throw;
        }
        finally
        {
            Session.Execution.Release(1);
        }
    }

    private async ValueTask<int> ExecuteBatchCommandAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken,
        Action<int>? observe = null
    )
    {
        Session.Validate(cancellationToken);
        var (command, values) = MySqlGraphCommand.Create(Session, sql, parameters);
        var affected = await command
            .ExecuteNonQueryAsync(values, cancellationToken)
            .ConfigureAwait(false);

        observe?.Invoke(affected);
        Session.ReadScope.Validate();

        // WHY: Any native warning makes an exact private-state transition unproved, including under non-strict SQL.
        var (warnings, warningValues) = MySqlGraphCommand.Create(Session, "SHOW COUNT(*) WARNINGS");
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await warnings
                .ExecuteReaderAsync(warningValues, cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.DbDataReader.GetInt64(0) != 0)
            {
                throw new InvalidOperationException("A native workset command returned warnings or no warning proof.");
            }
        }
        catch (Exception original)
        {
            failure = original;
        }

        // WHY: Losing the failed warning observation would hide why the preceding state transition is unproved.
        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Session.ReadScope.Validate();

        return affected;
    }
}
