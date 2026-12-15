namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads one ordered index result against its bound generation and host scope.</summary>
/// <typeparam name="TResult">The explicitly selected index result.</typeparam>
/// <remarks>
/// Positions belong to this query and generation. Streaming, counting, and paging share
/// the index execution contract; they never implicitly renew or change index storage.
/// </remarks>
[PublicAPI]
public sealed partial class GraphNodeIndexQuery<TResult>
{
    private readonly Func<GraphExecutionScope, CancellationToken, IAsyncEnumerable<TResult>> _open;
    private readonly GraphQueryOptions _options;
    private readonly string _positionBinding;
    private readonly GraphNodeIndexProjectionBinding<TResult>? _projection;
    private readonly Action _validate;
    private readonly GraphNodeIndexWindow<TResult>? _window;

    internal GraphNodeIndexQuery(
        string positionBinding,
        GraphQueryOptions options,
        Action validate,
        Func<GraphExecutionScope, CancellationToken, IAsyncEnumerable<TResult>> open,
        GraphNodeIndexProjectionBinding<TResult>? projection = null,
        GraphNodeIndexWindow<TResult>? window = null
    )
    {
        _positionBinding = positionBinding;
        _options = options;
        _validate = validate;
        _open = open;
        _projection = projection;
        _window = window;
    }

    /// <summary>Streams results without materializing the complete result set.</summary>
    /// <param name="cancellationToken">Cancels execution and subsequent consumer demand.</param>
    /// <returns>Results in the index query's complete deterministic order.</returns>
    public IAsyncEnumerable<TResult> ReadAsync(
        CancellationToken cancellationToken
    ) => ReadCoreAsync(null, cancellationToken);

    // WHY: Counting a process-local index completes synchronously. Measured in Release on .NET 10.0.15,
    // ValueTask allocates 72 bytes less per completed call than Task.
    /// <summary>Counts the complete query independently of page boundaries.</summary>
    /// <param name="cancellationToken">Cancels counting.</param>
    /// <returns>The exact number of results.</returns>
    public async ValueTask<long> CountAsync(
        CancellationToken cancellationToken
    )
    {
        using var telemetry = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.IndexCount,
            _projection?.Host.Descriptor.ProviderName);

        long count = 0;
        IAsyncEnumerator<TResult>? reader = null;
        Exception? failure = null;

        try
        {
            if (_window is { } window)
            {
                _validate();
                var execution = new GraphExecutionScope(_options, cancellationToken);
                execution.Checkpoint(cancellationToken);
                var result = await window
                    .Read(new GraphPageRequest.Offset(0, 0, true), execution, cancellationToken)
                    .ConfigureAwait(false);

                count = result.TotalCount ?? throw new InvalidOperationException("The exact count was not returned.");
                _validate();
                execution.Checkpoint(cancellationToken);
                telemetry?.Complete(null);

                return count;
            }

            reader = ReadCoreAsync(null, cancellationToken)
                .GetAsyncEnumerator(cancellationToken);

            while (await reader
                .MoveNextAsync()
                .ConfigureAwait(false))
            {
                count = checked(count + 1);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        telemetry?.Complete(failure);
        GraphReadCleanup.Throw(failure);

        return count;
    }

    /// <summary>Imports a position for this exact query and retained index generation.</summary>
    /// <param name="encoded">The exported position bytes.</param>
    /// <returns>The validated position, independent of the original anchor item.</returns>
    public GraphPagePosition ImportPosition(
        ReadOnlyMemory<byte> encoded
    )
    {
        _validate();

        try
        {
            if (_window is { } window)
            {
                try
                {
                    return GraphPagePosition.Import(encoded, _positionBinding, window.Types);
                }
                catch (FormatException)
                {
                    // WHY: Published ordinal-only positions still belong to this immutable generation.
                    // Validate their separate one-component shape before falling back to sequential reads.
                }
            }

            return GraphPagePosition.Import(encoded, _positionBinding, GraphNodeIndexPositionShape.Types);
        }
        catch (FormatException failure)
        {
            throw InvalidPosition(failure);
        }
    }

    /// <summary>Returns an offset or seek page with an optional exact complete count.</summary>
    /// <param name="request">The page boundary, direction, size, and count request.</param>
    /// <param name="cancellationToken">Cancels execution and page preparation.</param>
    /// <returns>A bounded page whose positions retain this query's generation binding.</returns>
    public Task<GraphPage<TResult>> ToPageAsync(
        GraphPageRequest request,
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.IndexPage,
        _projection?.Host.Descriptor.ProviderName,
        (Query: this, Request: request),
        static (state, operationCancellationToken) => state.Query.PageCoreAsync(
            state.Request,
            operationCancellationToken),
        null,
        cancellationToken);

    private async Task<GraphPage<TResult>> PageCoreAsync(
        GraphPageRequest request,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();
        _validate();
        var execution = new GraphExecutionScope(_options, cancellationToken);
        execution.Checkpoint(cancellationToken);
        if (_window is { } window
            && request is not GraphPageRequest.Offset { Skip: > int.MaxValue }
            && request is not GraphPageRequest.Seek { Position.Values.Length: 1 })
        {
            ValidateWindowPosition(request, window);

            if (request is { Take: 0, IncludeCount: false })
            {
                return new GraphPage<TResult>([], null, []);
            }

            return await window
                .Read(request, execution, cancellationToken)
                .ConfigureAwait(false);
        }

        var boundary = Boundary(request);
        var rows = new Queue<(TResult Item, long Ordinal)>();
        long retainedRows = 0;
        long retainedSummaries = 0;
        long ordinal = 0;
        GraphPage<TResult>? page = null;
        Exception? failure = null;
        IAsyncEnumerator<TResult>? reader = null;

        try
        {
            if (request.Take != 0
                || request.IncludeCount)
            {
                // WHY: One traversal supplies both page and optional total, preserving one view and budget ledger.
                reader = ReadCoreAsync(execution, cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);

                while (await reader
                    .MoveNextAsync()
                    .ConfigureAwait(false))
                {
                    var result = reader.Current;
                    _validate();
                    execution.Checkpoint(cancellationToken);

                    if (request.Take != 0
                        && Admitted(request, boundary, ordinal)
                        && (rows.Count < request.Take
                            || request is GraphPageRequest.Seek { Direction: SeekDirection.Backward }))
                    {
                        RetainPageRow(rows, result, ordinal, request.Take, execution, ref retainedRows);
                    }

                    ordinal = checked(ordinal + 1);

                    if (!request.IncludeCount
                        && PageComplete(request, boundary, rows.Count, ordinal))
                    {
                        break;
                    }
                }
            }

            execution.Retain(rows.Count, GraphRetainedRole.BoundarySummary);
            retainedSummaries = rows.Count;
            page = CreatePage(
                rows,
                request.IncludeCount
                    ? ordinal
                    : null,
                execution,
                cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        failure = ReleasePageRetention(execution, retainedRows, retainedSummaries, failure);
        GraphReadCleanup.Throw(failure);

        return page ?? throw new InvalidOperationException("A completed index page has no captured result.");
    }

    private static Exception? ReleasePageRetention(
        GraphExecutionScope execution,
        long retainedRows,
        long retainedSummaries,
        Exception? failure
    )
    {
        // WHY: Release each successful acquisition by its original role, including partially prepared page results.
        ReadOnlySpan<GraphRetainedRelease> releases =
        [
            new(retainedRows, GraphRetainedRole.ProjectionRow),
            new(retainedSummaries, GraphRetainedRole.BoundarySummary),
        ];

        return GraphReadCleanup.ReleaseMany(execution, releases, failure);
    }

    private void ValidateWindowPosition(
        GraphPageRequest request,
        GraphNodeIndexWindow<TResult> window
    )
    {
        if (request is not GraphPageRequest.Seek { Position: { } position })
        {
            return;
        }

        try
        {
            position.Validate(_positionBinding, window.Types);
        }
        catch (FormatException invalid)
        {
            throw InvalidPosition(invalid);
        }
    }

    /// <summary>Publishes the retained rows in presentation order with their page positions.</summary>
    private GraphPage<TResult> CreatePage(
        Queue<(TResult Item, long Ordinal)> rows,
        long? totalCount,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var items = new TResult[rows.Count];
        var positions = new GraphPagePosition[rows.Count];
        var index = 0;

        // WHY: The queue already preserves presentation order, including the bounded backward-page suffix.
        foreach (var row in rows)
        {
            items[index] = row.Item;
            positions[index] = new GraphPagePosition(_positionBinding, [row.Ordinal]);
            index++;
        }

        execution.Checkpoint(cancellationToken);

        return new GraphPage<TResult>(items, totalCount, positions);
    }

    private async IAsyncEnumerable<TResult> ReadCoreAsync(
        GraphExecutionScope? execution,
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        var telemetry = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.IndexRead,
            _projection?.Host.Descriptor.ProviderName);

        IAsyncEnumerator<TResult>? reader = null;
        Exception? failure = null;
        var reachedEnd = false;

        // WHY: Current is assigned inside the guarded Move before any successful yield; no default value escapes.
        TResult current = default!;

        // WHY: The wrapped MoveNextAsync completes synchronously for rows its reader has already buffered. Measured on
        // .NET 10.0.15 (Release, 200,000 calls): a synchronously completing async ValueTask<T> allocates 0 B per call
        // against 72 B for Task<T>; a suspending call allocates 104 B against 96 B.
        async ValueTask<bool> MoveAsync(
            GraphOperationDiagnostics.GraphOperationObservation? observation,
            CancellationToken operationCancellationToken
        )
        {
            // WHY: A resumed iterator runs in its consumer's context; reactivate its existing logical owner only.
            using var activation = observation?.Activate();

            try
            {
                _validate();
                execution ??= new GraphExecutionScope(_options, operationCancellationToken);
                execution.Checkpoint(operationCancellationToken);
                reader ??= _open(execution, operationCancellationToken)
                    .GetAsyncEnumerator(operationCancellationToken);

                var moved = await reader
                    .MoveNextAsync()
                    .ConfigureAwait(false);

                _validate();
                execution.Checkpoint(operationCancellationToken);
                reachedEnd = !moved;

                if (moved)
                {
                    // WHY: Current getters can fail too; capture that primary before disposing the cursor.
                    current = reader.Current;
                }

                return moved;
            }
            catch (Exception primary)
            {
                failure = primary;

                return false;
            }
        }

        try
        {
            while (await MoveAsync(telemetry, cancellationToken)
                .ConfigureAwait(false))
            {
                yield return current;
            }
        }
        finally
        {
            using var activation = telemetry?.Activate();
            failure = await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false);

            telemetry?.Complete(failure, earlyDisposal: !reachedEnd);
            telemetry?.Dispose();
            GraphReadCleanup.Throw(failure);
        }
    }

    private long? Boundary(
        GraphPageRequest request
    )
    {
        if (request is not GraphPageRequest.Seek { Position: { } position })
        {
            return null;
        }

        try
        {
            position.Validate(_positionBinding, GraphNodeIndexPositionShape.Types);

            return position.Values[0] is long ordinal and >= 0
                ? ordinal
                : throw new FormatException("An index position requires a nonnegative result ordinal.");
        }
        catch (FormatException failure)
        {
            throw InvalidPosition(failure);
        }
    }

    private static GraphQueryException InvalidPosition(
        FormatException failure
    ) => new(
        GraphQueryFailureReason.InvalidPosition,
        "The supplied page position is invalid or belongs to another index query.",
        failure);

    private static bool Admitted(
        GraphPageRequest request,
        long? boundary,
        long ordinal
    ) => request switch
    {
        GraphPageRequest.Offset offset => ordinal >= offset.Skip,
        GraphPageRequest.Seek { Direction: SeekDirection.Forward } => boundary is null || ordinal > boundary.Value,
        GraphPageRequest.Seek { Direction: SeekDirection.Backward } => boundary is null || ordinal < boundary.Value,
        _ => throw new ArgumentException("The page request type is not supported.", nameof(request)),
    };

    private static bool PageComplete(
        GraphPageRequest request,
        long? boundary,
        int count,
        long consumed
    ) => request switch
    {
        GraphPageRequest.Offset => count >= request.Take,
        GraphPageRequest.Seek { Direction: SeekDirection.Forward } => count >= request.Take,
        GraphPageRequest.Seek { Direction: SeekDirection.Backward } => boundary is { } end && consumed >= end,
        _ => false,
    };

    private static void RetainPageRow(
        Queue<(TResult Item, long Ordinal)> rows,
        TResult result,
        long ordinal,
        int take,
        GraphExecutionScope execution,
        ref long retained
    )
    {
        if (rows.Count == take)
        {
            rows.Dequeue();
        }
        else
        {
            execution.Retain(1, GraphRetainedRole.ProjectionRow);
            retained++;
        }

        rows.Enqueue((result, ordinal));
    }
}
