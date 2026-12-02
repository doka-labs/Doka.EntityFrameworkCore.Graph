namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationInputStage
{
    private async Task EnsureTableAsync(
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

    private async Task CreateOwnedTableAsync(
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

    private async Task FlushAsync(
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
}
