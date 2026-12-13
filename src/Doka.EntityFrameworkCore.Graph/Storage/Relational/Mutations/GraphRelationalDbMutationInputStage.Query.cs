namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationInputStage
{
    /// <inheritdoc />
    internal override async ValueTask<long> FillQueryAsync(
        IQueryable projected,
        CancellationToken cancellationToken
    )
    {
        projected = QualifiedProjection(projected, cancellationToken);

        var dependencies = new GraphRelationalSourceDependencies(_lease.Context.Model, _ownsRoot);
        dependencies.Visit(projected.Expression);
        await _session
            .RequireReadViewAsync(dependencies.Entities, cancellationToken)
            .ConfigureAwait(false);

        projected = Bounded(projected);

        await EnsureTableAsync(cancellationToken, projected: true)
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

            MoveParameters(prepared, command);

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

            rows = RetainCopiedRows(actual);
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

            // WHY: The direct buffer also owns the tail of a spilled CLR input.
            await FlushAsync(cancellationToken)
                .ConfigureAwait(false);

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
}
