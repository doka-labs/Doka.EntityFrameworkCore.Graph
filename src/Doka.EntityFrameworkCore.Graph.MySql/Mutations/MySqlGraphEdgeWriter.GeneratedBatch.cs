namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    /// <summary>Runs one qualified local batch while its source scalars and native proof owners remain alive.</summary>
    private sealed class CreateBatchUnit<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>
        : Unit<TGraphKey, IReadOnlyList<(long Ordinal, EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge)>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        where TCorrelation : notnull
    {
        private readonly MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> _layout;
        private IReadOnlyList<GraphRelationalMutationInputRow> _inputs;

        internal CreateBatchUnit(
            GraphMutationBinding<TGraphKey> binding,
            IReadOnlyList<GraphRelationalMutationInputRow> inputs,
            MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> layout,
            CancellationToken cancellationToken
        ) : base(binding, cancellationToken)
        {
            _inputs = inputs;
            _layout = layout;
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
        // async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<IReadOnlyList<(long Ordinal,
            EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Edge)>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            // WHY: Outer compensation retains this unit after Execute returns. Its raw input
            // belongs only to the awaited bounded capture and must not remain held by that unit.
            var inputs = _inputs;
            _inputs = [];

            if (inputs.Count == 0)
            {
                return [];
            }

            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            var first = _layout.Restore(inputs[0].Values, default!);
            var firstRequest = new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(
                OperationBinding,
                first.Structure);

            Protection = await MySqlGraphWriteProtection
                .GeneratedAsync(
                    scope,
                    firstRequest,
                    SourceGuard,
                    OwnProtection,
                    cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();
            var pending = new List<Pending>(inputs.Count);
            var locators = new List<GraphGeneratedLocator>(inputs.Count);
            var output = new List<(long, EdgeReference<TGraphKey, TNodeKey, TEdgeKey>)>(inputs.Count);
            Own(new BatchRecords(Execution, inputs.Count * 3L + 3));
            GraphSourceDescriptor? selected = null;

            for (var index = 0; index < inputs.Count; index++)
            {
                var input = inputs[index];
                var normalized = index == 0
                    ? first
                    : _layout.Restore(input.Values, default!);

                var request = new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding,
                    normalized.Structure);

                if (index != 0)
                {
                    await Protection
                        .PrepareGeneratedEndpointsAsync(request, cancellationToken)
                        .ConfigureAwait(false);
                }

                var kind = OperationBinding.ResolveKind(normalized.Structure);
                var valuesInput = _layout.Input(input.Values);
                var plan = await SelectGeneratedSourceAsync(Protection, valuesInput, kind, cancellationToken)
                    .ConfigureAwait(false);

                selected ??= plan.Source;

                if (!ReferenceEquals(selected, plan.Source))
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.UnsupportedCombination,
                        "One bundled readback requires one qualified original source.");
                }

                var claims = valuesInput?.Read(plan.Source, Execution);

                if (claims is not null)
                {
                    Own(claims);
                }

                var values = GraphMutationValues.CreationValues(plan.Source, plan.Values, claims?.Values);
                var table = new MySqlGraphMutationTable(
                    plan.Source.Metadata,
                    Binding.Context.GetService<ISqlGenerationHelper>());

                var actual = await table
                    .InsertReturningAsync(Protection, values, cancellationToken)
                    .ConfigureAwait(false);

                var locator = new GraphGeneratedLocator(input.Ordinal, actual, Execution);
                Own(locator);
                locators.Add(locator);
                pending.Add(new Pending(input.Ordinal, kind, Protection.From!, Protection.To!, claims));
            }

            await foreach (var captured in Protection
                .ReadGeneratedBatchAsync(
                    selected!,
                    locators,
                    Own,
                    cancellationToken)

                // WHY: ReadGeneratedBatchAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                var index = pending.FindIndex(item => item.Ordinal == captured.Ordinal);

                if (index < 0)
                {
                    throw Invalid("The generated native output lost its actual staged input ordinal.");
                }

                var input = pending[index];
                Protection.UseGeneratedEndpoints(input.From, input.To);
                await Protection
                    .RequireOriginalAddressAsync(
                        selected!,
                        captured.Row.Root,
                        captured.Row.Values,
                        cancellationToken)
                    .ConfigureAwait(false);

                await Protection
                    .RequireClaimedStructureAsync(captured.Row, input.Kind, cancellationToken)
                    .ConfigureAwait(false);

                if (input.Claims is { } claims)
                {
                    await claims
                        .RequireMatchAsync(Protection, captured.Row, cancellationToken)
                        .ConfigureAwait(false);
                }

                var reference = await ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                        OperationBinding,
                        Protection,
                        captured.Row,
                        cancellationToken)
                    .ConfigureAwait(false);

                await MySqlGraphMutationGroup
                    .Record(
                        scope,
                        new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                            input.Ordinal,
                            GraphDirectEdgeChangeKind.Added,
                            reference),
                        operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false);

                output.Add((input.Ordinal, reference));
            }

            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            return output;
        }

        private sealed record Pending(
            long Ordinal,
            EdgeKind Kind,
            MySqlGraphWriteProtection.ProtectedRow From,
            MySqlGraphWriteProtection.ProtectedRow To,
            GraphMutationValues.Claims? Claims
        );
    }

    /// <summary>Counts bounded batch metadata until its containing native unit releases every borrowed row.</summary>
    private sealed class BatchRecords : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private long _count;

        internal BatchRecords(
            GraphExecutionScope execution,
            long count
        )
        {
            execution.Retain(count);
            _execution = execution;
            _count = count;
        }

        public void Dispose()
        {
            _execution.Release(_count);
            _count = 0;
        }
    }
}
