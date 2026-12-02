namespace Doka.EntityFrameworkCore.Graph;

internal static class GraphVersionOperations
{
    internal static GraphNodeVersion<TGraphKey, TNodeKey> Node<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var identity = Identity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

        return new GraphNodeVersion<TGraphKey, TNodeKey>(state, identity.Graph, identity.Node.Value);
    }

    internal static GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey> Edge<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var identity = Identity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

        return new GraphEdgeVersion<TGraphKey, TNodeKey, TEdgeKey>(state, identity.Graph, identity.Edge.Value);
    }

    internal static GraphInstanceVersion<TGraphKey> Instance<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var identity = Identity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

        return new GraphInstanceVersion<TGraphKey>(state, identity.Graph);
    }

    private static GraphVersionIdentityValues<TGraphKey, TNodeKey, TEdgeKey> Identity<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => (binding.ResolveExecutor() as IGraphVersionExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The selected provider does not bind transported canonical version identities."))
        .BindVersionIdentity<TGraphKey, TNodeKey, TEdgeKey>(binding, state);

    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();

        return binding.FindExecutor() is IGraphVersionExecutor executor
            ? executor.InspectVersionSupport<TGraphKey, TNodeKey, TEdgeKey>(binding, role)
            : new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("VersionExecutorRequired")]);
    }

    internal static Task<GraphVersionState> ReadAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionRole role,
        GraphSourceKey? key,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        cancellationToken.ThrowIfCancellationRequested();
        binding.HostBinding.ValidateReferenceAddress();
        var executor = binding.ResolveExecutor() as IGraphVersionExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "The selected provider does not supply current optimistic proof reads.");

        GraphQueryQualification.EnsureExecutable(
            executor.InspectVersionSupport<TGraphKey, TNodeKey, TEdgeKey>(binding, role));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.Version,
            binding.Descriptor.ProviderName,
            (Executor: executor, Binding: binding, Role: role, Key: key),
            static (state, operationCancellationToken) =>
                state.Executor.ReadVersionAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    state.Binding,
                    state.Role,
                    state.Key,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    internal static GraphMutationBinding<TGraphKey> Bind<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphVersionState state,
        GraphVersionRole role
    )
        where TGraphKey : notnull
    {
        binding.Validate();

        if (state.Role != role
            || !binding.HostBinding.ReferenceDomain.Equals(state.Domain))
        {
            throw new ArgumentException("The version belongs to another role, definition or store.", nameof(state));
        }

        return binding.WithVersion(state);
    }
}
