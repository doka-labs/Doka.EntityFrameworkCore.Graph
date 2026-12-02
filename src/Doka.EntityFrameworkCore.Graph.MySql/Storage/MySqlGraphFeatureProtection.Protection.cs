namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphFeatureProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Retains completed physical source closure on its original frame and canonical operand.</summary>
    internal sealed class Protection : IDisposable
    {
        private readonly GraphInstanceKey _graphOperand;
        private readonly Builder _owner;

        private Protection(
            Builder owner,
            GraphInstanceKey graphOperand
        )
        {
            _owner = owner;
            _graphOperand = graphOperand;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Sources = Array.AsReadOnly(owner.Selected.ToArray());
        }

        internal bool IsBounded => _owner.IsBounded;

        /// <summary>Gets the immutable metadata closure; this exposes no rows or membership bits.</summary>
        private IReadOnlyList<GraphSourceDescriptor> Sources { get; }

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        internal static async ValueTask<Protection> CreateAsync(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphInstanceKey graphOperand,
            IReadOnlyList<GraphSourceDescriptor> requiredSources,
            CancellationToken cancellationToken
        )
        {
            RequireBinding(frame, binding);
            var owner = new Builder(frame, binding);

            try
            {
                await owner
                    .ProtectAsync(graphOperand, requiredSources, cancellationToken)
                    .ConfigureAwait(false);

                return new Protection(owner, graphOperand);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(owner.Release(primary));

                throw;
            }
        }

        internal static Protection CreateBounded(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphInstanceKey graphOperand
        )
        {
            RequireBinding(frame, binding);
            var owner = new Builder(frame, binding, bounded: true);

            try
            {
                owner.SelectSources(MySqlGraphFeatureSource.RequiredSources(binding.Descriptor));

                return new Protection(owner, graphOperand);
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(owner.Release(primary));

                throw;
            }
        }

        internal ValueTask<MySqlGraphNativeProtectionRead.Prefix> AcquireOwnerRangeAsync(
            GraphSourceDescriptor source,
            GraphSourceKey owner,
            CancellationToken cancellationToken
        ) => _owner.AcquireOwnerRangeAsync(source, owner, _graphOperand, cancellationToken);

        internal ValueTask<IReadOnlyList<MySqlGraphNativeProtectionRead.Prefix>> AcquireParentRangesAsync(
            GraphSourceDescriptor child,
            GraphSourceKey owner,
            CancellationToken cancellationToken
        ) => _owner.AcquireParentRangesAsync(child, owner, _graphOperand, cancellationToken);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal ValueTask<GraphSourceKey> PotentialSimpleOwnerAsync(
            GraphSourceDescriptor source,
            Type keyType,
            Func<IProperty, object?> value,
            CancellationToken cancellationToken
        ) => _owner.PotentialSimpleOwnerAsync(source, keyType, value, _graphOperand, cancellationToken);

        /// <summary>Requires the actual prepared source and unchanged native owner, never a matching Boolean.</summary>
        internal void RequireCurrent(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            GraphInstanceKey graphOperand
        )
        {
            _owner.RequireCurrent(frame, binding);

            if (!ReferenceEquals(graphOperand, _graphOperand)
                || Sources.All(candidate => !ReferenceEquals(candidate, source)))
            {
                throw Invariant("The physical source does not belong to this actual prepared graph closure.");
            }
        }

        /// <summary>Borrows an opened range locator; an absent child range grants no table proof.</summary>
        internal MySqlGraphNativeLocator? TryRequireLocator(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            GraphInstanceKey graphOperand
        )
        {
            RequireCurrent(frame, binding, source, graphOperand);

            return _owner.FindLocator(source.Metadata);
        }

        /// <summary>Borrows the exact complete source scope, never a table-matching owner or point range.</summary>
        internal MySqlGraphNativeProtectionRead.Prefix? TryRequireScope(
            MySqlGraphMutationScope frame,
            GraphBinding binding,
            GraphSourceDescriptor source,
            GraphInstanceKey graphOperand
        )
        {
            RequireCurrent(frame, binding, source, graphOperand);

            return _owner.FindScope(source);
        }

        internal Exception? Release(
            Exception? failure
        ) => _owner.Release(failure);
    }
}
