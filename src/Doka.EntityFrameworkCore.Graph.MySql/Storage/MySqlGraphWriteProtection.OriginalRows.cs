namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphWriteProtection
{
    private async ValueTask<NativeRow?> ReadSingleAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        bool update,
        CancellationToken cancellationToken
    )
    {
        Frame.Execution.Retain(1);
        MySqlGraphNativeProtectionRead? protectionRead = null;
        NativeRow? result = null;
        Exception? failure = null;

        try
        {
            protectionRead = await MySqlGraphNativeProtectionRead
                .OpenAsync(
                    Frame,
                    table,
                    table.Properties,
                    values,
                    null,
                    update
                        ? MySqlGraphWriterLock.Update
                        : MySqlGraphWriterLock.Share,
                    cancellationToken)
                .ConfigureAwait(false);

            var reader = protectionRead.Reader;

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                Frame.Execution.AcquireTransition();
                var row = ReadRow(reader.DbDataReader, table);

                if (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("A complete native principal address returned multiple physical rows.");
                }

                result = new NativeRow(table, row, Frame.Execution);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, protectionRead, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                await (protectionRead ?? throw Invariant("The native header protection reader is absent."))
                    .CompleteAsync(cancellationToken)
                    .ConfigureAwait(false);

                Frame.Validate(cancellationToken);
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        if (failure is not null
            || result is null)
        {
            GraphReadCleanup.Throw(ReleaseUnread(result, failure));

            return null;
        }

        return result;
    }

    // WHY: Row cells carry the CLR types of their EF Core properties; EF Core and ADO.NET exchange them as object.
    private static object?[] ReadRow(
        DbDataReader reader,
        MySqlGraphMutationTable table
    )
    {
        var row = new object?[table.Properties.Length];

        for (var index = 0; index < row.Length; index++)
        {
            row[index] = MySqlGraphValueReader.ReadValue(
                reader,
                index,
                table
                    .Properties[index]
                    .GetRelationalTypeMapping());
        }

        return row;
    }

    /// <summary>Releases a read row, or the reserved record when none was read, after a failed single read.</summary>
    private Exception? ReleaseUnread(
        NativeRow? result,
        Exception? failure
    )
    {
        if (result is null)
        {
            return MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, 1, failure);
        }

        var cleanup = GraphReadCleanup.Capture(result, null);

        return cleanup is not null
            ? MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup)
            : failure;
    }

    private ValueTask<int> InsertAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    ) => table.InsertAsync(this, values, cancellationToken);
}
