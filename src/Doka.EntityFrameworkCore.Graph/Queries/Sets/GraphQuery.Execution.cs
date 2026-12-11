namespace Doka.EntityFrameworkCore.Graph;

public partial class GraphQuery<TResult>
{
    /// <summary>Materializes the complete exact set under one native read lifetime.</summary>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The complete owned list.</returns>
    public async Task<List<TResult>> ToListAsync(
        CancellationToken cancellationToken
    )
    {
        var result = await CollectAsync(false, cancellationToken)
            .ConfigureAwait(false);

        return result.Values;
    }

    /// <summary>Returns discovered output with an explicit completion or budget-stop proof.</summary>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The owned output and its stop reason.</returns>
    public async Task<GraphSetExploration<TResult>> ExploreAsync(
        CancellationToken cancellationToken
    )
    {
        var result = await CollectAsync(true, cancellationToken)
            .ConfigureAwait(false);

        return new GraphSetExploration<TResult>(result.Values, result.StopReason);
    }

    /// <summary>Tests exact output existence without materializing the output list.</summary>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The proved existence answer.</returns>
    public Task<bool> AnyAsync(
        CancellationToken cancellationToken
    ) => ScalarAsync(
        static (query, callbackCancellationToken) => query.AnyAsync(callbackCancellationToken),
        SetQueryOperation.Any,
        cancellationToken);

    /// <summary>Counts the exact output set only when explicitly requested.</summary>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The exact native count.</returns>
    public Task<long> LongCountAsync(
        CancellationToken cancellationToken
    ) => ScalarAsync(
        static (query, callbackCancellationToken) => query.LongCountAsync(callbackCancellationToken),
        SetQueryOperation.Count,
        cancellationToken);

    private async Task<T> ScalarAsync<T>(
        Func<IQueryable<TResult>, CancellationToken, Task<T>> terminal,
        SetQueryOperation operation,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Plan.Validate();
        using var telemetry = GraphOperationDiagnostics.Begin(
            operation is SetQueryOperation.Any
                ? GraphTelemetryOperation.SetAny
                : GraphTelemetryOperation.SetCount,
            Plan.BindingIdentity as DbContext);

        var context = new GraphQueryReadContext(Plan.Options, cancellationToken, operation);
        Exception? failure = null;
        T result = default!;

        try
        {
            GraphQueryQualification.EnsureExecutable(Plan.InspectSupport(operation));
            var relation = await OpenAsync(context, cancellationToken)
                .ConfigureAwait(false);

            result = await terminal(relation.Query, cancellationToken)
                .ConfigureAwait(false);

            context.Execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(context, failure)
            .ConfigureAwait(false);

        telemetry?.Complete(failure);
        GraphReadCleanup.Throw(failure);

        return result;
    }

    private async Task<(
        List<TResult> Values,
        GraphStopReason StopReason
        )> CollectAsync(
        bool exploratory,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Plan.Validate();
        var operation = exploratory
            ? SetQueryOperation.Explore
            : SetQueryOperation.List;

        using var telemetry = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.SetList,
            Plan.BindingIdentity as DbContext);

        var context = new GraphQueryReadContext(Plan.Options, cancellationToken, operation);
        List<TResult> values = [];
        Exception? failure = null;
        IAsyncEnumerator<TResult>? reader = null;
        long retained = 0;

        try
        {
            GraphQueryQualification.EnsureExecutable(Plan.InspectSupport(operation));
            var relation = await OpenAsync(context, cancellationToken)
                .ConfigureAwait(false);

            reader = relation
                .Query
                .AsAsyncEnumerable()
                .GetAsyncEnumerator(cancellationToken);

            while (await reader
                .MoveNextAsync()
                .ConfigureAwait(false))
            {
                context.Execution.Retain(1);
                retained++;
                values.Add(reader.Current);
            }

            context.Execution.Checkpoint(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(reader, failure)
            .ConfigureAwait(false);

        failure = GraphReadCleanup.Release(context.Execution, retained, failure);
        failure = await GraphReadCleanup
            .CaptureAsync(context, failure)
            .ConfigureAwait(false);

        if (exploratory
            && failure is GraphBudgetExceededException budget
            && context.Execution.IsEligibleBudgetStop(budget))
        {
            telemetry?.Complete(null, budget.StopReason);

            return (values, budget.StopReason);
        }

        telemetry?.Complete(failure);
        GraphReadCleanup.Throw(failure);

        return (values, GraphStopReason.Completed);
    }

    /// <summary>Streams exact output; the read and elapsed budget remain active during consumer pauses.</summary>
    /// <param name="cancellationToken">The Host cancellation signal.</param>
    /// <returns>The sequence owning its reader until enumeration is disposed.</returns>
    public async IAsyncEnumerable<TResult> AsAsyncEnumerable(
        [EnumeratorCancellation] CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Plan.Validate();
        using var telemetry = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.SetStream,
            Plan.BindingIdentity as DbContext);

        var context = new GraphQueryReadContext(Plan.Options, cancellationToken, SetQueryOperation.Stream);
        IAsyncEnumerator<TResult>? reader = null;
        Exception? failure = null;
        var reachedEnd = false;

        // WHY: Runs once per streamed row; MoveNextAsync of the buffered EF Core reader completes synchronously for most
        // rows. Measured on .NET 10.0.15 (Release, 200,000 calls): a synchronously completing async ValueTask<T>
        // allocates 0 B per call against 72 B for Task<T>.
        async ValueTask<bool> Move(
            CancellationToken operationCancellationToken
        )
        {
            // WHY: A yielded stream resumes under its consumer's context. Rebind only its
            // existing diagnostic owner around native work, without creating per-row spans.
            // Move is awaited by this iterator before its finally can release telemetry.
            // ReSharper disable once AccessToDisposedClosure
            using var activation = telemetry?.Activate();

            try
            {
                // WHY: A consumer may close/reopen the connection while enumeration is paused.
                // Check the owned native epoch before EF touches an invalidated physical reader.
                context.Validate(operationCancellationToken);

                if (reader is null)
                {
                    GraphQueryQualification.EnsureExecutable(Plan.InspectSupport(SetQueryOperation.Stream));
                    var relation = await OpenAsync(context, operationCancellationToken)
                        .ConfigureAwait(false);

                    reader = relation
                        .Query
                        .AsAsyncEnumerable()
                        .GetAsyncEnumerator(operationCancellationToken);

                    context.Validate(operationCancellationToken);
                }

                var moved = await reader
                    .MoveNextAsync()
                    .ConfigureAwait(false);

                context.Validate(operationCancellationToken);
                reachedEnd = !moved;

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
            while (await Move(cancellationToken)
                .ConfigureAwait(false))
            {
                yield return reader!.Current;
            }
        }
        finally
        {
            using var activation = telemetry?.Activate();
            failure = await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false);

            failure = await GraphReadCleanup
                .CaptureAsync(context, failure)
                .ConfigureAwait(false);

            telemetry?.Complete(failure, earlyDisposal: !reachedEnd);

            // WHY: Close logical diagnostics under this active observation context; the outer
            // using remains fallback cleanup and Dispose is explicitly idempotent.
            // ReSharper disable once DisposeOnUsingVariable
            telemetry?.Dispose();
            GraphReadCleanup.Throw(failure);
        }
    }
}
