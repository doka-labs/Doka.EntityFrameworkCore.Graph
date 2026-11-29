namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes a native result pipeline independently of traversal admission.</summary>
/// <typeparam name="TResult">The explicitly selected result shape.</typeparam>
/// <remarks>
/// Descriptions borrow the original context rental. Exact terminals report exhaustion as a failure.
/// Captured values, contextual getters and database functions in result filters, projections,
/// order and join conditions must remain stable until the logical terminal completes, including
/// its count/page commands and stream consumer pauses. Expressions retain ordinary EF evaluation;
/// Graph does not snapshot their dependencies. Separate executions use current values.
/// </remarks>
[PublicAPI]
public partial class GraphQuery<TResult>
{
    internal GraphQuery(
        GraphQueryPlan<TResult> plan
    )
    {
        Plan = plan;
    }

    internal GraphQueryPlan<TResult> Plan { get; }

    internal static LambdaExpression Marker(
        string value
    ) => Expression.Lambda(Expression.Constant(value));

    internal ValueTask<GraphQueryRelation<TResult>> OpenAsync(
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    ) => Plan.OpenAsync(context, cancellationToken);

    /// <summary>Adds a native output condition without excluding intermediate traversal nodes.</summary>
    /// <param name="predicate">The expression translated against the output columns.</param>
    /// <returns>A new immutable result description.</returns>
    public virtual GraphQuery<TResult> Where(
        Expression<Func<TResult, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Plan.Validate();

        return new GraphQuery<TResult>(
            Plan
                .Map(relation => relation.Where(predicate), Marker("Where"), predicate)
                .WithExistential(Plan.Existential?.Where(predicate)));
    }

    /// <summary>Selects output columns without requiring Host entity materialization.</summary>
    /// <typeparam name="TProjection">The selected shape.</typeparam>
    /// <param name="selector">The native projection.</param>
    /// <returns>A new immutable projected query.</returns>
    public GraphQuery<TProjection> Select<TProjection>(
        Expression<Func<TResult, TProjection>> selector
    )
    {
        ArgumentNullException.ThrowIfNull(selector);
        Plan.Validate();

        return new GraphQuery<TProjection>(Plan.Map(relation => relation.Select(selector), Marker("Select"), selector));
    }

    /// <summary>Orders output ascending with native identity completion.</summary>
    /// <typeparam name="TKey">The selected order component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> OrderBy<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, false, false);

    /// <summary>Orders output descending with native identity completion.</summary>
    /// <typeparam name="TKey">The selected order component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> OrderByDescending<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, true, false);

    internal GraphOrderedQuery<TResult> Order(
        LambdaExpression key,
        bool descending,
        bool append
    )
    {
        ArgumentNullException.ThrowIfNull(key);
        Plan.Validate();

        return new GraphOrderedQuery<TResult>(
            Plan.Map(
                relation => relation.Order(key, descending, append),
                Marker("Order:" + descending + ":" + append),
                key));
    }

    /// <summary>Retains output rows having a correlated matching Host row.</summary>
    /// <typeparam name="TInner">The Host query item type.</typeparam>
    /// <param name="source">A qualified query from the same context.</param>
    /// <param name="predicate">The native correlation condition.</param>
    /// <returns>The filtered description.</returns>
    public GraphQuery<TResult> WhereExists<TInner>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TInner, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(predicate);
        Plan.RequireHost(source);

        return new GraphQuery<TResult>(
            Plan
                .WithHost(source)
                .Map(
                    relation => relation.WhereExists(
                        GraphQueryRelation.Host(source, relation.AscendingNullsFirst),
                        predicate),
                    Expression.Lambda(source.Expression),
                    predicate));
    }

    /// <summary>Retains rows having a correlated graph result within the same native read lifetime.</summary>
    /// <typeparam name="TInner">The inner graph result shape.</typeparam>
    /// <param name="source">The compatible graph query.</param>
    /// <param name="predicate">The native correlation condition.</param>
    /// <returns>The filtered description.</returns>
    public GraphQuery<TResult> WhereExists<TInner>(
        GraphQuery<TInner> source,
        Expression<Func<TResult, TInner, bool>> predicate
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(predicate);
        Plan.RequireGraph(source.Plan);

        async ValueTask<GraphQueryRelation<TResult>> Compose(
            GraphQueryRelation<TResult> relation,
            GraphQueryReadContext context,
            CancellationToken cancellationToken
        )
        {
            var inner = source.Plan.Existential is { } candidate
                ? await candidate
                    .TryOpenAsync(predicate, context, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            inner ??= await source
                .OpenAsync(context, cancellationToken)
                .ConfigureAwait(false);

            return relation.WhereExists(inner, predicate);
        }

        return new GraphQuery<TResult>(
            Plan
                .Compose(
                    Compose,
                    relation => relation.WhereExists(source.Plan.Describe(), predicate),
                    source
                        .Plan
                        .PositionExpressions
                        .Append(predicate)

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        .ToArray())
                .DependOn(source.Plan));
    }

    /// <summary>Joins the result relation to a qualified Host source in SQL.</summary>
    /// <typeparam name="TInner">The Host item type.</typeparam>
    /// <typeparam name="TKey">The native join-key shape.</typeparam>
    /// <typeparam name="TProjection">The selected output shape.</typeparam>
    /// <param name="source">The Host query from the same context.</param>
    /// <param name="outerKey">The graph result key.</param>
    /// <param name="innerKey">The Host key.</param>
    /// <param name="selector">The explicit output projection.</param>
    /// <returns>The projected joined description.</returns>
    public GraphQuery<TProjection> Join<TInner, TKey, TProjection>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TKey>> outerKey,
        Expression<Func<TInner, TKey>> innerKey,
        Expression<Func<TResult, TInner, TProjection>> selector
    )
    {
        ArgumentNullException.ThrowIfNull(outerKey);
        ArgumentNullException.ThrowIfNull(innerKey);
        ArgumentNullException.ThrowIfNull(selector);
        Plan.RequireHost(source);

        return new GraphQuery<TProjection>(
            Plan
                .WithHost(source)
                .Map(
                    relation => relation.Join(source, outerKey, innerKey, selector),
                    Expression.Lambda(source.Expression),
                    outerKey,
                    innerKey,
                    selector));
    }

    /// <summary>Joins an explicitly addressed Host source in SQL.</summary>
    /// <typeparam name="TInner">The Host item type.</typeparam>
    /// <typeparam name="TKey">The native join key.</typeparam>
    /// <typeparam name="TProjection">The selected output shape.</typeparam>
    /// <param name="source">The Host source.</param>
    /// <param name="outerKey">The graph result key.</param>
    /// <param name="innerKey">The Host key.</param>
    /// <param name="selector">The output projection.</param>
    /// <returns>The joined query.</returns>
    public GraphQuery<TProjection> HostJoin<TInner, TKey, TProjection>(
        IQueryable<TInner> source,
        Expression<Func<TResult, TKey>> outerKey,
        Expression<Func<TInner, TKey>> innerKey,
        Expression<Func<TResult, TInner, TProjection>> selector
    ) => Join(source, outerKey, innerKey, selector);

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
        var values = new List<TResult>();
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

/// <summary>Adds subsequent native order components before identity completion.</summary>
/// <typeparam name="TResult">The selected result shape.</typeparam>
[PublicAPI]
public sealed class GraphOrderedQuery<TResult> : GraphQuery<TResult>
{
    internal GraphOrderedQuery(
        GraphQueryPlan<TResult> plan
    ) : base(plan) { }

    /// <summary>Adds an ascending component to the output order.</summary>
    /// <typeparam name="TKey">The component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> ThenBy<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, false, true);

    /// <summary>Adds a descending component to the output order.</summary>
    /// <typeparam name="TKey">The component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> ThenByDescending<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, true, true);
}
