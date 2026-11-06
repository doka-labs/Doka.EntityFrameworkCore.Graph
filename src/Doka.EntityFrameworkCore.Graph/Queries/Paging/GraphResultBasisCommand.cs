namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves the first native failure while attempting every owned result-basis cleanup.</summary>
internal static class GraphResultBasisCommand
{
    internal static async ValueTask<T> RunAsync<T>(
        DbCommand command,
        Func<DbCommand, CancellationToken, ValueTask<T>> action,
        CancellationToken token
    )
    {
        T result = default!;
        Exception? failure = null;

        try
        {
            token.ThrowIfCancellationRequested();
            result = await action(command, token)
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
        CancellationToken token
    )
    {
        DbDataReader? reader = null;
        T result = default!;
        Exception? failure = null;

        try
        {
            reader = await command
                .ExecuteReaderAsync(token)
                .ConfigureAwait(false);

            result = await consume(reader, token)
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
        [EnumeratorCancellation] CancellationToken token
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
                    .ExecuteReaderAsync(token)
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
                        .ReadAsync(token)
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
        CancellationToken token
    ) =>
        ReadAsync<IReadOnlyList<DbColumn>>(
            command,
            async (reader, operationToken) =>
            {
                var columns = reader.GetColumnSchema();

                if (await reader
                    .ReadAsync(operationToken)
                    .ConfigureAwait(false))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.QualificationUndetermined,
                        "An empty result-basis domain observation unexpectedly returned a row.");
                }

                return columns;
            },
            token);
}
