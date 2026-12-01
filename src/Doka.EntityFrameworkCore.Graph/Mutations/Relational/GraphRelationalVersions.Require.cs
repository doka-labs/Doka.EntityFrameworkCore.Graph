namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalVersions
{
    private static readonly ConditionalWeakTable<GraphRelationalMutationStore, Consumed> s_consumption = new();

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    internal static async Task RequireAsync(
        GraphRelationalMutationStore store,
        IReadOnlyList<GraphVersionState> expected,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    )
    {
        if (expected.Count == 0
            && !HasStoredVersions(store))
        {
            return;
        }

        if (store.Binding.Descriptor.PrivateInstanceProofs is not null)
        {
            await RequirePrivateInitializedAsync(store, null, cancellationToken)
                .ConfigureAwait(false);
        }

        await PrepareInstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        using var instance = await InstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        if (instance?.Source.PrivateProofs is not null)
        {
            await RequirePrivateInitializedAsync(store, instance, cancellationToken)
                .ConfigureAwait(false);
        }

        using var owner = role switch
        {
            GraphVersionRole.Edge when ownerKey is not null => await GraphRelationalMutationRows
                .FindAsync(
                    store,
                    store.GraphKey,
                    GraphSourceKind.Edge,
                    ownerKey,
                    cancellationToken)
                .ConfigureAwait(false),
            GraphVersionRole.Node when ownerKey is not null => await GraphRelationalMutationRows
                .FindNodeAsync(
                    store,
                    store.GraphKey,
                    ownerKey,
                    cancellationToken)
                .ConfigureAwait(false),
            _ => null,
        };

        if (owner?.Source.PrivateProofs is not null)
        {
            await RequirePrivateInitializedAsync(store, owner, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: Keep ordered index access to validate transported requirements in their supplied order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < expected.Count; index++)
        {
            var requirement = expected[index];

            RequireAddressed(store, requirement, role);

            if (requirement.Role is GraphVersionRole.Instance
                && s_consumption.TryGetValue(store, out var consumed)
                && consumed.Values.ContainsKey(requirement))
            {
                continue;
            }

            GraphVersionState actual;

            try
            {
                actual = await CaptureAsync(
                        store,
                        requirement.Role,
                        requirement.Role is GraphVersionRole.Instance
                            ? null
                            : ownerKey,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (GraphReferenceException)
            {
                throw Conflict("The supplied optimistic proof's addressed owner is no longer present.");
            }

            RequireSameOwner(requirement, actual);

            await RequireProofAsync(store, requirement.Version, actual.Version, cancellationToken)
                .ConfigureAwait(false);

            await RequireProofAsync(store, requirement.Incarnation, actual.Incarnation, cancellationToken)
                .ConfigureAwait(false);

            if (requirement.InstanceIncarnation is null != actual.InstanceIncarnation is null)
            {
                throw Conflict("The supplied proof has another graph-instance incarnation requirement.");
            }

            if (requirement.InstanceIncarnation is { } supplied
                && actual.InstanceIncarnation is { } observed)
            {
                await RequireProofAsync(store, supplied, observed, cancellationToken)
                    .ConfigureAwait(false);
            }

            for (var identity = 0; identity < actual.LogicalIdentity.Count; identity++)
            {
                await RequireIdentityAsync(
                        store,
                        requirement.LogicalIdentity[identity],
                        actual.LogicalIdentity[identity],
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            await RequireGraphAsync(store, requirement, actual, cancellationToken)
                .ConfigureAwait(false);

            // WHY: Native graph equality and the exact transported coordinate layout are separate checks.
            RequireGraphLayout(requirement, actual);

            if (requirement.Role is GraphVersionRole.Instance)
            {
                RecordConsumed(store, requirement);
            }
        }
    }

    private static bool HasStoredVersions(
        GraphRelationalMutationStore store
    ) => store.Binding.Descriptor.PrivateInstanceProofs is not null
        || store.Binding.Descriptor.Sources.Any(source => source.PrivateProofs is not null
            || (source.Kind is GraphSourceKind.Instance
                && source.Roles.Any(sourceRole =>
                    sourceRole.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)));

    private static void RequireAddressed(
        GraphRelationalMutationStore store,
        GraphVersionState requirement,
        GraphVersionRole role
    )
    {
        if (requirement.Role is not GraphVersionRole.Instance
            && requirement.Role != role)
        {
            throw Conflict("The supplied optimistic proof addresses another logical owner role.");
        }

        if (!store.Binding.ReferenceDomain.Equals(requirement.Domain))
        {
            throw Conflict("The supplied optimistic proof belongs to another captured graph store or definition.");
        }
    }

    private static void RequireSameOwner(
        GraphVersionState requirement,
        GraphVersionState actual
    )
    {
        if (requirement.Source != actual.Source
            || requirement.Kind != actual.Kind
            || requirement.Graph.Count != actual.Graph.Count
            || requirement.LogicalIdentity.Count != actual.LogicalIdentity.Count)
        {
            throw Conflict("The supplied proof has another complete logical owner identity.");
        }
    }

    private static void RequireGraphLayout(
        GraphVersionState requirement,
        GraphVersionState actual
    )
    {
        // WHY: Compare aligned transported graph coordinates directly before accepting the version proof.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var field = 0; field < actual.Graph.Count; field++)
        {
            if (requirement.Graph[field].Property != actual.Graph[field].Property)
            {
                throw Conflict("The transported graph key has another canonical coordinate layout.");
            }
        }
    }

    private static void RecordConsumed(
        GraphRelationalMutationStore store,
        GraphVersionState requirement
    )
    {
        var state = s_consumption.GetValue(store, static _ => new Consumed());
        store.Execution.Retain(1);

        try
        {
            if (!state.Values.TryAdd(requirement, store.Execution))
            {
                store.Execution.Release(1);
            }
        }
        catch
        {
            store.Execution.Release(1);

            throw;
        }
    }

    internal static void Close(
        GraphRelationalMutationStore store
    )
    {
        if (s_consumption.TryGetValue(store, out var state))
        {
            s_consumption.Remove(store);
            state.InstanceBefore?.Dispose();
            state.InstanceBefore = null;

            foreach (var execution in state.Values.Values)
            {
                execution.Release(1);
            }

            state.Values.Clear();
        }
    }

    private static GraphMutationRejectedException Conflict(
        string message
    ) => new(GraphMutationRejectionReason.VersionConflict, message);

    private sealed class Consumed
    {
        internal GraphRelationalMutationRow? InstanceBefore { get; set; }
        internal bool Ending { get; set; }

        internal Dictionary<GraphVersionState, GraphExecutionScope> Values { get; } =
            new(ReferenceEqualityComparer.Instance);
    }
}
