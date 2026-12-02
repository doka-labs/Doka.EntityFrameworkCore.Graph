namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Preserves the first native failure while attempting every owned result-basis cleanup.</summary>
internal static class GraphResultBasisCommand
{
    internal static async ValueTask<T> RunAsync<T>(
        DbCommand command,
        Func<DbCommand, CancellationToken, ValueTask<T>> action,
        CancellationToken cancellationToken
    )
    {
        T result = default!;
        Exception? failure = null;

        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            result = await action(command, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(command, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result;
    }

    /// <summary>Executes mandatory DROP cleanup without observing the forward operation's cancellation.</summary>
    internal static async ValueTask<T> RunCleanupAsync<T>(
        DbCommand command,
        Func<DbCommand, ValueTask<T>> cleanup
    )
    {
        T result = default!;
        Exception? failure = null;

        try
        {
            result = await cleanup(command)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        // WHY: Forward execution and mandatory cleanup have distinct cancellation contracts,
        // but both use the same failure-preserving command disposal authority.
        failure = await GraphReadCleanup
            .CaptureAsync(command, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result;
    }

    internal static async ValueTask<T> ReadAsync<T>(
        DbCommand command,
        Func<DbDataReader, CancellationToken, ValueTask<T>> consume,
        CancellationToken cancellationToken
    )
    {
        DbDataReader? reader = null;
        T result = default!;
        Exception? failure = null;

        try
        {
            reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            result = await consume(reader, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result;
    }

    /// <summary>Owns streaming command/reader cleanup, including first-read, row-shaping and EOF failures.</summary>
    internal static async IAsyncEnumerable<T> StreamAsync<T>(
        Func<DbCommand> create,
        Action<DbCommand> configure,
        Func<DbDataReader, T> project,
        Action validate,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        DbCommand? command = null;
        DbDataReader? reader = null;
        Exception? failure = null;

        try
        {
            try
            {
                validate();
                command = create();
                configure(command);
                reader = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            GraphReadCleanup.Throw(failure);

            while (true)
            {
                T value = default!;
                var available = false;

                try
                {
                    available = await reader!
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false);

                    validate();

                    if (available)
                    {
                        value = project(reader);
                    }
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                GraphReadCleanup.Throw(failure);

                if (!available)
                {
                    break;
                }

                yield return value;
            }
        }
        finally
        {
            failure = await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false);

            failure = await GraphReadCleanup
                .CaptureAsync(command, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
        }
    }

    internal static ValueTask<IReadOnlyList<DbColumn>> EmptySchemaAsync(
        DbCommand command,
        CancellationToken cancellationToken
    ) => ReadAsync<IReadOnlyList<DbColumn>>(
        command,
        async (reader, operationCancellationToken) =>
        {
            var columns = reader.GetColumnSchema();

            if (await reader
                .ReadAsync(operationCancellationToken)
                .ConfigureAwait(false))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "An empty result-basis domain observation unexpectedly returned a row.");
            }

            return columns;
        },
        cancellationToken);
}
