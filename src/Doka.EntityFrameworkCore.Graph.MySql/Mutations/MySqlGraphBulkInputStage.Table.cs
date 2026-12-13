namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
{
    private async Task AddAsync(
        TInput input,
        CancellationToken cancellationToken
    )
    {
        Execution.AcquireTransition();
        var values = Layout.Read(input, Execution);

        if (_direct.Count == DirectInputLimit)
        {
            await EnsureTableAsync(cancellationToken)
                .ConfigureAwait(false);

            await FlushAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Once spilled, a tight retained-state budget must not require another full CLR page.
        // Transfer one input immediately when the operation cannot reserve the next buffered snapshot.
        if (_table is not null
            && Execution.RemainingRetainedRecords is not null)
        {
            await InsertAsync([values], 0, 1, cancellationToken)
                .ConfigureAwait(false);
        }
        else
        {
            Execution.Retain(Layout.Count + 1L);
            _retained += Layout.Count + 1L;
            _direct.Add(values);
        }

        Count++;
    }

    private async Task EnsureTableAsync(
        CancellationToken cancellationToken
    )
    {
        if (_table is not null)
        {
            return;
        }

        _workspace = new MySqlGraphTemporaryWorkspace(_context);
        _table = await _workspace
            .CreateRoleAsync(
                "bulk"
                + Guid
                    .NewGuid()
                    .ToString("N")[..12],
                Layout.Columns,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async Task FlushAsync(
        CancellationToken cancellationToken
    )
    {
        var offset = 0;

        while (offset < _direct.Count)
        {
            var count = Layout.PageSize(_direct, offset, Execution.RemainingRetainedRecords);
            await InsertAsync(_direct, offset, count, cancellationToken)
                .ConfigureAwait(false);

            var released = count * (Layout.Count + 1L);

            for (var index = offset; index < offset + count; index++)
            {
                _direct[index] = [];
            }

            Execution.Release(released);
            _retained -= released;
            offset += count;
        }

        _direct.Clear();
    }

    // WHY: Staging transports heterogeneous EF-mapped scalar cells with their original type mappings.
    private async Task InsertAsync(
        IReadOnlyList<object?[]> rows,
        int offset,
        int count,
        CancellationToken cancellationToken
    )
    {
        var table = _table ?? throw new InvalidOperationException("The typed input stage is not created.");
        table.RequireColumns(Frame, _request.Binding.HostBinding, Layout.Columns);
        Execution.Retain(count);
        _retained += count;
        var parameters = new MySqlGraphParameter[checked(count * Layout.Count)];
        var tuples = Layout.Bind(rows, offset, count, parameters);
        var inserted = await _context
            .ExecuteAsync(
                $$"""
                INSERT INTO {{table.Address}} ({{Layout.Names}}) VALUES {{tuples}}
                """,
                parameters,
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (inserted != count)
        {
            throw Invalid("The typed input stage did not retain the complete input page.");
        }
    }

    internal async ValueTask<IQueryable<GraphBulkCorrelationRow<TCorrelation>>> CorrelationsAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The native correlation column, including its binary string domain and decimal
        // precision, is part of query composition. Parameter-only UNION rows do not preserve it.
        await EnsureTableAsync(cancellationToken)
            .ConfigureAwait(false);

        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        var table = _table ?? throw Invalid("The native correlation relation has no actual input table.");
        table.RequireColumns(Frame, _request.Binding.HostBinding, Layout.Columns);
        var sql = $$"""
            SELECT (`ordinal` - 1) AS `Ordinal`, {{Layout.CorrelationColumn}} AS `Value`
             FROM {{table.Address}}
            """;

        return Frame.Lease.Context.Database.SqlQueryRaw<GraphBulkCorrelationRow<TCorrelation>>(sql);
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal async ValueTask<GraphRelationalMutationInputRow> ReadAsync(
        long position,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Frame.Validate(cancellationToken);

        if (position != _nextReadPosition)
        {
            throw Invalid("A complete native input cursor must consume its captured rows exactly once in order.");
        }

        if (_table is null)
        {
            _nextReadPosition++;

            return new GraphRelationalMutationInputRow(position, _direct[checked((int)position)]);
        }

        if (_page.Count == 0)
        {
            await ReadPageAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        _nextReadPosition++;
        var row = _page.Dequeue();

        if (_page.Count != 0)
        {
            var released = Layout.Count + 2L;
            Execution.Release(released);
            _retained -= released;
        }

        return row;
    }

    private async Task ReadPageAsync(
        CancellationToken cancellationToken
    )
    {
        var table = _table ?? throw Invalid("Native paging requires the captured input table.");
        table.RequireColumns(Frame, _request.Binding.HostBinding, Layout.Columns);

        // WHY: A prefetched row is retained until ownership moves to the consuming mutation. Avoid
        // speculative read-ahead under explicit execution budgets, including bounded generated batches.
        var maximum = Execution.RemainingRetainedRecords is null && Execution.RemainingTransitions is null
            ? DirectInputLimit
            : 1;

        var capacity = (int)Math.Min(Count - _nextReadPosition, maximum);
        var reservation = (capacity - 1) * (Layout.Count + 2L);
        Execution.Retain(reservation);
        _retained += reservation;
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var actual = await MySqlGraphCommand
                .ReadMappedNativeAsync(
                    Frame,
                    $$"""
                    SELECT `ordinal`, {{Layout.Names}} FROM {{table.Address}}
                    WHERE `ordinal` > {{_lastNativeOrdinal.ToString(CultureInfo.InvariantCulture)}}
                    ORDER BY `ordinal` LIMIT {{capacity.ToString(CultureInfo.InvariantCulture)}}
                    """,
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = actual.Reader;
            var native = actual.NativeReader
                ?? throw Invalid("The typed input stage has no genuine nonsuppressed native reader.");

            while (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                Frame.Validate(cancellationToken);
                Execution.AcquireTransition();
                var ordinal = native.GetInt64(0);

                // WHY: Native AUTO_INCREMENT may have a non-unit stride. Only actual assigned
                // ordinals can correlate inputs with generated references.
                if (ordinal <= _lastNativeOrdinal
                    || _page.Count == capacity)
                {
                    throw Invalid("A captured native input page exceeded its ordered bounds.");
                }

                _page.Enqueue(new GraphRelationalMutationInputRow(ordinal - 1, Layout.ReadNative(native)));
                _lastNativeOrdinal = ordinal;
            }

            if (_page.Count != capacity)
            {
                throw Invalid("A complete typed input ordinal disappeared before application.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        // WHY: Close the genuine native reader before any mutation uses this same connection.
        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Frame.Validate(cancellationToken);
    }
}
