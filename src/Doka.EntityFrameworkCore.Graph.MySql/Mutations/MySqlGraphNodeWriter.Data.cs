namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphNodeWriter
{
    internal static Task<GraphChangeReceipt> ChangeDataAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
        GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphQueryQualification.EnsureExecutable(
            Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Operation.Binding,
                GraphNodeMutationOperation.Ensure,
                request.Mapping.Name,
                typeof(TData)));

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new DataUnit<TGraphKey, TNodeKey, TEdgeKey, TData>(
                request,
                cancellationToken),
            cancellationToken);
    }

    private sealed partial class DataUnit<TGraphKey, TNodeKey, TEdgeKey, TData>
        : MySqlGraphLifecycleUnit<TGraphKey, GraphChangeReceipt>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> _request;

        internal DataUnit(
            GraphNodeDataChangeRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        ) : base(request.Operation.Binding, cancellationToken)
        {
            _request = request;
        }

        // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its
        // own async helper would allocate that helper's state machine on every suspending call.
        public override async ValueTask<GraphChangeReceipt> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ProtectAsync(scope, _request, cancellationToken)
                .ConfigureAwait(false);

            var protection = Protection!;
            var node = await protection
                    .LifecycleNodeAsync(_request.Operation.KeyCarrier, true, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw new GraphReferenceException(GraphReferenceRole.Node, "The addressed node is absent.");

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding,
                    GraphVersionRole.Node,
                    _request.Operation.KeyCarrier,
                    cancellationToken)
                .ConfigureAwait(false);

            var claims = ReadClaims(node.Source);

            if (await claims
                .MatchesAsync(protection, node, cancellationToken)
                .ConfigureAwait(false))
            {
                SealSourceBefore();
                await VerifyLifecycleProofsAsync(false, cancellationToken)
                    .ConfigureAwait(false);

                return new GraphChangeReceipt(GraphChangeOutcome.Unchanged);
            }

            var incident = await protection
                .LifecycleIncidentAsync(node, cancellationToken)
                .ConfigureAwait(false);

            var sources = DependencySources(node.Source);
            List<MySqlGraphWriteProtection.ProtectedRow> originals = [];
            await MergeAsync(originals, incident, cancellationToken)
                .ConfigureAwait(false);

            // WHY: ExecuteAsync walks sources in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < sources.Count; index++)
            {
                var rows = await protection
                    .LifecycleSourceAsync(sources[index], cancellationToken)
                    .ConfigureAwait(false);

                await MergeAsync(originals, rows, cancellationToken)
                    .ConfigureAwait(false);
            }

            var privateChanges = new List<(MySqlGraphWriteProtection.ProtectedRow Row,
                MySqlGraphVersions.PrivateChange Change)>();

            var initial = originals.ToDictionary(protection.LifecycleStoredIdentity);

            // WHY: ExecuteAsync walks originals in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < originals.Count; index++)
            {
                var original = originals[index];

                if (original.Source.PrivateProofs is null
                    && original.Source.Roles.All(role =>
                        role.Kind is not (GraphRoleKind.Version or GraphRoleKind.Incarnation)))
                {
                    continue;
                }

                var prepared = await MySqlGraphVersions
                    .PreparePrivateChangeAsync(
                        protection,
                        original,
                        cancellationToken)
                    .ConfigureAwait(false);

                Own(prepared);
                privateChanges.Add((original, prepared));
            }

            await AffectReplacementAsync(node, claims.Values, cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();

            if (Binding.Descriptor.Adjacency is not null)
            {
                // WHY: ExecuteAsync walks originals in stored order, completing each native operation before
                // advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < originals.Count; index++)
                {
                    var original = originals[index];
                    await MySqlGraphAdjacencyStore
                        .RemoveOriginalAsync(
                            protection,
                            original.Source,
                            original.Root,
                            original.Values,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var current = await UpdateNodeAsync(protection, node, claims, incident.Count != 0, cancellationToken)
                .ConfigureAwait(false);

            List<MySqlGraphWriteProtection.ProtectedRow> final = [];
            var currentIncident = await protection
                .LifecycleCurrentIncidentAsync(current ?? node, cancellationToken)
                .ConfigureAwait(false);

            await MergeAsync(final, currentIncident, cancellationToken)
                .ConfigureAwait(false);

            // WHY: ExecuteAsync walks sources in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < sources.Count; index++)
            {
                var rows = await protection
                    .LifecycleSourceAsync(sources[index], false, cancellationToken)
                    .ConfigureAwait(false);

                await MergeAsync(final, rows, cancellationToken)
                    .ConfigureAwait(false);
            }

            // WHY: ExecuteAsync walks final in stored order, completing each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < final.Count; index++)
            {
                var original = final[index];
                var existed = initial.ContainsKey(protection.LifecycleStoredIdentity(original));

                if (!existed
                    && original.Source.PrivateProofs is not null)
                {
                    await MySqlGraphVersions
                        .RefreshPrivateAsync(protection, original, true, cancellationToken)
                        .ConfigureAwait(false);
                }

                if (Binding.Descriptor.Adjacency is not null)
                {
                    await MySqlGraphAdjacencyStore
                        .PutOriginalAsync(
                            protection,
                            original.Source,
                            original.Root,
                            original.Values,
                            cancellationToken,
                            republish: true)
                        .ConfigureAwait(false);
                }
                else
                {
                    using var endpoints = await protection
                        .ReadOriginalEndpointsAsync(
                            original.Source,
                            original.Root,
                            original.Values,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            var finalRows = final.ToDictionary(protection.LifecycleStoredIdentity);

            // WHY: ExecuteAsync walks privateChanges in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < privateChanges.Count; index++)
            {
                var prepared = privateChanges[index];
                var surviving = finalRows.GetValueOrDefault(protection.LifecycleStoredIdentity(prepared.Row));

                await prepared
                    .Change
                    .ApplyAsync(surviving, cancellationToken, changed: false)
                    .ConfigureAwait(false);
            }

            if (current is null)
            {
                await MySqlGraphAdjacencyStore
                    .RemoveLifecycleNodeAsync(protection, node, cancellationToken)
                    .ConfigureAwait(false);
            }

            await VerifyLifecycleProofsAsync(true, cancellationToken)
                .ConfigureAwait(false);

            await PublishIndexesAsync(
                    scope,
                    Binding,
                    OperationBinding.GraphInstance,
                    node.Source,
                    claims.Values,
                    cancellationToken)
                .ConfigureAwait(false);

            MySqlGraphMutationGroup.MarkChanged(scope);

            return new GraphChangeReceipt(GraphChangeOutcome.Changed);
        }
    }
}
