namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphRelationalDbMutationInputStage
{
    private async Task EnsureTableAsync(
        CancellationToken cancellationToken,
        bool projected = false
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

        // WHY: A native projection has no CLR position. For a finite CLR source we already know
        // every position and must not infer it from the order of generated keys in a multi-row INSERT.
        fields[0] = projected
            ? _workspace.InputOrdinalSql(_ordinal, _integer.StoreType)
            : $$"""{{_ordinal}} {{_integer.StoreType}} NOT NULL PRIMARY KEY""";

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
            while (completed < _direct.Count)
            {
                // WHY: Leave headroom for the provider's parameter limit, including wide mapped keys.
                var capacity = Math.Max(1, 960 / _columns.Count);
                var count = Math.Min(capacity, _direct.Count - completed);

                if (Execution.RemainingRetainedRecords is { } remaining)
                {
                    count = (int)Math.Min(count, Math.Max(1, remaining));
                }

                if (count == 1)
                {
                    _ = await InsertAsync(_direct[completed].Values, cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await InsertPageAsync(completed, count, cancellationToken)
                        .ConfigureAwait(false);
                }

                for (var index = completed; index < completed + count; index++)
                {
                    Array.Clear(_direct[index].Values);
                }

                var records = count * (_columns.Count + 1L);
                Execution.Release(records);
                _directRetained -= records;
                completed += count;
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

    private async Task InsertPageAsync(
        int offset,
        int count,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        Execution.Retain(count);
        _databaseRetained = checked(_databaseRetained + count);
        DbCommand? command = null;
        Exception? failure = null;

        try
        {
            command = _lease.CreateCommand(string.Empty, cancellationToken);
            var tuples = new StringBuilder();

            for (var row = 0; row < count; row++)
            {
                var captured = _direct[offset + row];
                tuples.Append(
                    row == 0
                        ? "("
                        : ", (");

                tuples.Append(checked(captured.Ordinal + 1).ToString(CultureInfo.InvariantCulture));

                for (var column = 0; column < _columns.Count; column++)
                {
                    var name = "dg_input_" + command.Parameters.Count.ToString(CultureInfo.InvariantCulture);
                    var slot = _sql.GenerateParameterName(name);
                    tuples
                        .Append(", ")
                        .Append(slot);

                    command.Parameters.Add(
                        _columns[column]
                            .Mapping
                            .CreateParameter(command, slot, captured.Values[column], true));
                }

                tuples.Append(')');
            }

            command.CommandText = $$"""
                INSERT INTO {{_table}} ({{_ordinal}}, {{_names}}) VALUES {{tuples}}
                """;

            var inserted = await command
                .ExecuteNonQueryAsync(cancellationToken)
                .ConfigureAwait(false);

            if (inserted == -1)
            {
                // WHY: SQL Server NOCOUNT can omit affected counts. The stage is private, append-only
                // and keyed by the exact input position, so its complete cardinality is authoritative.
                command.Parameters.Clear();
                command.CommandText = _workspace.CountInputSql(_table);
                var total = await command
                    .ExecuteScalarAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (Convert.ToInt64(total, CultureInfo.InvariantCulture) != _databaseRetained)
                {
                    throw Invalid("A staged page did not preserve the complete native input.");
                }
            }
            else if (inserted != count)
            {
                throw Invalid("A staged page did not preserve the complete native input.");
            }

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
        var columns = new string[_columns.Count + 1];
        var slots = new string[_columns.Count + 1];
        columns[^1] = _ordinal;
        slots[^1] = _databaseRetained.ToString(CultureInfo.InvariantCulture);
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

            if (ordinal != _databaseRetained)
            {
                throw Invalid("The input stage returned a different ordinal than the captured position.");
            }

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
