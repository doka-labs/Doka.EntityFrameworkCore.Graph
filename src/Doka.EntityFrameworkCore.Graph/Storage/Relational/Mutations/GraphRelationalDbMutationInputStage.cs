namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures finite typed inputs before graph effects with bounded memory and private native storage.</summary>
internal sealed partial class GraphRelationalDbMutationInputStage : GraphRelationalMutationInputStage
{
    private const int MaximumBufferedRows = 128;
    private readonly GraphRelationalMutationBoundary _boundary;
    private readonly IReadOnlyList<GraphRelationalMutationInputColumn> _columns;
    private readonly List<GraphRelationalMutationInputRow> _direct = [];
    private readonly RelationalTypeMapping _integer;
    private readonly GraphRelationalSessionLease _lease;
    private readonly GraphRelationalMutationDialect _mutations;
    private readonly string _names;
    private readonly string _ordinal;
    private readonly Func<Expression, bool>? _ownsRoot;
    private readonly GraphRelationalReadSession _session;
    private readonly ISqlGenerationHelper _sql;
    private readonly string _table;
    private readonly GraphRelationalWorkspaceDialect _workspace;
    private long _count;
    private bool _created;
    private bool _createdInsideMarker;
    private bool _creationAttempted;
    private long _databaseRetained;
    private long _directRetained;
    private bool _disposed;
    private bool _reading;
    private bool _sealed;

    /// <summary>Describes a lazy owner so the mutation frame can register cleanup before any native dispatch.</summary>
    internal GraphRelationalDbMutationInputStage(
        GraphRelationalSessionLease lease,
        GraphRelationalReadSession session,
        GraphRelationalWorkspaceDialect workspace,
        GraphRelationalMutationDialect mutations,
        GraphRelationalMutationBoundary boundary,
        IReadOnlyList<GraphRelationalMutationInputColumn> columns,
        Func<Expression, bool>? ownsRoot = null
    )
    {
        ArgumentNullException.ThrowIfNull(lease);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(workspace);
        ArgumentNullException.ThrowIfNull(mutations);
        ArgumentNullException.ThrowIfNull(boundary);
        ArgumentNullException.ThrowIfNull(columns);

        if (columns.Count == 0)
        {
            throw Invalid("A typed input stage requires at least one mapped scalar cell.");
        }

        _lease = lease;
        _session = session;
        _workspace = workspace;
        _mutations = mutations;
        _boundary = boundary;
        _ownsRoot = ownsRoot;
        _columns = columns;
        _sql = lease.Context.GetService<ISqlGenerationHelper>();
        _integer = lease
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(long))
            ?? throw Invalid("A native input stage requires an exact Int64 ordinal mapping.");

        _table = _sql.DelimitIdentifier(
            workspace.TemporaryName(
                "dg_input_"
                + Guid
                    .NewGuid()
                    .ToString("N")));

        _ordinal = _sql.DelimitIdentifier("ordinal");
        _names = string.Join(", ", columns.Select(column => _sql.DelimitIdentifier(column.Name)));
    }

    private GraphExecutionScope Execution => _lease.Execution;

    /// <inheritdoc />
    internal override async ValueTask ForceDatabaseAsync(
        CancellationToken cancellationToken,
        bool seal = true
    )
    {
        Validate(cancellationToken);

        if (_reading)
        {
            throw Invalid("A private native capture must finish before its input reader opens.");
        }

        await EnsureTableAsync(cancellationToken)
            .ConfigureAwait(false);

        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        _sealed |= seal;
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    /// <inheritdoc />
    internal override async ValueTask AppendAsync(
        object?[] values,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_sealed || values.Length != _columns.Count)
        {
            throw Invalid("A typed input append requires its open complete scalar layout.");
        }

        var records = values.Length + 1L;

        if (!_created
            && _direct.Count < MaximumBufferedRows
            && (Execution.RemainingRetainedRecords is not { } remaining || remaining >= records + 1))
        {
            Execution.Retain(records);

            try
            {
                var snapshot = new object?[values.Length];

                for (var index = 0; index < snapshot.Length; index++)
                {
                    snapshot[index] = GraphHostProofValueSnapshots.Snapshot(
                        _columns[index].Mapping.Comparer,
                        values[index]);
                }

                _direct.Add(new GraphRelationalMutationInputRow(_count, snapshot));
                _directRetained += records;
            }
            catch
            {
                Execution.Release(records);

                throw;
            }
        }
        else
        {
            await EnsureTableAsync(cancellationToken)
                .ConfigureAwait(false);

            await FlushAsync(cancellationToken)
                .ConfigureAwait(false);

            _ = await InsertAsync(values, cancellationToken)
                .ConfigureAwait(false);
        }

        _count = checked(_count + 1);
    }

    /// <inheritdoc />
    internal override async ValueTask<long> FillQueryAsync(
        IQueryable projected,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_sealed
            || _count != 0
            || projected.Provider
            != _lease.Context.GetService<
                IAsyncQueryProvider>())
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Projected input requires the same actual Host query provider and an empty native stage.");
        }

        if (!GraphRelationalInputProjection.IsCarrier(projected.ElementType)
            || _lease.Context.GetService<IQueryCompilationContextFactory>()
                is not GraphRelationalPagingCompilationContextFactory { IsQualified: true })
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "Projected input requires the qualified native scalar-projection compilation pipeline.");
        }

        // WHY: EF can deduplicate repeated fields and constants. Its actual shaper, rather than
        // the number of logical cells, determines their native ordinals before INSERT SELECT.
        projected = projected.Provider.CreateQuery(
            Expression.Call(
                typeof(EntityFrameworkQueryableExtensions),
                nameof(EntityFrameworkQueryableExtensions.TagWith),
                [projected.ElementType],
                projected.Expression,
                Expression.Constant(GraphRelationalInputProjection.Tag)));

        var dependencies = new GraphRelationalSourceDependencies(_lease.Context.Model, _ownsRoot);
        dependencies.Visit(projected.Expression);
        await _session
            .RequireReadViewAsync(dependencies.Entities, cancellationToken)
            .ConfigureAwait(false);

        var maximum = Execution.RemainingRetainedRecords;

        if (Execution.RemainingTransitions is { } work)
        {
            maximum = maximum is { } retained
                ? Math.Min(retained, work)
                : work;
        }

        if (maximum is >= 0 and < int.MaxValue)
        {
            projected = projected.Provider.CreateQuery(
                Expression.Call(
                    typeof(Queryable),
                    nameof(Queryable.Take),
                    [projected.ElementType],
                    projected.Expression,
                    Expression.Constant((int)maximum.Value + 1)));
        }

        await EnsureTableAsync(cancellationToken)
            .ConfigureAwait(false);

        DbCommand? prepared = null;
        DbCommand? command = null;
        DbCommand? count = null;
        DbDataReader? copied = null;
        Exception? failure = null;
        long rows = 0;

        try
        {
            GraphRelationalInputProjectionLayout layout;

            using (var capture = new GraphRelationalInputProjectionCapture(_lease.Context))
            {
                prepared = projected.CreateDbCommand();
                layout = capture.Require(_columns.Count);
            }

            command = _lease.CreateCommand(string.Empty, cancellationToken);

            if (prepared.CommandType is not CommandType.Text
                || prepared.GetType() != command.GetType()
                || !ReferenceEquals(prepared.Connection, _lease.NativeConnection)
                || !ReferenceEquals(prepared.Transaction, _lease.NativeTransaction))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The projected input did not prepare the original native command and transaction.");
            }

            // WHY: Moving the genuine parameters preserves provider-specific types, converters and facets.
            // Recreating them from DbType or interpolating values would lose the prepared native envelope.
            while (prepared.Parameters.Count != 0)
            {
                var parameter = prepared.Parameters[0];

                if (parameter.Direction is not ParameterDirection.Input)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "A projected input requires ordinary native input parameters.");
                }

                prepared.Parameters.RemoveAt(0);
                command.Parameters.Add(parameter);
            }

            command.CommandText = await ProjectionCopySqlAsync(layout, prepared.CommandText, cancellationToken)
                .ConfigureAwait(false);

            // WHY: A source copy can exceed Int32 affected counts. Do not consume RecordsAffected;
            // the actual native Int64 count is read from the completed private relation below.
            copied = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            if (await copied
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A projected input copy unexpectedly returned a row instead of completing.");
            }

            var completedCopy = copied;
            copied = null;
            GraphReadCleanup.Throw(
                await GraphReadCleanup
                    .CaptureAsync(completedCopy, null)
                    .ConfigureAwait(false));

            Validate(cancellationToken);
            await CompleteProjectionCopyAsync(layout, cancellationToken)
                .ConfigureAwait(false);

            count = _lease.CreateCommand(_workspace.CountInputSql(_table), cancellationToken);
            var actual = await count
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);

            rows = actual is not null and not DBNull
                ? Convert.ToInt64(actual, CultureInfo.InvariantCulture)
                : throw Invalid("A projected input returned no actual native row count.");

            if (rows < 0)
            {
                throw Invalid("A projected input returned a negative native row count.");
            }

            Execution.Retain(rows);
            _databaseRetained = checked(_databaseRetained + rows);
            _count = rows;

            if (Execution.RemainingTransitions is { } available
                && rows > available)
            {
                throw Execution.CreateBudgetExceededException(GraphBudgetKind.ExaminedTransitions);
            }

            Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(copied, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(count, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(command, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(prepared, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return rows;
    }

    /// <inheritdoc />
    internal override async IAsyncEnumerable<GraphRelationalMutationInputRow> ReadAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_reading)
        {
            throw new InvalidOperationException("Await the current bounded input reader before opening another.");
        }

        _reading = true;
        _sealed = true;

        try
        {
            if (_count == 0)
            {
                yield break;
            }

            if (!_created)
            {
                // WHY: Yield indexed direct rows only after validating the current execution and cancellation state.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < _direct.Count; index++)
                {
                    Validate(cancellationToken);

                    yield return _direct[index];
                }

                yield break;
            }

            long after = 0;
            long emitted = 0;

            while (true)
            {
                using var page = await ReadPageAsync(after, cancellationToken)
                    .ConfigureAwait(false);

                if (page.Rows.Count == 0)
                {
                    break;
                }

                // WHY: ReadPageAsync closes the genuine native reader before yielding. A consumer may
                // now mutate Host tables on this connection without overlapping an EF or ADO reader.
                // Validate indexed page rows in order before advancing the input ordinal.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < page.Rows.Count; index++)
                {
                    Validate(cancellationToken);
                    var row = page.Rows[index];
                    var actualOrdinal = checked(row.Ordinal + 1);

                    if (actualOrdinal <= after)
                    {
                        throw Invalid("The native input ordinal did not advance strictly.");
                    }

                    after = actualOrdinal;
                    emitted = checked(emitted + 1);

                    yield return row;
                }

                if (emitted >= _count)
                {
                    break;
                }
            }

            if (emitted != _count)
            {
                throw Invalid("A complete native input row disappeared before application.");
            }
        }
        finally
        {
            _reading = false;
        }
    }

    /// <inheritdoc />
    internal override async ValueTask<IQueryable<GraphBulkCorrelationRow<TCorrelation>>>
        CorrelationsAsync<TCorrelation>(
            int columnOrdinal,
            CancellationToken cancellationToken
        )
    {
        Validate(cancellationToken);

        if ((uint)columnOrdinal >= (uint)_columns.Count
            || _columns[columnOrdinal].Mapping.ClrType
            != typeof(TCorrelation)
            || _reading)
        {
            throw Invalid("A correlation relation requires its exact requested typed staging column.");
        }

        // WHY: A queryable correlation must retain the declared native type/precision/collation.
        // A parameter-only UNION changes those domains even when its CLR values look identical.
        await EnsureTableAsync(cancellationToken)
            .ConfigureAwait(false);

        await FlushAsync(cancellationToken)
            .ConfigureAwait(false);

        _sealed = true;
        var text = $$"""
            SELECT ({{_ordinal}} - 1) AS {{_sql.DelimitIdentifier("Ordinal")}},
            {{_sql.DelimitIdentifier(_columns[columnOrdinal].Name)}} AS {{_sql.DelimitIdentifier("Value")}}
            FROM {{_table}}
            """;

        return _lease.Context.Database.SqlQueryRaw<GraphBulkCorrelationRow<TCorrelation>>(text);
    }

    private async ValueTask EnsureTableAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_created)
        {
            return;
        }

        if (_creationAttempted)
        {
            throw Invalid("A private input table cannot retry an uncertain creation.");
        }

        var fields = new string[_columns.Count + 1];
        fields[0] = _workspace.InputOrdinalSql(_ordinal, _integer.StoreType);

        for (var index = 0; index < _columns.Count; index++)
        {
            var column = _columns[index];
            var type = column.NativeFacts is { } native
                ? $$"""
                {{_mutations.ImageColumnType(native.Value)}}{{_workspace.CollationSql(native.Value, _sql)}}
                """
                : column.Mapping.StoreType;

            // WHY: Host OLD matching must keep the source's actual codepage and equality domain,
            // including after LIVE deletion. Pure caller cells are transported but never infer Host identity.
            fields[index + 1] = $$"""{{_sql.DelimitIdentifier(column.Name)}} {{type}} NULL""";
        }

        _createdInsideMarker = _boundary is { HasQualifiedRollbackMarker: true, MarkerReleased: false };
        _creationAttempted = true;
        await CreateOwnedTableAsync(
                _workspace.CreateTemporaryTableSql(_table, string.Join(", ", fields)),
                () => _created = true,
                cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask CreateOwnedTableAsync(
        string sql,
        Action acknowledged,
        CancellationToken cancellationToken
    )
    {
        var dispatched = false;
        var owned = false;
        DbCommand? command = null;
        Exception? failure = null;

        try
        {
            command = _lease.CreateCommand(sql, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            dispatched = true;
            _ = await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);

            owned = true;
            acknowledged();

            // WHY: A successful native CREATE grants ownership before the forward checkpoint can
            // observe cancellation. An attempted command alone never authorizes dropping its address.
            Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;

            if (dispatched && !owned)
            {
                _boundary.RecordCleanup(
                    new InvalidOperationException(
                        "Private input creation has no established native ownership receipt.",
                        primary));
            }
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false));
    }

    private async ValueTask FlushAsync(
        CancellationToken cancellationToken
    )
    {
        var completed = 0;

        try
        {
            // WHY: Insert indexed direct rows sequentially and clear each retained value buffer after its write.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < _direct.Count; index++)
            {
                _ = await InsertAsync(_direct[index].Values, cancellationToken)
                    .ConfigureAwait(false);

                var records = _direct[index].Values.Length + 1L;
                Array.Clear(_direct[index].Values);
                Execution.Release(records);
                _directRetained -= records;
                completed++;
            }
        }
        finally
        {
            if (completed != 0)
            {
                _direct.RemoveRange(0, completed);
            }
        }
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private async ValueTask<long> InsertAsync(
        object?[] values,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        Execution.Retain(1);
        _databaseRetained = checked(_databaseRetained + 1);
        var columns = new string[_columns.Count];
        var slots = new string[_columns.Count];
        DbCommand? command = null;
        Exception? failure = null;
        long ordinal = 0;

        try
        {
            command = _lease.CreateCommand(string.Empty, cancellationToken);

            for (var index = 0; index < _columns.Count; index++)
            {
                columns[index] = _sql.DelimitIdentifier(_columns[index].Name);
                slots[index] = _sql.GenerateParameterName("dg_input_" + index.ToString(CultureInfo.InvariantCulture));
                command.Parameters.Add(
                    _columns[index]
                        .Mapping
                        .CreateParameter(
                            command,
                            slots[index],
                            values[index],
                            true));
            }

            command.CommandText = _mutations.InsertReturningSql(
                _table,
                columns,
                slots,
                [(_ordinal, _integer.StoreType)]);

            var reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            ordinal = await ReadOrdinalAsync(reader, cancellationToken)
                .ConfigureAwait(false);

            Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false));

        return ordinal;
    }

    /// <summary>Owns one returned scalar reader while verifying its actual assigned native ordinal.</summary>
    internal static async ValueTask<long> ReadOrdinalAsync(
        DbDataReader reader,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(reader);
        Exception? failure = null;
        long ordinal = 0;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (!await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invalid("A native input insert did not return its actual assigned ordinal.");
            }

            ordinal = reader.GetInt64(0);

            if (ordinal <= 0
                || await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("A native input insert did not return exactly one positive Int64 ordinal.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false));

        return ordinal;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private async ValueTask<InputPage> ReadPageAsync(
        long after,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var capacity = MaximumBufferedRows;

        if (Execution.RemainingRetainedRecords is { } remaining)
        {
            capacity = (int)Math.Min(capacity, Math.Max(0, (remaining - 1) / (_columns.Count + 1L)));
        }

        if (capacity == 0)
        {
            throw Execution.CreateBudgetExceededException(GraphBudgetKind.RetainedSearchStates);
        }

        var page = new InputPage(Execution, checked(capacity * (_columns.Count + 1L) + 1));

        DbCommand? command = null;
        DbDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var afterSlot = _sql.GenerateParameterName("dg_input_after");
            var takeSlot = _sql.GenerateParameterName("dg_input_take");
            command = _lease.CreateCommand(
                _workspace.ReadInputPageSql(
                    _table,
                    _names,
                    _ordinal,
                    afterSlot,
                    takeSlot),
                cancellationToken);

            command.Parameters.Add(_integer.CreateParameter(command, afterSlot, after, false));
            command.Parameters.Add(_integer.CreateParameter(command, takeSlot, (long)capacity, false));
            reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            while (await reader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                Validate(cancellationToken);
                Execution.AcquireTransition();

                if (page.Rows.Count == capacity)
                {
                    throw Invalid("A native bounded input query exceeded its reserved row capacity.");
                }

                var ordinal = reader.GetInt64(0);

                if (ordinal <= 0)
                {
                    throw Invalid("A native input page contains an invalid assigned ordinal.");
                }

                var values = new object?[_columns.Count];

                for (var index = 0; index < values.Length; index++)
                {
                    values[index] = GraphRelationalMappedReader.ReadValue(reader, index + 1, _columns[index].Mapping);
                }

                page.Rows.Add(new GraphRelationalMutationInputRow(ordinal - 1, values));
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        failure = await GraphReadCleanup
            .CaptureAsync(command, failure)
            .ConfigureAwait(false);

        if (failure is not null)
        {
            GraphReadCleanup.Throw(GraphReadCleanup.Capture(page, failure));
        }

        return page;
    }

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        _lease.Validate(Execution, cancellationToken);
    }

    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = await DisposeProjectionCopyAsync()
            .ConfigureAwait(false);

        if (_created
            && !(_createdInsideMarker
                && _boundary.MarkerRolledBack
                && _workspace.CreationRollsBackWithSavepoint))
        {
            DbCommand? command = null;

            try
            {
                // WHY: Only a completed native rollback with the matching engine profile proves
                // this post-marker object disappeared. Ordinary missing-table cleanup remains a fault.
                command = _lease.CreateCleanupCommand(
                    _workspace.DropTemporaryTableSql(_table),
                    CancellationToken.None);

                _ = await command
                    .ExecuteNonQueryAsync(CancellationToken.None)
                    .ConfigureAwait(false);

                _created = false;
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            failure = await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false);
        }

        // WHY: Clear each indexed direct-row buffer before releasing its retained-record accounting.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _direct.Count; index++)
        {
            Array.Clear(_direct[index].Values);
        }

        _direct.Clear();
        failure = GraphReadCleanup.Release(Execution, _directRetained + _databaseRetained, failure);
        _directRetained = 0;
        _databaseRetained = 0;
        GraphReadCleanup.Throw(failure);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private sealed class InputPage : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private long _retained;

        internal InputPage(
            GraphExecutionScope execution,
            long retained
        )
        {
            execution.Retain(retained);
            _execution = execution;
            _retained = retained;
        }

        internal List<GraphRelationalMutationInputRow> Rows { get; } = [];

        public void Dispose()
        {
            // WHY: Clear the indexed page buffers before releasing the page's retained-record ownership.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Rows.Count; index++)
            {
                Array.Clear(Rows[index].Values);
            }

            Rows.Clear();
            _execution.Release(_retained);
            _retained = 0;
        }
    }
}
