namespace Doka.EntityFrameworkCore.Graph;

public partial class GraphQuery<TResult>
{
    /// <summary>Reads an exact ordered page and, only when requested, its exact pre-boundary total.</summary>
    /// <param name="request">Explicit offset or seek boundary and page size.</param>
    /// <param name="cancellationToken">Host cancellation signal.</param>
    /// <returns>The owned page; budget exhaustion fails the exact operation.</returns>
    public async Task<GraphPage<TResult>> ToPageAsync(
        GraphPageRequest request,
        CancellationToken cancellationToken
    )
    {
        var result = await ReadPageAsync(request, false, cancellationToken)
            .ConfigureAwait(false);

        return result.ProvenPage!;
    }

    /// <summary>Returns valid candidates separately from proved page selection and exact total.</summary>
    /// <param name="request">Explicit offset or seek boundary and page size.</param>
    /// <param name="cancellationToken">Host cancellation signal; cancellation is not a normal exploration stop.</param>
    /// <returns>The output, proof state and normal completion or optional budget stop.</returns>
    public Task<GraphPageExploration<TResult>> ExplorePageAsync(
        GraphPageRequest request,
        CancellationToken cancellationToken
    ) => ReadPageAsync(request, true, cancellationToken);

    /// <summary>Imports owned format-version-1 position values bound to this query's semantic description.</summary>
    /// <param name="values">UTF-8 JSON data, limited to one MiB and 256 scalar components.</param>
    /// <returns>An owned boundary matching the declared order and scalar types.</returns>
    /// <remarks>The native mapping and actual read context are requalified at execution.</remarks>
    /// <exception cref="GraphQueryException">
    /// The position is invalid or the query has no qualified page order.
    /// </exception>
    public GraphPagePosition ImportPosition(
        ReadOnlyMemory<byte> values
    )
    {
        Plan.Validate();
        var relation = Plan.Describe();
        RequirePageOrder(relation);
        var binding = PositionBinding(relation.RawOrder);

        try
        {
            return GraphPagePosition.Import(values, binding, PositionTypes(relation.RawOrder));
        }
        catch (FormatException exception)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidPosition,
                "The supplied page position is invalid or belongs to another query.",
                exception);
        }
    }

    /// <summary>Inspects the chosen terminal and all accumulated query requirements without database IO.</summary>
    /// <param name="operation">The exact or exploratory terminal.</param>
    /// <param name="pageRequest">Required for page terminals and absent for other terminals.</param>
    /// <returns>Provider requirements; native composed translation is established when executed.</returns>
    public GraphSupport InspectSupport(
        SetQueryOperation operation,
        GraphPageRequest? pageRequest = null
    )
    {
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var page = operation is SetQueryOperation.Page or SetQueryOperation.ExplorePage;

        if (page != pageRequest is not null)
        {
            throw new ArgumentException(
                "A page support inquiry requires exactly its page request.",
                nameof(pageRequest));
        }

        pageRequest?.Validate();
        Plan.Validate();
        var support = Plan.InspectSupport(operation);

        if (support.Status is GraphSupportStatus.Unsupported or GraphSupportStatus.Undetermined)
        {
            return support;
        }

        try
        {
            var relation = Plan.Describe();

            if (page)
            {
                RequirePageOrder(relation);
            }
        }
        catch (GraphQueryException exception) when (
            exception.Reason == GraphQueryFailureReason.UnsupportedCombination)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [
                    new GraphSupportRequirement(
                        page
                            ? "QualifiedUniqueScalarPageOrderRequired"
                            : "NativeResultShapeRequired"),
                ]);
        }

        return new GraphSupport(
            GraphSupportStatus.Conditional,
            support
                .Requirements
                .Concat([new GraphSupportRequirement("NativeResultTranslationAtExecution")])
                .ToArray());
    }

    private string PositionBinding(
        IReadOnlyList<GraphQueryOrder> order
    )
    {
        try
        {
            return GraphQueryFingerprint.Create(Plan.RootPositionBinding, Plan.PositionExpressions, [])
                + ":"
                + order.Count.ToString(CultureInfo.InvariantCulture)
                + ":"
                + GraphQueryFingerprint.Create(Plan.RootPositionBinding, Plan.PositionExpressions, order);
        }
        catch (FormatException exception)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The query has no qualified closed-value page-position binding.",
                exception);
        }
    }

    private static Type[] PositionTypes(
        IReadOnlyList<GraphQueryOrder> order
    ) => order
        .Select(term =>
        {
            var type = term.PositionConverter?.ProviderClrType ?? term.Key.ReturnType;
            var nullable = !term.Key.ReturnType.IsValueType
                || Nullable.GetUnderlyingType(term.Key.ReturnType) is not null;

            return nullable && type.IsValueType && Nullable.GetUnderlyingType(type) is null
                ? typeof(Nullable<>).MakeGenericType(type)
                : type;
        })

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static void RequirePageOrder(
        GraphQueryRelation<TResult> relation
    )
    {
        if (!relation.HasStableIdentity
            || relation.RawOrder.Count == 0
            || relation.RawOrder.Count > GraphPagePosition.MaximumComponents)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Paging requires a qualified unique identity and scalar order for every result row.");
        }

        try
        {
            foreach (var type in PositionTypes(relation.RawOrder))
            {
                _ = GraphScalarValueCodec.TypeTag(type);
            }
        }
        catch (FormatException exception)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The effective order has no declared closed scalar position codec.",
                exception);
        }
    }

    private static void RequireNativeOrder(
        IReadOnlyList<GraphQueryOrder> actual,
        IReadOnlyList<GraphQueryOrder> declared
    )
    {
        var actualTypes = PositionTypes(actual);
        var declaredTypes = PositionTypes(declared);

        if (actual.Count != declared.Count
            || !actualTypes.SequenceEqual(declaredTypes))
        {
            throw OrderShapeChanged();
        }

        for (var index = 0; index < actual.Count; index++)
        {
            var first = actual[index];
            var second = declared[index];
            var left = first.PositionConverter;
            var right = second.PositionConverter;
            var convertersMatch = left is null
                ? right is null
                : right is not null
                && left.ModelClrType == right.ModelClrType
                && left.ProviderClrType == right.ProviderClrType
                && GraphKeyComparisonDescriptor.SameExpression(
                    left.ConvertToProviderExpression,
                    right.ConvertToProviderExpression)
                && GraphKeyComparisonDescriptor.SameExpression(
                    left.ConvertFromProviderExpression,
                    right.ConvertFromProviderExpression);

            if (first.Descending != second.Descending
                || first.AscendingNullsFirst != second.AscendingNullsFirst
                || !convertersMatch)
            {
                throw OrderShapeChanged();
            }
        }
    }

    private static GraphQueryException OrderShapeChanged() => new(
        GraphQueryFailureReason.QualificationUndetermined,
        "The native page order differs from its declared scalar and comparison contract.");

    private static SetQueryOperation PageOperation(
        bool exploratory
    ) => exploratory
        ? SetQueryOperation.ExplorePage
        : SetQueryOperation.Page;

    /// <summary>Builds the page with one provider-domain boundary position per returned row.</summary>
    private static GraphPage<TResult> Page(
        List<GraphQueryPageRow<TResult>> rows,
        long? count,
        string binding,
        IReadOnlyList<GraphQueryOrder> rawOrder
    )
    {
        var positions = rows
            .Select(row => new GraphPagePosition(
                binding,
                row.Keys.Select((value, index) => rawOrder[index].PositionConverter is { } converter
                    ? converter.ConvertToProvider(value)
                    : value)))
            .ToArray();

        return new GraphPage<TResult>(
            rows
                .Select(row => row.Item)

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray(),
            count,
            positions);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private async Task<GraphPageExploration<TResult>> ReadPageAsync(
        GraphPageRequest request,
        bool exploratory,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(request);
        request.Validate();
        Plan.Validate();
        using var telemetry = GraphOperationDiagnostics.Begin(
            GraphTelemetryOperation.SetPage,
            Plan.BindingIdentity as DbContext);

        var context = new GraphQueryReadContext(Plan.Options, cancellationToken, PageOperation(exploratory));

        List<GraphQueryPageRow<TResult>> rows = [];
        GraphPage<TResult>? page = null;
        long? count = null;
        long retained = 0;
        IAsyncEnumerator<GraphQueryPageRow<TResult>>? reader = null;
        Exception? failure = null;

        try
        {
            GraphQueryQualification.EnsureExecutable(Plan.InspectSupport(PageOperation(exploratory)));

            var description = Plan.Describe();
            RequirePageOrder(description);
            var binding = PositionBinding(description.RawOrder);
            var position = (request as GraphPageRequest.Seek)?.Position;
            position?.Validate(binding, PositionTypes(description.RawOrder));
            var relation = await OpenAsync(context, cancellationToken)
                .ConfigureAwait(false);

            RequirePageOrder(relation);
            RequireNativeOrder(relation.RawOrder, description.RawOrder);
            position?.Validate(binding, PositionTypes(relation.RawOrder));

            var basis = Plan.Options.Algorithms?.ResultBasisStrategy is GraphResultBasisStrategy.Shared
                or GraphResultBasisStrategy.SharedIndexed
                ? await GraphQueryPageBasis<TResult>
                    .TryOpenAsync(relation, context, cancellationToken)
                    .ConfigureAwait(false)
                : null;

            if (request.IncludeCount)
            {
                count = basis?.Count
                    ?? await relation
                        .Query
                        .LongCountAsync(cancellationToken)
                        .ConfigureAwait(false);

                context.Execution.Checkpoint(cancellationToken);
            }

            if (basis is not null)
            {
                reader = basis
                    .ReadAsync(request, position, cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
            }
            else
            {
                var selected = GraphPagingQuery.Apply(
                    relation.Raw,
                    relation.RawOrder,
                    request,
                    position,
                    context.SupportsLongPageOffsets);

                reader = relation
                    .ReadPageRowsAsync(selected, relation.RawOrder, cancellationToken)
                    .GetAsyncEnumerator(cancellationToken);
            }

            while (await reader
                .MoveNextAsync()
                .ConfigureAwait(false))
            {
                context.Execution.Retain(1);
                retained++;
                rows.Add(reader.Current);
            }

            context.Execution.Checkpoint(cancellationToken);

            if (request is GraphPageRequest.Seek { Direction: SeekDirection.Backward })
            {
                rows.Reverse();
            }

            // WHY: Boundary snapshots are separate retained helper rows until the raw output rows are released.
            context.Execution.Retain(rows.Count);
            retained += rows.Count;
            page = Page(rows, count, binding, relation.RawOrder);
        }
        catch (FormatException exception)
        {
            failure = new GraphQueryException(
                GraphQueryFailureReason.InvalidPosition,
                "The supplied position does not match the effective native page order.",
                exception);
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

            return new GraphPageExploration<TResult>(
                rows.Select(row => row.Item),
                page,
                request.IncludeCount,
                count,
                budget.StopReason);
        }

        telemetry?.Complete(failure);
        GraphReadCleanup.Throw(failure);

        return new GraphPageExploration<TResult>(
            page!.Items,
            page,
            request.IncludeCount,
            count,
            GraphStopReason.Completed);
    }
}
