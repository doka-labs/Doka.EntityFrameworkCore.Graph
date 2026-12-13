namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
internal sealed partial class MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal async Task FillAsync(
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

        if (_table is not null)
        {
            await FlushAsync(cancellationToken)
                .ConfigureAwait(false);
        }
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
}
