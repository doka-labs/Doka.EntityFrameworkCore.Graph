namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Coordinates owner validation, proof lifetimes and derived state on the original native store.</summary>
internal static partial class GraphRelationalMutationState
{
    internal static async ValueTask FinishAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken token
    )
    {
        s_lifecycles.TryGetValue(store, out var lifecycle);

        if (lifecycle is not null
            && await lifecycle
                .ContainsAsync(before, after, token)
                .ConfigureAwait(false))
        {
            return;
        }

        if (after is not null)
        {
            await GraphRelationalConfiguredValues
                .ValidateOwnerAsync(store, after, token)
                .ConfigureAwait(false);
        }

        await GraphRelationalVersions
            .FinishOwnerAsync(store, before, after, token)
            .ConfigureAwait(false);

        await GraphRelationalAdjacencyState
            .FinishAsync(store, before, after, token)
            .ConfigureAwait(false);

        lifecycle?.Record(before, after);
    }

    internal static ValueTask RequireVersionsAsync(
        GraphRelationalMutationStore store,
        IReadOnlyList<GraphVersionState> versions,
        GraphVersionRole role,
        object? ownerKey,
        CancellationToken token
    ) =>
        GraphRelationalVersions.RequireAsync(store, versions, role, ownerKey, token);

    internal static ValueTask RecordChangedAsync(
        GraphRelationalMutationStore store,
        GraphSourceKind kind,
        object ownerKey,
        CancellationToken token
    )
    {
        ArgumentNullException.ThrowIfNull(ownerKey);
        var expectedType = kind switch
        {
            GraphSourceKind.Node or GraphSourceKind.HostNode => store.Binding.Descriptor.NodeKeyType,
            GraphSourceKind.Edge => store.Binding.Descriptor.EdgeKeyType,
            GraphSourceKind.Instance => store.Binding.Descriptor.GraphKeyType,
            _ => throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "An instance revision requires an actual structural owner change."),
        };

        if (!expectedType.IsInstanceOfType(ownerKey))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The changed owner differs from its declared canonical key type.");
        }

        return FinishInstanceAsync(token);

        async ValueTask FinishInstanceAsync(
            CancellationToken operationToken
        )
        {
            await GraphRelationalVersions
                .VerifyInstanceAsync(store, operationToken)
                .ConfigureAwait(false);

            await GraphRelationalVersions
                .AdvanceInstanceAsync(store, operationToken)
                .ConfigureAwait(false);
        }
    }

    /// <summary>Releases only operation-local proof bookkeeping after native reconciliation has finished.</summary>
    internal static void Close(
        GraphRelationalMutationStore store
    ) => GraphRelationalVersions.Close(store);
}
