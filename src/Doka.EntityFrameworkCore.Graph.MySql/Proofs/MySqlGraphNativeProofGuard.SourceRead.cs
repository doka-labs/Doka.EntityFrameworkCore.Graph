namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphNativeProofGuard
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Borrows one real operation owner and its complete native protection union.</summary>
    internal sealed class SourceRead
    {
        private SourceRead(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyList<Observation> observations
        )
        {
            Guard = guard;
            Owner = owner;
            Source = source;
            Observations = observations;
            GraphOperand = owner.GraphKey;
        }

        /// <summary>Gets the guard owning the baseline and verified-progress observations for this read.</summary>
        internal MySqlGraphNativeProofGuard Guard { get; }

        /// <summary>Gets the write-protection operation that authorized this source read; equal keys do not replace
        /// it.</summary>
        internal MySqlGraphWriteProtection Owner { get; }

        /// <summary>Gets the borrowed original mutation frame.</summary>
        internal MySqlGraphMutationScope Frame => Owner.Frame;

        /// <summary>Gets the operation-bound graph mapping and DbContext.</summary>
        internal GraphBinding Binding => Owner.Binding;

        /// <summary>Gets the exact declared source whose current rows may be consumed.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets the graph-key operand captured by the write-protection operation.</summary>
        internal GraphInstanceKey GraphOperand { get; }

        /// <summary>Gets the selected source and complementary dependency proof observations.</summary>
        internal IReadOnlyList<Observation> Observations { get; }

        /// <summary>Binds the complete native protection union to the actual operation operand.</summary>
        internal static async ValueTask<SourceRead> BindAsync(
            MySqlGraphNativeProofGuard guard,
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
        {
            guard.RequireSourceBefore();

            if (guard._readingSourceBefore)
            {
                throw Invariant("Await the existing native source observation before opening another.");
            }

            guard._readingSourceBefore = true;

            try
            {
                guard.RequireSourceBefore();
                owner.ValidateSourceGuard(guard._scope, guard);
                var binding = owner.Binding;
                guard._scope.RequireHostBinding(binding);
                _ = MySqlGraphWriterSourceQuery.InspectShape(binding, source);

                // WHY: Reuse an existing source read only when it matches this binding and requested source.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < guard._sourceReads.Count; index++)
                {
                    var cached = guard._sourceReads[index];

                    if (ReferenceEquals(cached.Owner, owner)
                        && ReferenceEquals(cached.Source, source))
                    {
                        cached.ValidateCurrent(guard._scope, source);

                        return cached;
                    }
                }

                var required = GraphSourceScope.RequiredSources(binding.Descriptor, source);
                List<Observation> selected = [];
                var seen = new HashSet<Observation>(ReferenceEqualityComparer.Instance);

                // WHY: BindAsync walks required in stored order, completing each native operation before advancing.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < required.Count; index++)
                {
                    var current = required[index];
                    _ = MySqlGraphWriterSourceQuery.InspectShape(binding, current);
                    var observations = await guard
                        .SelectSourceObservationsAsync(
                            binding,
                            current,
                            owner.GraphKey,
                            cancellationToken)
                        .ConfigureAwait(false);

                    // WHY: BindAsync appends observations entries directly in their existing traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var ordinal = 0; ordinal < observations.Count; ordinal++)
                    {
                        if (seen.Add(observations[ordinal]))
                        {
                            selected.Add(observations[ordinal]);
                        }
                    }
                }

                await guard
                    .RequirePredecessorsAsync(selected, cancellationToken)
                    .ConfigureAwait(false);

                guard.RequireSourceBefore();
                owner.ValidateSourceGuard(guard._scope, guard);
                var result = new SourceRead(guard, owner, source, selected.AsReadOnly());
                guard._sourceReads.Add(result);

                return result;
            }
            finally
            {
                guard._readingSourceBefore = false;
            }
        }

        /// <summary>Validates current readback without manufacturing another before-source observation.</summary>
        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Guard.Validate();
            Owner.ValidateSourceGuard(frame, Guard);

            if (!ReferenceEquals(frame, Guard._scope)
                || !ReferenceEquals(Source, source)
                || !ReferenceEquals(GraphOperand, Owner.GraphKey))
            {
                throw Invariant("The source read belongs to a different actual operation, source or operand.");
            }
        }

        /// <summary>Rejects reuse of a native-domain-equivalent capability by another operation owner.</summary>
        internal void ValidateOwner(
            MySqlGraphWriteProtection owner
        )
        {
            if (!ReferenceEquals(Owner, owner))
            {
                throw Invariant("A source read cannot be lent to another operation owner.");
            }

            ValidateCurrent(owner.Frame, Source);
        }
    }
}
