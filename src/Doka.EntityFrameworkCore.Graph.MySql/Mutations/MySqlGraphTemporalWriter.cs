namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphMutationExecutor : IGraphTemporalMutationExecutor
{
    public GraphSupport InspectTemporalSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool node,
        GraphAvailabilityMutationOperation operation,
        string? durationName
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        => MySqlGraphTemporalWriter.Inspect<TGraphKey, TNodeKey, TEdgeKey>(binding, node, durationName);

    public Task<GraphChangeReceipt> ChangeTemporalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
        => MySqlGraphMutationBoundaryRunner.RunAsync(
            new MySqlGraphTemporalWriter.Unit<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                cancellationToken),
            cancellationToken);
}

/// <summary>Applies feature plans under the existing physical protection, version and proof owners.</summary>
internal static class MySqlGraphTemporalWriter
{
    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool node,
        string? durationName
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var support = GraphQueryQualification.Combine(
            GraphMutationExecutor.InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                GraphEdgeMutationOperation.Ensure,
                null,
                null,
                explicitTemporalOperation: true),
            MySqlGraphEdgeWriter.Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                GraphEdgeMutationOperation.Ensure,
                null,
                null,
                !node));

        var sources = binding.Descriptor.Sources.Where(source => node
            ? source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode
            : source.Kind is GraphSourceKind.Edge);

        var mapped = sources.Any(source => durationName is null
            ? source.Roles.Any(role => role.Kind is GraphRoleKind.ValidityStart or GraphRoleKind.ValidityPresence)
            : source.Roles.Any(role => role.Name == durationName
                && role.Kind is GraphRoleKind.DurationWrite or GraphRoleKind.DurationRead));

        return mapped
            ? support
            : GraphQueryQualification.Combine(
                support,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedWritableTemporalRoleRequired")]));
    }

    internal static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    internal sealed class Unit<TGraphKey, TNodeKey, TEdgeKey>
        : MySqlGraphLifecycleUnit<TGraphKey, GraphChangeReceipt>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey> _request;

        internal Unit(
            GraphTemporalMutationRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        ) : base(request.Binding, cancellationToken)
        {
            _request = request;
        }

        public override async ValueTask<GraphChangeReceipt> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            MySqlGraphWriteProtection.ProtectedRow owner;

            if (_request.Edge is { } edge)
            {
                await ReadRuntimeAsync(scope, cancellationToken)
                    .ConfigureAwait(false);

                await ProtectSourceClosureAsync(scope, cancellationToken)
                    .ConfigureAwait(false);

                Protection = SourceGuard is { } guard
                    ? await MySqlGraphWriteProtection
                        .LocalAsync(scope, edge, guard, cancellationToken, OwnProtection)
                        .ConfigureAwait(false)
                    : await MySqlGraphWriteProtection
                        .LocalAsync(scope, edge, cancellationToken, OwnProtection)
                        .ConfigureAwait(false);

                owner = Protection.Originals.Count == 1
                    ? Protection.Originals[0]
                    : throw new GraphReferenceException(GraphReferenceRole.Edge, "The addressed edge is absent.");

                await MySqlGraphVersions
                    .RequireAsync(
                        scope,
                        Protection,
                        OperationBinding,
                        GraphVersionRole.Edge,
                        edge.Key,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                await ProtectAsync(scope, _request, cancellationToken)
                    .ConfigureAwait(false);

                owner = await Protection!
                        .LifecycleNodeAsync(_request.Node!.Key, true, cancellationToken)
                        .ConfigureAwait(false)
                    ?? throw new GraphReferenceException(GraphReferenceRole.Node, "The addressed node is absent.");

                await MySqlGraphVersions
                    .RequireAsync(
                        scope,
                        Protection,
                        OperationBinding,
                        GraphVersionRole.Node,
                        _request.Node.Key,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var protection = Protection!;
            await protection
                .PrepareOwnerFeaturesAsync(owner, cancellationToken)
                .ConfigureAwait(false);

            using var plan = await MySqlGraphTemporalWritePlan
                .CreateAsync(
                    protection,
                    owner,
                    _request.Operation,
                    _request.Windows,
                    _request.DurationName,
                    _request.Profile,
                    _request.Constant,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!plan.Changed)
            {
                SealSourceBefore();
                await VerifyFeatureProofsAsync(false, cancellationToken)
                    .ConfigureAwait(false);

                return new GraphChangeReceipt(GraphChangeOutcome.Unchanged);
            }

            await AffectAsync(owner, cancellationToken)
                .ConfigureAwait(false);

            await plan
                .RequireAffectedAsync(
                    async (source, values, operationCancellationToken) =>
                    {
                        await AffectAsync(source, values, operationCancellationToken)
                            .ConfigureAwait(false);
                    },
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            RequireAtomicEffects(scope);
            SealSourceBefore();
            var reference = _request.Edge is not null
                ? await MySqlGraphEdgeWriter
                    .ReferenceAsync<TGraphKey, TNodeKey, TEdgeKey>(
                        OperationBinding,
                        protection,
                        owner,
                        cancellationToken)
                    .ConfigureAwait(false)
                : default;

            if (owner.Source.Kind is GraphSourceKind.Edge
                && Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .RemoveOriginalAsync(
                        protection,
                        owner.Source,
                        owner.Root,
                        owner.Values,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            var current = await MySqlGraphVersions
                .WithPrivateChangeAsync(
                    protection,
                    owner,
                    async operationCancellationToken =>
                    {
                        // WHY: WithPrivateChangeAsync awaits this callback before the outer scope disposes plan.
                        // ReSharper disable once AccessToDisposedClosure
                        await plan
                            .ApplyAsync(operationCancellationToken)
                            .ConfigureAwait(false);

                        var after = await protection
                                .ReloadOriginalAsync(owner, operationCancellationToken)
                                .ConfigureAwait(false)
                            ?? throw Invalid("A temporal mutation withdrew its owning node or edge.");

                        await MySqlGraphConfiguredValueValidation
                            .ValidateOriginalAsync(protection, after, operationCancellationToken)
                            .ConfigureAwait(false);

                        return after;
                    },
                    cancellationToken)
                .ConfigureAwait(false);

            if (current is not null
                && current.Source.Kind is GraphSourceKind.Edge
                && Binding.Descriptor.Adjacency is not null)
            {
                await MySqlGraphAdjacencyStore
                    .PutOriginalAsync(
                        protection,
                        current.Source,
                        current.Root,
                        current.Values,
                        cancellationToken,
                        republish: true)
                    .ConfigureAwait(false);
            }

            await VerifyFeatureProofsAsync(true, cancellationToken)
                .ConfigureAwait(false);

            if (_request.Edge is not null)
            {
                await MySqlGraphMutationGroup
                    .Record(
                        scope,
                        new GraphDirectEdgeChange<TGraphKey, TNodeKey, TEdgeKey>(
                            0,
                            GraphDirectEdgeChangeKind.DataChanged,
                            reference),
                        operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                MySqlGraphMutationGroup.MarkChanged(scope);
            }

            return new GraphChangeReceipt(GraphChangeOutcome.Changed);
        }
    }
}
