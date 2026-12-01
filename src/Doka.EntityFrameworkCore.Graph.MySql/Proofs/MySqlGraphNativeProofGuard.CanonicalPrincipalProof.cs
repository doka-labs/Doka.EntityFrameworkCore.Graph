namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeProofGuard
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Retains an exact endpoint purpose under already selected original source-proof headers.</summary>
    /// <remarks>
    /// The actual WP owner retains physical protection; this subcap creates no native-only obligation.
    /// </remarks>
    internal sealed class CanonicalPrincipalProof
    {
        private CanonicalPrincipalProof(
            SourceRead headers,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            IReadOnlyList<Observation> observations
        )
        {
            Headers = headers;
            Observations = observations;
            Dependent = dependent;
            Endpoint = endpoint;
        }

        /// <summary>Gets only the original selected header owner, with unchanged Graph-read semantics.</summary>
        internal SourceRead Headers { get; }

        /// <summary>Gets the original Host-proof guard; native-only write-protection purposes have no Host read
        /// capability.</summary>
        internal MySqlGraphNativeProofGuard Guard => Headers.Guard;

        /// <summary>Gets the exact native frame.</summary>
        internal MySqlGraphMutationScope Frame => Headers.Frame;

        /// <summary>Gets the already admitted definition.</summary>
        internal GraphBinding Binding => Headers.Binding;

        /// <summary>Gets the actual dependent source that declares this endpoint.</summary>
        private GraphSourceDescriptor Dependent { get; }

        /// <summary>Gets the exact declared endpoint and complete FK binding.</summary>
        private GraphKeyDescriptor Endpoint { get; }

        /// <summary>Gets the canonical Host-principal source, independently of its Graph filter.</summary>
        internal GraphSourceDescriptor Source => Headers.Source;

        /// <summary>Gets retained original proof observations without exposing writable baseline data.</summary>
        internal IReadOnlyList<Observation> Observations { get; }

        internal static async ValueTask<CanonicalPrincipalProof> BindAsync(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            GraphSourceDescriptor principal,
            CancellationToken cancellationToken
        )
        {
            guard.RequireSourceBefore();
            owner.ValidateSourceGuard(guard._scope, guard);
            var definition = owner.Binding.Descriptor;

            RequireDeclaredEndpoint(definition, dependent, endpoint, principal);

            if (guard._readingSourceBefore)
            {
                throw Invariant("Await the actual protected source observation before binding a principal purpose.");
            }

            guard._readingSourceBefore = true;

            try
            {
                var (headers, dependentHeaders) = FindHeaders(guard, owner, principal, dependent);

                if (dependentHeaders is null
                    && definition.HostReadProofs.Any(proof =>
                        proof.SourcePaths.Contains(dependent.Path, StringComparer.Ordinal)
                        || ReferenceEquals(proof.OwnerSource, dependent)))
                {
                    throw Invariant("The canonical owner lost its declared original source-proof selection.");
                }

                var observations = new List<Observation>(
                    headers.Observations.Count
                    + (dependentHeaders?.Observations.Count ?? 0));

                var seen = new HashSet<Observation>(ReferenceEqualityComparer.Instance);
                Add(headers);

                if (dependentHeaders is not null)
                {
                    Add(dependentHeaders);
                }

                // WHY: Source coverage protects the unfiltered domain and selected canonical
                // writes. Borrow the original selection; this purpose must never capture another B.
                await guard
                    .RequirePredecessorsAsync(observations, cancellationToken)
                    .ConfigureAwait(false);

                guard.RequireSourceBefore();
                var result = new CanonicalPrincipalProof(headers, dependent, endpoint, observations.AsReadOnly());
                result.ValidateCurrent(guard._scope, principal);

                return result;

                void Add(
                    SourceRead read
                )
                {
                    read.ValidateOwner(owner);

                    // WHY: BindAsync appends read.Observations entries directly in their existing traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var index = 0; index < read.Observations.Count; index++)
                    {
                        var observation = read.Observations[index];

                        if (seen.Add(observation))
                        {
                            observations.Add(observation);
                        }
                    }
                }
            }
            finally
            {
                guard._readingSourceBefore = false;
            }
        }

        private static void RequireDeclaredEndpoint(
            GraphModelDescriptor definition,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            GraphSourceDescriptor principal
        )
        {
            if (definition.Sources.All(source => !ReferenceEquals(source, dependent))
                || definition.Sources.All(source => !ReferenceEquals(source, principal))
                || principal.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || !(ReferenceEquals(dependent.SourceKey, endpoint)
                    || ReferenceEquals(dependent.TargetKey, endpoint)
                    || dependent.Roles.Any(role => ReferenceEquals(role.KeyBinding, endpoint)))
                || endpoint.PrincipalSourcePath != principal.Path
                || endpoint.PrincipalEntityName != principal.Metadata.Name
                || endpoint.DependentForeignKey.Count == 0
                || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count)
            {
                throw Invariant("A canonical principal proof requires its exact declared endpoint and Host source.");
            }
        }

        /// <summary>Finds the captured principal and dependent source reads of one write-protection owner.</summary>
        private static (SourceRead Headers, SourceRead? Dependent) FindHeaders(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor principal,
            GraphSourceDescriptor dependent
        )
        {
            SourceRead? headers = null;
            SourceRead? dependentHeaders = null;

            // WHY: Search captured source reads before creating canonical-principal proof headers.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < guard._sourceReads.Count; index++)
            {
                var current = guard._sourceReads[index];

                if (ReferenceEquals(current.Owner, owner)
                    && ReferenceEquals(current.Source, principal))
                {
                    headers = current;
                }

                if (ReferenceEquals(current.Owner, owner)
                    && ReferenceEquals(current.Source, dependent))
                {
                    dependentHeaders = current;
                }
            }

            if (headers is null)
            {
                throw Invariant("A canonical principal requires its already selected original proof headers.");
            }

            return (headers, dependentHeaders);
        }

        /// <summary>Rejects another owner or an expired original endpoint-purpose binding.</summary>
        internal void ValidateOwner(
            MySqlGraphWriteProtection owner
        )
        {
            Headers.ValidateOwner(owner);
            ValidateCurrent(owner.Frame, Source);
        }

        /// <summary>Validates the original proof union without asserting Graph membership.</summary>
        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor principal
        )
        {
            Guard.RequireSourceBefore();
            Headers.ValidateCurrent(frame, principal);

            if (Endpoint.PrincipalSourcePath != Source.Path
                || !(ReferenceEquals(Dependent.SourceKey, Endpoint)
                    || ReferenceEquals(Dependent.TargetKey, Endpoint)
                    || Dependent.Roles.Any(role => ReferenceEquals(role.KeyBinding, Endpoint))))
            {
                throw Invariant("The canonical principal proof lost its original endpoint declaration.");
            }
        }
    }
}
