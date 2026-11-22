namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalVersions
{
    /// <summary>Captures the actual mapped instance authority before a graph or coordinated Host effect.</summary>
    internal static async ValueTask PrepareInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (store.Binding.Descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Instance
            && source.Roles.Any(role => role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation))))
        {
            return;
        }

        var state = s_consumption.GetValue(store, static _ => new Consumed());

        if (state.InstanceBefore is not null)
        {
            return;
        }

        using var actual = await InstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        if (actual is not null)
        {
            // WHY: The caller may release its source page before effects or native rollback.
            // This independent mapped before-image has its own counted snapshot ownership.
            state.InstanceBefore = new GraphRelationalMutationRow(actual.Source, actual.Values, store.Execution);
        }
    }

    /// <summary>Requires the real Host-generated successor and stable incarnation of a surviving instance.</summary>
    internal static async ValueTask VerifyInstanceAsync(
        GraphRelationalMutationStore store,
        CancellationToken cancellationToken
    )
    {
        if (!s_consumption.TryGetValue(store, out var state)
            || state.Ending
            || state.InstanceBefore is not { } before)
        {
            return;
        }

        using var after = await InstanceAsync(store, cancellationToken)
            .ConfigureAwait(false);

        if (after is not null)
        {
            if (!ReferenceEquals(before.Source, after.Source))
            {
                throw Invalid("The surviving mapped instance changed its actual optimistic owner source.");
            }

            var version = before
                .Source
                .Roles
                .SingleOrDefault(role => role.Kind is GraphRoleKind.Version)
                ?.Properties
                .Single()
                .Metadata;

            var incarnation = before
                .Source
                .Roles
                .SingleOrDefault(role => role.Kind is GraphRoleKind.Incarnation)
                ?.Properties
                .Single()
                .Metadata;

            if (version is not null
                && await store
                    .MatchAsync(
                        after,
                        new Dictionary<IProperty, object?> { [version] = before.Value(version) },
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("The affected Host-owned instance version did not advance; Graph cannot generate it.");
            }

            if (incarnation is not null
                && !ReferenceEquals(incarnation, version)
                && !await store
                    .MatchAsync(
                        after,
                        new Dictionary<IProperty, object?>
                        {
                            [incarnation] = before.Value(incarnation),
                        },
                        cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("An ordinary graph mutation changed its surviving instance's stable incarnation.");
            }
        }

        // WHY: A nested coordinated Host save can complete the same original mutation's
        // physical effect. Its verified successor is consumed once; a later child captures anew.
        before.Dispose();
        state.InstanceBefore = null;
    }
}

internal static partial class GraphRelationalVersions
{
    /// <summary>Defers surviving-instance successor checks only inside explicit verified lifetime retirement.</summary>
    internal static InstanceEnd BeginInstanceEnd(
        GraphRelationalMutationStore store
    ) => new(store);

    internal static bool IsEnding(
        GraphRelationalMutationStore store
    ) => s_consumption.TryGetValue(store, out var state) && state.Ending;

    internal sealed class InstanceEnd : IDisposable
    {
        private readonly Consumed _state;
        private readonly GraphRelationalMutationStore _store;
        private bool _disposed;

        internal InstanceEnd(
            GraphRelationalMutationStore store
        )
        {
            _store = store;
            _state = s_consumption.GetValue(store, static _ => new Consumed());

            if (_state.Ending)
            {
                throw Invalid("An instance lifetime cannot be ended by overlapping graph operations.");
            }

            _state.Ending = true;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _state.Ending = false;
        }

        /// <summary>Requires genuine final absence before accepting retirement of the mapped owner.</summary>
        internal async ValueTask CompleteAsync(
            CancellationToken cancellationToken
        )
        {
            using var remaining = await InstanceAsync(_store, cancellationToken)
                .ConfigureAwait(false);

            if (remaining is not null)
            {
                throw Invalid("The explicit instance end did not withdraw its actual persistent lifetime owner.");
            }

            _state.Ending = false;
            await VerifyInstanceAsync(_store, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
