namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Coordinates owner validation, proof lifetimes and derived state on the original native store.</summary>
internal static partial class GraphRelationalMutationState
{
    internal static async ValueTask FinishAsync(
        GraphRelationalMutationStore store,
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    )
    {
        s_lifecycles.TryGetValue(store, out var lifecycle);

        if (lifecycle is not null
            && await lifecycle
                .ContainsAsync(before, after, cancellationToken)
                .ConfigureAwait(false))
        {
            return;
        }

        if (after is not null)
        {
            await GraphRelationalConfiguredValues
                .ValidateOwnerAsync(store, after, cancellationToken)
                .ConfigureAwait(false);
        }

        await GraphRelationalVersions
            .FinishOwnerAsync(store, before, after, cancellationToken)
            .ConfigureAwait(false);

        await GraphRelationalAdjacencyState
            .FinishAsync(store, before, after, cancellationToken)
            .ConfigureAwait(false);

        lifecycle?.Record(before, after);
    }

    internal static ValueTask RequireVersionsAsync(
        GraphRelationalMutationStore store,
        IReadOnlyList<GraphVersionState> versions,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    ) => GraphRelationalVersions.RequireAsync(store, versions, role, ownerKey, cancellationToken);

    internal static ValueTask RecordChangedAsync(
        GraphRelationalMutationStore store,
        GraphSourceKind kind,
        GraphSourceKey ownerKey,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(ownerKey);

        return RecordChangedAsync(store, kind, ownerKey.UntypedValue.GetType(), cancellationToken);
    }

    /// <summary>Records a direct change of an owner whose key type the typed caller supplies statically.</summary>
    internal static ValueTask RecordChangedAsync<TKey>(
        GraphRelationalMutationStore store,
        GraphSourceKind kind,
        CancellationToken cancellationToken
    )
        where TKey : notnull => RecordChangedAsync(store, kind, typeof(TKey), cancellationToken);

    private static ValueTask RecordChangedAsync(
        GraphRelationalMutationStore store,
        GraphSourceKind kind,
        Type ownerKeyType,
        CancellationToken cancellationToken
    )
    {
        var expectedType = kind switch
        {
            GraphSourceKind.Node or GraphSourceKind.HostNode => store.Binding.Descriptor.NodeKeyType,
            GraphSourceKind.Edge => store.Binding.Descriptor.EdgeKeyType,
            _ => throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "An instance revision requires an actual structural owner change."),
        };

        if (!expectedType.IsAssignableFrom(ownerKeyType))
        {
            throw new GraphMutationRejectedException(
                GraphMutationRejectionReason.StateInvariantViolation,
                "The changed owner differs from its declared canonical key type.");
        }

        return RecordInstanceChangedAsync(store, cancellationToken);
    }

    /// <summary>Records an actual direct change of the store's own graph instance.</summary>
    internal static async ValueTask RecordInstanceChangedAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        await GraphRelationalVersions
            .VerifyInstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        await GraphRelationalVersions
            .AdvanceInstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Releases only operation-local proof bookkeeping after native reconciliation has finished.</summary>
    internal static void Close(
        GraphRelationalMutationStore store
    ) => GraphRelationalVersions.Close(store);
}
