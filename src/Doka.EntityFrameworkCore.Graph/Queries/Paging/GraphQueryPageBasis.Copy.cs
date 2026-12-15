namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class GraphQueryPageBasis<TResult>
{
    /// <summary>Reads a proved repeatable Host source through its ordinary nonlocking view.</summary>
    private ValueTask<long> CopySnapshotRowsAsync(
        DbCommand source,
        string original,
        CancellationToken cancellationToken
    )
    {
        var mapping = _platform
            .Context
            .GetService<IRelationalTypeMappingSource>()
            .FindMapping(typeof(long))!;

        var prefix = "b"
            + Guid
                .NewGuid()
                .ToString("N");

        var offset = new GraphRelationalWorkspaceParameter(prefix + "skip", mapping, 0L, false).Create(source);
        var take = new GraphRelationalWorkspaceParameter(prefix + "take", mapping, 0L, false).Create(source);
        source.Parameters.Add(offset);
        source.Parameters.Add(take);
        var alias = _platform.Sql.DelimitIdentifier("snapshotSource");
        var fields = _layout.PhysicalAliases.Select(name => $$"""
            {{alias}}.{{_platform.Sql.DelimitIdentifier(name)}}
            """);

        var order = _order.Select((term, index) => $$"""
            {{alias}}.{{_platform.Sql.DelimitIdentifier(_layout.PhysicalAliases[_layout.Ordinals[index + 1]])}}{{
                (term.Descending
                    ? " DESC"
                    : " ASC")
            }}
            """);

        source.CommandText = $$"""
            SELECT {{string.Join(", ", fields)}}
            FROM (
            {{original}}
            ) AS {{alias}}
            ORDER BY {{string.Join(", ", order)}}
            LIMIT @{{prefix}}take
            OFFSET @{{prefix}}skip
            """;

        var valuesSql = string.Join(
            ", ",
            Enumerable
                .Range(0, _layout.Mappings.Length)
                .Select(index => $$"""@v{{index.ToString(CultureInfo.InvariantCulture)}}"""));

        var insert = _platform.Command(
            $$"""
            INSERT INTO {{_address}}
            ({{string.Join(", ", Enumerable.Range(0, _layout.Mappings.Length).Select(Column))}})
            VALUES ({{valuesSql}})
            """);

        return GraphResultBasisCommand.RunAsync(
            insert,
            (command, operationCancellationToken) => CopySnapshotRowsCoreAsync(
                command,
                source,
                offset,
                take,
                operationCancellationToken),
            cancellationToken);
    }

    private async ValueTask<long> CopySnapshotRowsCoreAsync(
        DbCommand insert,
        DbCommand source,
        DbParameter offset,
        DbParameter take,
        CancellationToken cancellationToken
    )
    {
        long copied = 0;
        var prepared = false;

        while (true)
        {
            _platform.Validate(cancellationToken);
            var capacity = SnapshotCapacity();

            offset.Value = copied;
            take.Value = (long)Math.Max(1, capacity);
            var rows = await ReadSnapshotBatchAsync(source, capacity, cancellationToken)
                .ConfigureAwait(false);

            if (rows.Count == 0)
            {
                return copied;
            }

            long buffered = rows.Count;
            Exception? failure = null;

            try
            {
                // WHY: The native reader is closed before writing through this same borrowed connection.
                for (var index = 0; index < rows.Count; index++)
                {
                    var retained = checked(_retained + 1);
                    _platform.Execution.Retain(2);
                    _retained = retained;
                    Exception? writeFailure = null;

                    try
                    {
                        BindSnapshotRow(
                            insert,
                            rows[index]
                            ?? throw new InvalidOperationException("A result-basis source row was already consumed."));

                        if (!prepared)
                        {
                            await insert
                                .PrepareAsync(cancellationToken)
                                .ConfigureAwait(false);

                            prepared = true;
                        }

                        await CompleteAsync(insert, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    catch (Exception primary)
                    {
                        writeFailure = primary;
                    }

                    GraphReadCleanup.Throw(EndSnapshotWrite(insert, writeFailure));
                    copied = checked(copied + 1);
                    rows[index] = null;
                    _platform.Execution.Release(1);
                    buffered--;
                    _platform.Validate(cancellationToken);
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = GraphReadCleanup.Release(_platform.Execution, buffered, failure);
            rows.Clear();
            GraphReadCleanup.Throw(failure);
        }
    }

    private int SnapshotCapacity()
    {
        var capacity = 128;

        if (_platform.Execution.RemainingRetainedRecords is { } remaining)
        {
            // WHY: Model buffer, native parameter transport and stored DB row coexist.
            capacity = (int)Math.Min(capacity, Math.Max(0, remaining - 2));
        }

        return capacity;
    }

    // WHY: Row cells carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private void BindSnapshotRow(
        DbCommand insert,
        object?[] row
    )
    {
        for (var cell = 0; cell < _layout.Mappings.Length; cell++)
        {
            var name = "v" + cell.ToString(CultureInfo.InvariantCulture);
            insert.Parameters.Add(
                new GraphRelationalWorkspaceParameter(name, _layout.Mappings[cell], row[cell], true).Create(insert));
        }
    }

    /// <summary>Clears the row's parameters and releases its transport record, combining any failure.</summary>
    private Exception? EndSnapshotWrite(
        DbCommand insert,
        Exception? writeFailure
    )
    {
        try
        {
            insert.Parameters.Clear();
        }
        catch (Exception cleanup)
        {
            writeFailure = GraphReadCleanup.Combine(writeFailure, cleanup);
        }

        return GraphReadCleanup.Release(_platform.Execution, 1, writeFailure);
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private async ValueTask<List<object?[]?>> ReadSnapshotBatchAsync(
        DbCommand source,
        int capacity,
        CancellationToken cancellationToken
    )
    {
        var rows = new List<object?[]?>(Math.Max(1, capacity));
        long retained = 0;
        Exception? failure = null;

        try
        {
            _ = await GraphResultBasisCommand
                .ReadAsync(
                    source,
                    async (reader, operationCancellationToken) =>
                    {
                        while (await reader
                            .ReadAsync(operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            _platform.Validate(operationCancellationToken);

                            if (capacity == 0)
                            {
                                throw _platform.Execution.CreateBudgetExceededException(
                                    GraphBudgetKind.RetainedSearchStates);
                            }

                            _platform.Execution.Retain(1);
                            retained++;
                            var values = new object?[_layout.Mappings.Length];

                            for (var index = 0; index < values.Length; index++)
                            {
                                values[index] = GraphRelationalMappedReader.ReadValue(
                                    reader,
                                    index,
                                    _layout.Mappings[index]);
                            }

                            rows.Add(values);
                        }

                        return true;
                    },
                    cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        if (failure is not null)
        {
            failure = GraphReadCleanup.Release(_platform.Execution, retained, failure);
            GraphReadCleanup.Throw(failure);
        }

        return rows;
    }
}
