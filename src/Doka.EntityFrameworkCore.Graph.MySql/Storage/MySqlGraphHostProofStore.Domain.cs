namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphHostProofStore
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Owns live metadata bindings; retained ledger stamps use scalar-only addresses.</summary>
    internal sealed class Domain
    {
        private readonly GraphInstanceKey _domainKey;
        private readonly IReadOnlyList<GraphSourceDescriptor>? _featureSources;

        internal Domain(
            GraphBinding binding,
            GraphHostReadProofDescriptor proof,
            GraphInstanceKey domainKey
        )
        {
            Binding = binding;
            Proof = proof;
            _domainKey = domainKey;
            Version = ResolveOwner(this, proof.VersionOwner, "PrivateVersion");
            var incarnation = ResolveOwner(this, proof.IncarnationOwner, "PrivateIncarnation");

            // WHY: One suitable nonreusing Host property may serve both roles. Component
            // identity must preserve that accepted combined token rather than invent stable-I rules.
            Incarnation = ReferenceEquals(Version.Property, incarnation.Property)
                && ReferenceEquals(Version.Range.Table.Metadata, incarnation.Range.Table.Metadata)
                    ? Version
                    : incarnation;

            var ranges = new List<Range>(proof.SourcePaths.Count + proof.Dependencies.Count);
            List<GraphSourceDescriptor>? features = null;

            // WHY: Bind declared source-path ranges in proof order before adding dependency ranges.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < proof.SourcePaths.Count; index++)
            {
                var path = proof.SourcePaths[index];
                var source = binding.Descriptor.Sources.Single(source => source.Path == path);
                ranges.Add(Range.ForSource(this, source));

                if (GraphSourceScope.IsAuxiliary(source.Kind))
                {
                    (features ??= []).Add(source);
                }
            }

            // WHY: Append declared dependency ranges after the source-path ranges in the proof storage layout.
            // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
            for (var index = 0; index < proof.Dependencies.Count; index++)
            {
                var dependency = proof.Dependencies[index];
                ranges.Add(Range.ForKey(this, dependency.Metadata, dependency.DomainKey));
            }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Ranges = Array.AsReadOnly(ranges.ToArray());
            _featureSources = features is null
                ? null

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                : Array.AsReadOnly(features.ToArray());
        }

        internal GraphBinding Binding { get; }

        internal GraphHostReadProofDescriptor Proof { get; }

        // WHY: Every reader receives a detached snapshot, so a Host parameter callback cannot alter the retained key.
        internal GraphInstanceKey DomainKey => GraphInstanceKey.FromTracked(
            Binding.Descriptor.GraphKeyType,
            CaptureDomain(Binding, Proof, _domainKey.UntypedValue));

        internal Component Version { get; }
        internal Component Incarnation { get; }
        internal IReadOnlyList<Range> Ranges { get; }

        /// <summary>Checks declared owner literals through the same native canonical-domain equality.</summary>
        internal async Task RequireOwnerDomainAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        )
        {
            await RequireAsync(Version.Range, operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);

            if (!ReferenceEquals(Version, Incarnation))
            {
                await RequireAsync(Incarnation.Range, operationCancellationToken: cancellationToken)
                    .ConfigureAwait(false);
            }

            async ValueTask RequireAsync(
                Range range,
                CancellationToken operationCancellationToken
            )
            {
                if (range.DomainKey is { } key
                    && !await MySqlGraphNativeLiteralEquality
                        .MatchAsync(
                            frame,
                            key,
                            range.DomainOperand ?? throw Invariant("The actual owner domain operand is absent."),
                            operationCancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Invariant("The selected owner does not contain the complete requested native domain.");
                }
            }
        }

        /// <summary>Matches complete captured graph operands through the existing native equality authority.</summary>
        internal async ValueTask<bool> SameGraphAsync(
            MySqlGraphMutationScope frame,
            Domain other,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(Binding, other.Binding))
            {
                return false;
            }

            if (DomainShape(Binding, Proof) is { } shape)
            {
                return await MySqlGraphNativeLiteralEquality
                        .CompareKeysAsync(
                            frame,
                            shape,
                            MySqlGraphProjection.Split(shape, DomainKey),
                            MySqlGraphProjection.Split(shape, other.DomainKey),
                            cancellationToken)
                        .ConfigureAwait(false)
                    == 0;
            }

            var property = FixedDomainProperty(Binding);
            var fact = Binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(candidate =>
                    candidate.EntityName == property.DeclaringType.Name && candidate.PropertyName == property.Name)
                ?? throw Invariant("A fixed graph operand has no captured native address declaration.");

            return await MySqlGraphNativeLiteralEquality
                .MatchMappedAsync(
                    frame,
                    property.GetRelationalTypeMapping(),
                    fact.Collation,
                    DomainKey.UntypedValue,
                    other.DomainKey.UntypedValue,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Acquires one genuine shared physical closure for this domain's declared auxiliary roots.</summary>
        internal async ValueTask<MySqlGraphFeatureProtection.Protection?> ProtectFeaturesAsync(
            MySqlGraphMutationScope frame,
            CancellationToken cancellationToken
        )
        {
            if (_featureSources is null)
            {
                return null;
            }

            return await MySqlGraphFeatureProtection
                .AcquireAsync(
                    frame,
                    Binding,
                    _domainKey,
                    _featureSources,
                    cancellationToken)
                .ConfigureAwait(false);
        }

        /// <summary>Requires the exact native closure and its originally borrowed canonical operand.</summary>
        internal void RequireFeatureRange(
            MySqlGraphFeatureProtection.Protection protection,
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        ) => protection.RequireCurrent(frame, Binding, source, _domainKey);
    }
}
