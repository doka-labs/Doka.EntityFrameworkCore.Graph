namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostDomainProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    private sealed partial class PreparedDomain
    {
        // WHY: The field keyword would drop readonly; a get-only class property gets a mutable backing field.
        // ReSharper disable once ReplaceWithFieldKeyword
        private readonly GraphInstanceKey _graphOperand;
        private SnapshotHeader? _header;
        private MySqlGraphHostProofStore.CurrentComponent? _incarnation;
        private MySqlGraphHostProofStore.CurrentComponent? _version;

        internal PreparedDomain(
            DomainRequest request,
            GraphInstanceKey? graphOperand = null
        )
        {
            Request = request;
            _graphOperand = GraphInstanceKey.FromTracked(
                request.Binding.Descriptor.GraphKeyType,
                MySqlGraphHostProofStore.CaptureDomain(
                    request.Binding,
                    request.Proof,
                    (graphOperand ?? request.DomainKey).UntypedValue));
        }

        internal DomainRequest Request { get; }
        internal MySqlGraphHostProofStore.Component Version => Request.Storage.Version;
        internal MySqlGraphHostProofStore.Component Incarnation => Request.Storage.Incarnation;
        internal IReadOnlyList<MySqlGraphHostProofStore.Range> Ranges => Request.Storage.Ranges;
        internal MySqlGraphFeatureProtection.Protection? Features { get; private set; }
        internal SnapshotHeader Header => _header ?? throw Invariant("The original ordinary header is absent.");

        private GraphInstanceKey GraphOperand => GraphInstanceKey.FromTracked(
            Request.Binding.Descriptor.GraphKeyType,
            MySqlGraphHostProofStore.CaptureDomain(
                Request.Binding,
                Request.Proof,
                _graphOperand.UntypedValue));

        internal async Task ProtectFeaturesAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        ) => Features = await Request
            .Storage
            .ProtectFeaturesAsync(frame, cancellationToken)
            .ConfigureAwait(false);

        internal Exception? ReleaseFeatures(
            Exception? failure
        )
        {
            var features = Features;
            Features = null;

            return features?.Release(failure) ?? failure;
        }

        internal void Capture(
            MySqlGraphHostProofStore.CurrentComponent version,
            MySqlGraphHostProofStore.CurrentComponent incarnation,
            object?[] baseline
        )
        {
            _version = version;
            _incarnation = incarnation;
            _header = new SnapshotHeader(
                Snapshot(Version.Property, baseline[0]),
                Snapshot(Incarnation.Property, baseline[1]));
        }

        internal DomainWitness Witness(
            MySqlGraphMutationScope frame,
            object?[] baseline
        )
        {
            var versionProperty = Version.Property;
            var incarnationProperty = Incarnation.Property;
            var version = _version ?? throw Invariant("The protected current version is absent.");

            if (_incarnation is null)
            {
                throw Invariant("The protected current incarnation is absent.");
            }

            return new DomainWitness(frame, Request, versionProperty, incarnationProperty, baseline, version);
        }

        internal async ValueTask<IReadOnlyList<SnapshotAnchor>> SelectAnchorsAsync(
            MySqlGraphMutationScope frame,
            IReadOnlyList<PreparedDomain> domains,
            CancellationToken cancellationToken
        )
        {
            var required = new HashSet<GraphSourceDescriptor>(ReferenceEqualityComparer.Instance);

            // WHY: SelectAnchorsAsync appends Request.Addresses entries directly in their existing traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Request.Addresses.Count; index++)
            {
                var chain = GraphSourceScope.Resolve(Request.Binding.Descriptor, Request.Addresses[index].Source);

                // WHY: SelectAnchorsAsync appends chain entries directly in their existing traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var level = 0; level < chain.Count; level++)
                {
                    required.Add(chain[level]);
                    AddPrincipal(chain[level].SourceKey);
                    AddPrincipal(chain[level].TargetKey);
                }
            }

            List<SnapshotAnchor> selected = [];

            // WHY: SelectAnchorsAsync walks domains in stored order, completing each native operation before
            // advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < domains.Count; index++)
            {
                var domain = domains[index];

                if (!ReferenceEquals(Request.Binding, domain.Request.Binding)
                    || (required.Count != 0 && required.All(source => !Covers(domain.Request.Proof, source)))
                    || (required.Count == 0 && !ReferenceEquals(this, domain)))
                {
                    continue;
                }

                if (ReferenceEquals(this, domain)
                    || await Request
                        .Storage
                        .SameGraphAsync(frame, domain.Request.Storage, cancellationToken)
                        .ConfigureAwait(false))
                {
                    selected.Add(new SnapshotAnchor(domain, domain.Header));
                }
            }

            // WHY: Check every required source against the selected closed proof anchors before returning them.
            // ReSharper disable once ForeachCanBeConvertedToQueryUsingAnotherGetEnumerator
            foreach (var source in required)
            {
                if (selected.All(anchor => !Covers(anchor.Domain.Request.Proof, source)))
                {
                    throw Invariant("An ordinary owner source lacks its explicitly closed graph-domain header.");
                }
            }

            return selected.AsReadOnly();

            void AddPrincipal(
                GraphKeyDescriptor? key
            )
            {
                if (key?.PrincipalSourcePath is { } path)
                {
                    required.Add(Request.Binding.Descriptor.Sources.Single(source => source.Path == path));
                }
            }
        }
    }
}
