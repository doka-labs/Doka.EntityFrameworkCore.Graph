namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Runs index publication on the registered provider's existing protected mutation owner.</summary>
internal static class GraphNodeIndexLifecycle
{
    /// <summary>Awaits one mapped transition and its actual provider-owned completion or rollback boundary.</summary>
    internal static Task<TResult> RunAsync<TGraphKey, TResult>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeIndexDescriptor index,
        [InstantHandle(RequireAwait = true)]
        Func<GraphRelationalReadSession, GraphRelationalMutationBoundary, CancellationToken, ValueTask<TResult>> action,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        ArgumentNullException.ThrowIfNull(action);
        cancellationToken.ThrowIfCancellationRequested();
        binding.Validate();

        if (binding.Restricted
            || binding.Descriptor.NodeIndexes.All(candidate => !ReferenceEquals(candidate, index)))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "Index lifecycle operations require the unrestricted mapped index of this exact graph definition.");
        }

        return binding.ResolveExecutor() is IGraphNodeIndexLifecycleExecutor executor
            ? executor.RunNodeIndexAsync(binding, index, action, cancellationToken)
            : throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The registered provider does not support protected node-index lifecycle operations.");
    }
}
