namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphNodeIndexReadOperation
{
    /// <summary>Maps a native cursor in its caller-owned session while preserving execution failures.</summary>
    internal static async IAsyncEnumerable<TResult> ReadInSessionAsync<TSource, TResult>(
        GraphRelationalReadSession session,
        GraphExecutionScope execution,
        Func<CancellationToken, IAsyncEnumerable<TSource>> source,
        Func<TSource, TResult> map,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(execution);
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(map);
        IAsyncEnumerator<TSource>? reader = null;
        Exception? failure = null;
        var cursorRetained = false;
        var rowRetained = false;

        try
        {
            try
            {
                session.Validate(execution, cancellationToken);
                execution.Retain(1, GraphRetainedRole.SourceCursor);
                cursorRetained = true;
                reader = source(cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            while (failure is null)
            {
                if (rowRetained)
                {
                    failure = GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.ProjectionRow);
                    rowRetained = false;

                    if (failure is not null)
                    {
                        break;
                    }
                }

                GraphValue<TResult> current = default;

                try
                {
                    session.Validate(execution, cancellationToken);
                    var cursor = reader ?? throw new InvalidOperationException("The native index cursor is missing.");

                    if (!await cursor
                        .MoveNextAsync()
                        .ConfigureAwait(false))
                    {
                        break;
                    }

                    execution.Retain(1, GraphRetainedRole.ProjectionRow);
                    rowRetained = true;
                    current = GraphValue.Specified(map(cursor.Current));
                    session.Validate(execution, cancellationToken);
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
            // WHY: This adapter owns the cursor and its current projection, while its caller owns the native session.
            failure = await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false);

            if (rowRetained)
            {
                failure = GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.ProjectionRow);
            }

            if (cursorRetained)
            {
                failure = GraphReadCleanup.Release(execution, 1, failure, GraphRetainedRole.SourceCursor);
            }

            GraphReadCleanup.Throw(failure);
        }
    }
}
