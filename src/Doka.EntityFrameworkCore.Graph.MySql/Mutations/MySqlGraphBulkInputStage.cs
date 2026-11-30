namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Completes finite input before authoritative effects, spilling typed scalars to native storage.</summary>
internal sealed class MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
    : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    private const int DirectInputLimit = 128;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly List<object?[]> _direct = [];
    private readonly bool _references;
    private readonly GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> _request;
    private MySqlGraphWorksetContext _context;
    private bool _disposed;
    private long _lastNativeOrdinal;
    private long _nextReadPosition;
    private MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>? _outputs;
    private long _retained;
    private MySqlGraphTemporaryWorkspace.Table? _table;
    private MySqlGraphTemporaryWorkspace? _workspace;

    internal MySqlGraphBulkInputStage(
        MySqlGraphMutationScope frame,
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    )
    {
        Frame = frame;
        _request = request;
        _references = references;
        Layout = new MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            request,
            references);
    }

    internal MySqlGraphMutationScope Frame { get; }
    internal GraphExecutionScope Execution => Frame.Execution;
    internal MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> Layout { get; }
    internal long Count { get; private set; }

    /// <summary>Gets whether a returned scalar array is newly read rather than borrowed from direct capture.</summary>
    internal bool ReadsNativeSnapshots => _table is not null;

    internal MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey> Outputs => _outputs
        ?? throw Invalid("This execution did not request generated output publication.");

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        try
        {
            if (_workspace is not null)
            {
                await _workspace
                    .CleanupAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(_outputs, failure)
            .ConfigureAwait(false);

        try
        {
            Layout.ReleaseDomains();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            Execution.Release(_retained);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        _retained = 0;
        _direct.Clear();

        GraphReadCleanup.Throw(failure);
    }

    internal async ValueTask FillAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        Frame.Validate(cancellationToken);
        await Layout
            .PrepareDomainsAsync(protection, cancellationToken)
            .ConfigureAwait(false);

        _context = await MySqlGraphWorksetContext
            .BorrowAsync(
                Frame,
                _request.Binding.HostBinding,
                cancellationToken)
            .ConfigureAwait(false);

        if (_request.Binding.Options.Algorithms?.MutationComparison?.InputCapture
            is GraphInputCaptureStrategy.DatabaseStaging)
        {
            await EnsureTableAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        if (_references)
        {
            _outputs = await MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>
                .OpenAsync(
                    _request.Binding,
                    Frame,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        if (_request.Query is { } query)
        {
            await EnsureTableAsync(cancellationToken)
                .ConfigureAwait(false);

            DbCommand? prepared = null;
            Exception? sourceFailure = null;

            try
            {
                var projected = QualifiedProjection(query);

                GraphRelationalInputProjectionLayout projection;

                using (var capture = new GraphRelationalInputProjectionCapture(Frame.Lease.Context))
                {
                    prepared = projected.CreateDbCommand();
                    projection = capture.Require(Layout.Count);
                }

                Count = await CopyProjectedAsync(projection, prepared, cancellationToken)
                    .ConfigureAwait(false);

                if (Count < 0)
                {
                    throw Invalid("A typed source copy returned an invalid native input count.");
                }

                Execution.Retain(Count);
                _retained += Count;
            }
            catch (Exception primary)
            {
                sourceFailure = primary;
            }

            sourceFailure = await MySqlGraphMutationCleanup
                .DisposeAsync(Frame.Boundary, prepared, sourceFailure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(sourceFailure);

            return;
        }

        Exception? failure = null;

        if (_request.Source is { } source)
        {
            IEnumerator<TInput>? enumerator = null;

            try
            {
                enumerator = source.GetEnumerator();

                while (enumerator.MoveNext())
                {
                    Frame.Validate(cancellationToken);
                    await AddAsync(enumerator.Current, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            var cleanup = GraphReadCleanup.Capture(enumerator, null);
            failure = cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
        }
        else if (_request.AsyncSource is { } asyncSource)
        {
            IAsyncEnumerator<TInput>? enumerator = null;

            try
            {
                enumerator = asyncSource.GetAsyncEnumerator(cancellationToken);

                while (await enumerator
                    .MoveNextAsync()
                    .ConfigureAwait(false))
                {
                    Frame.Validate(cancellationToken);
                    await AddAsync(enumerator.Current, cancellationToken)
                        .ConfigureAwait(false);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(Frame.Boundary, enumerator, failure)
                .ConfigureAwait(false);
        }
        else
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "A bulk request requires exactly one finite input source.");
        }

        GraphReadCleanup.Throw(failure);
        Frame.Validate(cancellationToken);
    }

    /// <summary>Qualifies and composes the actual Host projection without taking command or input ownership.</summary>
    private IQueryable QualifiedProjection(
        IQueryable<TInput> query
    )
    {
        if (query.Provider != Frame.Lease.Context.GetService<IAsyncQueryProvider>()
            || Frame.Lease.Context.GetService<IQueryCompilationContextFactory>()
                is not MySqlGraphPagingCompilationContextFactory { IsQualified: true })
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Projected input requires the original Host and qualified native scalar compilation pipeline.");
        }

        var projected = Layout.Project(query, preserveNativeOrdinals: true);
        projected = projected.Provider.CreateQuery(
            Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.TagWith),
                [projected.ElementType],
                projected.Expression,
                Expression.Constant(GraphRelationalInputProjection.Tag)));

        if (Execution.RemainingRetainedRecords is { } remaining and < int.MaxValue)
        {
            projected = projected.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.Take),
                    [projected.ElementType],
                    projected.Expression,
                    Expression.Constant(checked((int)remaining + 1))));
        }

        return projected;
    }

    private async ValueTask<long> CopyProjectedAsync(
        GraphRelationalInputProjectionLayout projection,
        DbCommand prepared,
        CancellationToken cancellationToken
    )
    {
        var logical = _table ?? throw Invalid("The native input has no genuinely created logical stage.");

        if (projection.IsIdentity)
        {
            return await MySqlGraphCommand
                .ExecuteBulkInputAsync(
                    Frame,
                    logical,
                    _request.Binding.HostBinding,
                    Layout.Columns,
                    Layout.Names,
                    prepared,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        var workspace = _workspace ?? throw Invalid("The native input has no live temporary workspace owner.");
        var columns = Layout.PhysicalColumns(projection);
        var physical = await workspace
            .CreateRoleAsync(
                "input"
                + Guid
                    .NewGuid()
                    .ToString("N")[..11],
                columns,
                cancellationToken)
            .ConfigureAwait(false);

        var names = new string[projection.StoreTypes.Length];

        for (var index = 0; index < names.Length; index++)
        {
            names[index] = MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
                .PhysicalColumn(index);
        }

        var captured = await MySqlGraphCommand
            .ExecuteBulkInputAsync(
                Frame,
                physical,
                _request.Binding.HostBinding,
                columns,
                string.Join(", ", names),
                prepared,
                cancellationToken)
            .ConfigureAwait(false);

        var cells = new string[projection.Ordinals.Length];

        for (var index = 0; index < cells.Length; index++)
        {
            cells[index] = MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
                .PhysicalColumn(projection.Ordinals[index]);
        }

        // WHY: A SQL subquery can be flattened and reevaluate RAND or another volatile expression.
        // Copy stored original ordinals instead, under the same native workspace and Host boundary.
        physical.RequireColumns(Frame, _request.Binding.HostBinding, columns);

        if (Frame.Lease.NativeTransaction is not MySqlTransaction transaction)
        {
            throw Invalid("The native input replay requires its original MySQL transaction.");
        }

        // WHY: MySqlCommand.DisposeAsync calls synchronous Dispose and returns a completed ValueTask.
        // Synchronous disposal performs the same cleanup without an asynchronous state transition.
        // ReSharper disable once UseAwaitUsing
        using var replay = Frame.Lease.NativeConnection.CreateCommand();
        replay.Transaction = transaction;
        replay.CommandText = $$"""
            SELECT {{string.Join(", ", cells)}} FROM {{physical.Address}} ORDER BY `ordinal`
            """;

        var copied = await MySqlGraphCommand
            .ExecuteBulkInputAsync(
                Frame,
                logical,
                _request.Binding.HostBinding,
                Layout.Columns,
                Layout.Names,
                replay,
                cancellationToken)
            .ConfigureAwait(false);

        physical.RequireColumns(Frame, _request.Binding.HostBinding, columns);

        if (copied != captured)
        {
            throw Invalid("The complete native projection capture changed multiplicity during logical replay.");
        }

        return copied;
    }

    private async ValueTask AddAsync(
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

    private async ValueTask EnsureTableAsync(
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
    private async ValueTask InsertAsync(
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

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}

/// <summary>Provides only the two native scalar columns of a requested correlation relation.</summary>

// WHY: SqlQueryRaw materializes this row from the native correlation columns.
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphBulkCorrelationRow<TCorrelation>
    where TCorrelation : notnull
{
    public long Ordinal { get; set; }
    public TCorrelation Value { get; set; } = default!;
}
