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

    private sealed class DataUnit<TGraphKey, TNodeKey, TEdgeKey, TData>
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

        public override async ValueTask<GraphChangeReceipt> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            await ProtectAsync(scope, _request, cancellationToken)
                .ConfigureAwait(false);

            var protection = Protection!;
            var node = await protection
                    .LifecycleNodeAsync(_request.Operation.Key, true, cancellationToken)
                    .ConfigureAwait(false)
                ?? throw new GraphReferenceException(GraphReferenceRole.Node, "The addressed node is absent.");

            await MySqlGraphVersions
                .RequireAsync(
                    scope,
                    protection,
                    OperationBinding,
                    GraphVersionRole.Node,
                    _request.Operation.Key,
                    cancellationToken)
                .ConfigureAwait(false);

            Claims = _request.Changes is { } change
                ? GraphMutationValues.ReadChanges(
                    node.Source,
                    _request.Mapping,
                    change(new GraphDataChanges<TData>())
                    ?? throw new ArgumentException("The node data change callback returned null."),
                    Execution)
                : new GraphMutationValues.Input<TData>(_request.Mapping, _request.Values).Read(node.Source, Execution);

            var structural = (node.Source.GraphKey?.Properties ?? [])
                .Concat(node.Source.Key!.Properties)
                .Select(property => property.Metadata);

            if (Claims.Values.Keys.Any(property => property.IsPrimaryKey()
                || structural.Contains(property)
                || property.GetAfterSaveBehavior() is not PropertySaveBehavior.Save
                || node.Source.Roles.Any(role => role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation
                    && role.Properties.Any(mapped => ReferenceEquals(mapped.Metadata, property)))))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "Node data cannot change structural identity, proof components or a nonwritable destination.");
            }

            if (await Claims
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
            var originals = new List<MySqlGraphWriteProtection.ProtectedRow>();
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
                    && !original.Source.Roles.Any(role =>
                        role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation))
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

            await AffectReplacementAsync(node, Claims.Values, cancellationToken)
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

            var current = await MySqlGraphVersions
                .WithPrivateChangeAsync(
                    protection,
                    node,
                    async operationCancellationToken =>
                    {
                        var table = new MySqlGraphMutationTable(
                            node.Source.Metadata,
                            Binding.Context.GetService<ISqlGenerationHelper>());

                        var affected = await table
                            .UpdateAsync(
                                protection,
                                protection.LifecycleAddress(node),
                                Claims.Values,
                                operationCancellationToken)
                            .ConfigureAwait(false);

                        if (affected != 1)
                        {
                            throw Invalid("Node data update did not affect exactly its actual protected physical row.");
                        }

                        if (!await Claims
                            .MatchesAsync(protection, node, operationCancellationToken)
                            .ConfigureAwait(false))
                        {
                            throw Invalid("The actual stored node does not satisfy its updated mapped data.");
                        }

                        var after = await protection
                            .LifecycleNodeAsync(_request.Operation.Key, false, operationCancellationToken)
                            .ConfigureAwait(false);

                        if (after is null
                            && incident.Count != 0)
                        {
                            throw new GraphMutationRejectedException(
                                GraphMutationRejectionReason.NodeHasEdges,
                                "Node data withdrawal cannot implicitly detach surviving incident originals.");
                        }

                        return after;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            var final = new List<MySqlGraphWriteProtection.ProtectedRow>();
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

            MySqlGraphMutationGroup.MarkChanged(scope);

            return new GraphChangeReceipt(GraphChangeOutcome.Changed);
        }

        private List<GraphSourceDescriptor> DependencySources(
            GraphSourceDescriptor node
        )
        {
            var result = new List<GraphSourceDescriptor>();

            // WHY: DependencySources appends Binding.Descriptor.HostReadProofs entries directly in their existing
            // traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Binding.Descriptor.HostReadProofs.Count; index++)
            {
                var proof = Binding.Descriptor.HostReadProofs[index];

                if (!proof.Dependencies.Any(dependency => ReferenceEquals(dependency.Metadata, node.Metadata)))
                {
                    continue;
                }

                // WHY: DependencySources appends Binding.Descriptor.Sources entries directly in their existing
                // traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var sourceIndex = 0; sourceIndex < Binding.Descriptor.Sources.Count; sourceIndex++)
                {
                    var source = Binding.Descriptor.Sources[sourceIndex];

                    if (source.Kind is GraphSourceKind.Edge
                        && proof.SourcePaths.Contains(
                            source.Path,
                            StringComparer.Ordinal)
                        && !result.Contains(source))
                    {
                        result.Add(source);
                    }
                }
            }

            return result;
        }

        private ValueTask MergeAsync(
            List<MySqlGraphWriteProtection.ProtectedRow> target,
            IReadOnlyList<MySqlGraphWriteProtection.ProtectedRow> rows,
            CancellationToken cancellationToken
        )
        {
            cancellationToken.ThrowIfCancellationRequested();
            var stored = new HashSet<MySqlGraphStoredRowIdentity>(target.Select(Protection!.LifecycleStoredIdentity));

            // WHY: MergeAsync appends rows entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < rows.Count; index++)
            {
                if (stored.Add(Protection!.LifecycleStoredIdentity(rows[index])))
                {
                    target.Add(rows[index]);
                }
            }

            return ValueTask.CompletedTask;
        }
    }
}
