namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class GraphRelationalAdjacencyState
{
    private static readonly ConditionalWeakTable<GraphRelationalMutationStore, Suspension> s_suspensions = new();

    /// <summary>Withdraws dependents after this same protected store's complete before-definition validation.</summary>
    internal static async ValueTask<Suspension> SuspendPreparedDefinitionAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Adjacency is null)
        {
            return Suspension.None;
        }

        if (s_suspensions.TryGetValue(store, out _))
        {
            throw Invalid("A protected Host transition already owns this scope's derived suspension.");
        }

        await store
            .PrepareDatabaseBeforeImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        // WHY: The caller already validated this store before capturing it's frozen before images.
        // No authoritative or adjacency transition intervenes. Repeating that full validation
        // would rescan the same protected population before the Host callback can begin.
        store.Execution.Retain(1);
        var owner = new Suspension(store);

        try
        {
            s_suspensions.Add(store, owner);
            await ClearAllAsync(store, cancellationToken)
                .ConfigureAwait(false);

            return owner;
        }
        catch
        {
            owner.Dispose();

            throw;
        }
    }

    private static bool Suspended(
        GraphRelationalMutationStore store
    ) => s_suspensions.TryGetValue(store, out var suspension) && !suspension.Completed;

    /// <summary>Distinguishes an ended mapped instance from a fixed graph and a current replacement owner.</summary>
    private static async ValueTask<bool> InstanceRetiredAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        var mapped = false;
        var sources = store.Binding.Descriptor.Sources;

        // WHY: Keep ordered index access to check configured instance populations in their frozen source order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < sources.Count; index++)
        {
            var source = sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            mapped = true;

            await foreach (var row in store
                .ReadRowsAsync(
                    source,
                    null,
                    null,
                    null,
                    cancellationToken,
                    maximumRows: 1)

                // WHY: ReadRowsAsync already receives the same token;
                // keep the enumeration cancellation contract explicit.
                // ReSharper disable once RedundantWithCancellation
                .WithCancellation(cancellationToken)
                .ConfigureAwait(false))
            {
                row.Dispose();

                return false;
            }
        }

        return mapped;
    }

    /// <summary>
    /// Owns only coordination state; the original native store retains rollback and transaction ownership.
    /// </summary>
    internal sealed class Suspension : IDisposable
    {
        internal static readonly Suspension None = new(null);
        private readonly GraphRelationalMutationStore? _store;
        private bool _disposed;

        internal Suspension(
            GraphRelationalMutationStore? store
        )
        {
            _store = store;
        }

        internal bool Completed { get; private set; }

        /// <summary>
        /// Releases coordination only; failed forward work is restored by the original native boundary.
        /// </summary>
        public void Dispose()
        {
            if (_store is null || _disposed)
            {
                return;
            }

            _disposed = true;
            s_suspensions.Remove(_store);
            _store.Execution.Release(1);
        }

        /// <summary>
        /// Repopulates and verifies the same retained generations after the actual Host save finishes.
        /// </summary>
        internal async Task CompleteAsync(
            CancellationToken cancellationToken
        )
        {
            if (_store is null)
            {
                return;
            }

            ObjectDisposedException.ThrowIf(_disposed, this);

            if (Completed)
            {
                throw Invalid("A derived Host transition can publish completion only once.");
            }

            if (await InstanceRetiredAsync(_store, cancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: The broad Host plan may retire the instance while per-row maintenance is
                // suspended. Native final absence, rather than a tracker hint, decides retirement.
                await RequireRetiredPopulationAsync(_store, cancellationToken)
                    .ConfigureAwait(false);

                await EndAsync(_store, cancellationToken)
                    .ConfigureAwait(false);
            }
            else
            {
                // WHY: The before phase already withdrew its complete validated relation. Clearing
                // again here could erase an unexpected Host-side derived write instead of rejecting it.
                await PopulateRetainedAsync(_store, cancellationToken)
                    .ConfigureAwait(false);
            }

            Completed = true;
        }
    }
}
