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

        if (_table is null
            && _direct.Count < DirectInputLimit)
        {
            Execution.Retain(Layout.Count + 1L);
            _retained += Layout.Count + 1L;
            _direct.Add(values);
        }
        else
        {
            await EnsureTableAsync(cancellationToken)
                .ConfigureAwait(false);

            if (_direct.Count != 0)
            {
                // WHY: AddAsync walks _direct in stored order, completing each native operation before advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < _direct.Count; index++)
                {
                    await InsertAsync(_direct[index], cancellationToken)
                        .ConfigureAwait(false);
                }

                var released = _direct.Count * (Layout.Count + 1L);
                _direct.Clear();
                Execution.Release(released);
                _retained -= released;
            }

            await InsertAsync(values, cancellationToken)
                .ConfigureAwait(false);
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

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private async Task InsertAsync(
        object?[] values,
        CancellationToken cancellationToken
    )
    {
        var table = _table ?? throw new InvalidOperationException("The typed input stage is not created.");
        table.RequireColumns(Frame, _request.Binding.HostBinding, Layout.Columns);
        var slots = Enumerable
            .Range(0, Layout.Count)
            .Select(index => $$"""@input{{index.ToString(CultureInfo.InvariantCulture)}}""");

        Execution.Retain(1);
        _retained++;
        var inserted = await _context
            .ExecuteAsync(
                $$"""
                INSERT INTO {{table.Address}} ({{Layout.Names}}) VALUES ({{string.Join(", ", slots)}})
                """,
                Layout.Parameters(values),
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (inserted != 1)
        {
            throw Invalid("The typed input stage did not retain exactly one input.");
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

        if (_direct.Count != 0)
        {
            // WHY: The list is indexable; the index loop follows the loop rule for indexable collections that
            // are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _direct.Count; index++)
            {
                await InsertAsync(_direct[index], cancellationToken)
                    .ConfigureAwait(false);
            }

            var released = _direct.Count * (Layout.Count + 1L);
            _direct.Clear();
            Execution.Release(released);
            _retained -= released;
        }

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

        _table.RequireColumns(Frame, _request.Binding.HostBinding, Layout.Columns);
        RelationalDataReader? reader = null;
        object?[]? output = null;
        long ordinal = 0;
        Exception? failure = null;

        try
        {
            var actual = await MySqlGraphCommand
                .ReadMappedNativeAsync(
                    Frame,
                    $$"""
                    SELECT `ordinal`, {{Layout.Names}} FROM {{_table.Address}} WHERE `ordinal` > {{
                        _lastNativeOrdinal.ToString(CultureInfo.InvariantCulture)
                    }}
                     ORDER BY `ordinal` LIMIT 1
                    """,
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = actual.Reader;
            var native = actual.NativeReader
                ?? throw Invalid(
                    "The typed input stage has no genuine nonsuppressed native reader.");

            if (!await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A complete typed input ordinal disappeared before application.");
            }

            Execution.AcquireTransition();
            ordinal = native.GetInt64(0);

            if (ordinal <= _lastNativeOrdinal)
            {
                throw Invalid("A captured native input ordinal did not advance strictly.");
            }

            output = Layout.ReadNative(native);

            if (await native
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A typed input ordinal is not unique.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Frame.Validate(cancellationToken);
        _lastNativeOrdinal = ordinal;
        _nextReadPosition++;

        return new GraphRelationalMutationInputRow(
            checked(ordinal - 1),
            output ?? throw Invalid("The typed input stage returned no complete row."));
    }
}
