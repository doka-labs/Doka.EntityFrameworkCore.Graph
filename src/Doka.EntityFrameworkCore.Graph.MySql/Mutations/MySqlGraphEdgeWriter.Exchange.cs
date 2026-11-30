namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphEdgeWriter
{
    internal static Task<GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExchangeAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeExchangeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphMutationValues.IInput? input,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationGroup.RunCompositeAsync(
        request.Previous.Binding,
        async callbackCancellationToken =>
        {
            var previous = await MySqlGraphMutationBoundaryRunner
                .RunAsync(
                    new AddressUnit<TGraphKey, TNodeKey, TEdgeKey>(request.Previous, callbackCancellationToken),
                    callbackCancellationToken)
                .ConfigureAwait(false);

            var binding = request.Previous.Binding.WithoutVersion();
            GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey> added;

            if (request.ReplacementKey.IsSpecified)
            {
                var add = new GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey>(
                    binding,
                    request.ReplacementKey.Value,
                    request.Structure,
                    default);

                added = await MySqlGraphMutationBoundaryRunner
                    .RunAsync(
                        new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(add, input, callbackCancellationToken),
                        callbackCancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                var created = await CreateAsync(
                        new GraphEdgeCreateRequest<TGraphKey, TNodeKey, TEdgeKey>(
                            binding,
                            request.Structure),
                        input,
                        callbackCancellationToken)
                    .ConfigureAwait(false);

                added = new GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>(GraphAddOutcome.Added, created);
            }

            var current = await MySqlGraphMutationBoundaryRunner
                .RunAsync(
                    new AddressUnit<TGraphKey, TNodeKey, TEdgeKey>(
                        new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(binding, added.Edge.Key, default),
                        callbackCancellationToken),
                    callbackCancellationToken)
                .ConfigureAwait(false);

            var same = false;

            if (ReferenceEquals(previous.Original.Source.Metadata, current.Original.Source.Metadata))
            {
                using var claims = new GraphMutationValues.Claims(previous.Protection.Frame.Execution);
                var locator = MySqlGraphSourceQuery.Locator(current.Original.Source);

                // WHY: ExchangeAsync appends locator entries directly in their existing traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < locator.Count; index++)
                {
                    claims.Add(locator[index], current.Original.Value(locator[index]));
                }

                same = await claims
                    .MatchesAsync(previous.Protection, previous.Original, callbackCancellationToken)
                    .ConfigureAwait(false);
            }

            if (!same)
            {
                await RemoveAsync(
                        new GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey>(
                            binding,
                            previous.Reference.Key,
                            default),
                        callbackCancellationToken)
                    .ConfigureAwait(false);
            }

            return new GraphExchangeReceipt<TGraphKey, TNodeKey, TEdgeKey>(
                same
                    ? GraphChangeOutcome.Unchanged
                    : GraphChangeOutcome.Changed,
                added.Outcome,
                previous.Reference,
                current.Reference);
        },
        cancellationToken);

    private sealed record AddressSnapshot<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection Protection,
        MySqlGraphWriteProtection.ProtectedRow Original,
        EdgeReference<TGraphKey, TNodeKey, TEdgeKey> Reference
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    private sealed class AddressUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, AddressSnapshot<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal AddressUnit(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        public override async ValueTask<AddressSnapshot<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ReadRuntimeAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            await ProtectSourceClosureAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            Protection = SourceGuard is { } guard
                ? await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, guard, cancellationToken, OwnProtection)
                    .ConfigureAwait(false)
                : await MySqlGraphWriteProtection
                    .LocalAsync(scope, _request, cancellationToken, OwnProtection)
                    .ConfigureAwait(false);

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    Protection,
                    OperationBinding,
                    GraphVersionRole.Edge,
                    _request.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            if (Protection.Originals.Count != 1)
            {
                throw new GraphReferenceException(
                    GraphReferenceRole.Edge,
                    "Atomic replacement requires its addressed predecessor.");
            }

            var original = Protection.Originals[0];
            var reference = await ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    OperationBinding,
                    Protection,
                    original,
                    cancellationToken)
                .ConfigureAwait(false);

            SealSourceBefore();
            await VerifyProofsAsync(null, cancellationToken)
                .ConfigureAwait(false);

            return new AddressSnapshot<TGraphKey, TNodeKey, TEdgeKey>(Protection, original, reference);
        }
    }
}
