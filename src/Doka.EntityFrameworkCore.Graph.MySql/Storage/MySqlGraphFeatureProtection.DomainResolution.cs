namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphFeatureProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Owns all resolved domains and real native absence/range evidence until C has ended.</summary>
    internal sealed class DomainResolution : IDisposable
    {
        private readonly Builder _owner;
        private bool _invalidated;

        private DomainResolution(
            Builder owner,
            GraphSourceDescriptor source
        )
        {
            _owner = owner;
            Binding = owner.Binding;
            Source = source;
            Domains = Array.AsReadOnly(
                owner
                    .Domains
                    .Select(domain => GraphInstanceKey.FromTracked(Binding.Descriptor.GraphKeyType, domain.Value))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
        }

        /// <summary>Gets the actual definition whose native identity resolved these domains.</summary>
        internal GraphBinding Binding { get; }

        /// <summary>Gets the exact auxiliary source owning the frozen input.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets complete native-distinct canonical graph operands from the protected lookup.</summary>
        internal IReadOnlyList<GraphInstanceKey> Domains { get; }

        public void Dispose() => GraphReadCleanup.Throw(_owner.Release(null));

        /// <summary>Freezes the real mapped input before acquiring native parent and child closure.</summary>
        internal static async ValueTask<DomainResolution> ResolveAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            GraphSourceKey typedOwnerModel,
            CancellationToken cancellationToken
        )
        {
            RequireBinding(frame, binding);
            _ = GraphSourceScope.Resolve(binding.Descriptor, source);
            var role = GraphSourceScope.OwnerRole(source);
            var key = role.KeyBinding ?? throw Invariant("An auxiliary source has no complete owner input.");
            var frozen = GraphSourceKey.FromTracked(
                key.CanonicalType,
                MySqlGraphProjection.Compose(key, Snapshot(key, typedOwnerModel)));

            var owner = new Builder(frame, binding);

            try
            {
                // WHY: Protect the actual child input even when its parent is absent. A later
                // owned parent insertion cannot make a concurrently inserted child escape closure.
                await owner
                    .ProtectInputAsync(source, role, frozen, cancellationToken)
                    .ConfigureAwait(false);

                await owner
                    .ResolveAsync(source, frozen, cancellationToken)
                    .ConfigureAwait(false);

                return new DomainResolution(owner, source);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(owner.Release(primary));

                throw;
            }
        }

        /// <summary>Requires original closure provenance and lifetime after later owned data changes.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            GraphSourceDescriptor source
        )
        {
            if (_invalidated || !ReferenceEquals(Source, source))
            {
                throw Invariant("The native domain resolution is no longer available for this actual source.");
            }

            _owner.RequireCurrent(frame, binding);
        }

        /// <summary>Uses the shared final witness; no new baseline or cleanup-native probe is created.</summary>
        internal MySqlGraphHostProtectionRollback ReconcileRollback(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness
        )
        {
            _invalidated = true;

            if (_owner.IsDisposed
                || !ReferenceEquals(frame, _owner.Frame)
                || !ReferenceEquals(boundary, _owner.Frame.Boundary)
                || !boundary.HasQualifiedRollbackMarker
                || !boundary.MarkerRolledBack
                || !boundary.MarkerReleased
                || boundary.GatesReleased
                || boundary.CleanupFailures.Count != 0)
            {
                return MySqlGraphHostProtectionRollback.Unverified;
            }

            witness.RequireFor(frame);

            return witness is { Active: true, AddressFailure: null }
                ? MySqlGraphHostProtectionRollback.NativeLocksRetained
                : MySqlGraphHostProtectionRollback.Unverified;
        }
    }
}
