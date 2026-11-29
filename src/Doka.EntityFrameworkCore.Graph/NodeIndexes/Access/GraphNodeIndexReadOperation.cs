namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns one optional-index read session and preserves execution failures through ordered cleanup.</summary>
internal static partial class GraphNodeIndexReadOperation
{
    /// <summary>Runs one terminal under the supplied operation ledger and borrows exactly one native session.</summary>
    internal static async Task<TResult> RunAsync<TResult>(
        GraphBinding host,
        GraphRelationalReadPlatform platform,
        GraphExecutionScope execution,
        Func<GraphRelationalReadSession, CancellationToken, ValueTask<TResult>> operation,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(execution);
        ArgumentNullException.ThrowIfNull(operation);
        GraphRelationalReadSession? session = null;
        Exception? failure = null;

        // WHY: Explicit presence preserves valid null results without suppressing generic nullability.
        GraphValue<TResult> result = default;

        try
        {
            execution.Checkpoint(cancellationToken);
            session = await platform
                .OpenSessionAsync(host, execution, cancellationToken)
                .ConfigureAwait(false);

            result = GraphValue.Specified(
                await operation(session, cancellationToken)
                    .ConfigureAwait(false));

            execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(session, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        return result.Value;
    }

    /// <summary>Streams through one borrowed session, disposing the cursor before its native session.</summary>
    internal static async IAsyncEnumerable<TResult> ReadAsync<TResult>(
        GraphBinding host,
        GraphRelationalReadPlatform platform,
        GraphExecutionScope execution,
        Func<GraphRelationalReadSession, CancellationToken, IAsyncEnumerable<TResult>> open,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(platform);
        ArgumentNullException.ThrowIfNull(execution);
        ArgumentNullException.ThrowIfNull(open);
        GraphRelationalReadSession? session = null;
        IAsyncEnumerator<TResult>? reader = null;
        Exception? failure = null;

        try
        {
            try
            {
                execution.Checkpoint(cancellationToken);
                session = await platform
                    .OpenSessionAsync(host, execution, cancellationToken)
                    .ConfigureAwait(false);

                reader = open(session, cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            while (failure is null)
            {
                GraphValue<TResult> current = default;

                try
                {
                    execution.Checkpoint(cancellationToken);
                    var cursor = reader ?? throw new InvalidOperationException("The index read cursor is missing.");

                    if (!await cursor
                        .MoveNextAsync()
                        .ConfigureAwait(false))
                    {
                        break;
                    }

                    current = GraphValue.Specified(cursor.Current);
                    execution.Checkpoint(cancellationToken);
                }
                catch (Exception primary)
                {
                    failure = primary;
                }

                if (failure is not null)
                {
                    break;
                }

                yield return current.Value;
            }
        }
        finally
        {
            // WHY: Consumer disposal and cancellation cannot skip either owner or replace the originating failure.
            failure = await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false);

            failure = await GraphReadCleanup
                .CaptureAsync(session, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
        }
    }
}
