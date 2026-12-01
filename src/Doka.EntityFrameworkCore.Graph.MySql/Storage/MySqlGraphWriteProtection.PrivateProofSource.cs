namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Opens physical proof cursors under the original qualified private graph-address range.</summary>
    /// <remarks>
    /// The caller owns each returned cursor and page. They remain tied to the original native range
    /// and frame. This facade never supplies a Host query, source participation or an ordinary baseline.
    /// </remarks>
    internal sealed class PrivateProofSource : IDisposable
    {
        private readonly GraphPrivateProofSchema.Binding _binding;
        private readonly MySqlGraphPhysicalSource.Range _range;
        private readonly IProperty[] _selected;
        private MaintenanceScope? _owner;

        private PrivateProofSource(
            MaintenanceScope owner,
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphPhysicalSource.Range range
        )
        {
            _owner = owner;
            _binding = binding;
            _range = range;
            _selected = binding
                .Address
                .Concat(binding.Components)
                .Distinct()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Gets the actual prepared schema binding instead of a synthetic caller projection.</summary>
        internal GraphPrivateProofSchema.Binding Binding
        {
            get
            {
                RequireCurrent();

                return _binding;
            }
        }

        /// <summary>Borrows only the fresh native domains transferred by this storage's actual qualifier.</summary>
        internal MySqlGraphNativeColumnFacts.ProtectedColumns Columns
        {
            get
            {
                RequireCurrent();

                return (_owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource)))
                    .Protection.RequireProofStorage(_binding)
                    .Columns;
            }
        }

        /// <summary>Ends cursor creation without releasing the Scope-owned native range.</summary>
        public void Dispose() => _owner = null;

        /// <summary>Derives this read facade only from storage prepared before source inspection.</summary>
        internal static PrivateProofSource Create(
            MaintenanceScope owner,
            GraphPrivateProofSchema.Binding binding
        )
        {
            var prepared = owner.Protection.RequireProofStorage(binding);

            return new PrivateProofSource(owner, prepared.Binding, prepared.Range);
        }

        /// <summary>Requires the same preacquired private range and live maintenance frame.</summary>
        private void RequireCurrent()
        {
            var owner = _owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource));
            var prepared = owner.Protection.RequireProofStorage(_binding);

            if (!ReferenceEquals(prepared.Range, _range))
            {
                throw Invariant("The private cursor does not belong to its actual prepared storage range.");
            }
        }

        /// <summary>Borrows the actual once-bound private graph coordinate for a complete native PK probe.</summary>
        internal MySqlGraphPhysicalSource.PrefixPointInput PrefixPoint(
            IProperty actualStoredProperty
        )
        {
            RequireCurrent();
            var frame = (_owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource))).Protection.Frame;

            return _range.PrefixPoint(frame, actualStoredProperty);
        }

        /// <summary>Opens a caller-owned genuine native cursor independent of EF query filters.</summary>
        internal MySqlGraphPhysicalSource.Cursor OpenCursor(
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison>? comparisons = null
        )
        {
            RequireCurrent();

            // WHY: IgnoreQueryFilters affects the complete EF query, including Host owner
            // subqueries. Native pages keep private rows complete while Host predicates stay intact.
            return _range.OpenCursor(_selected, comparisons);
        }

        /// <summary>Reads bounded complete private PK groups through this same genuine held native range.</summary>
        internal async ValueTask<MySqlGraphPhysicalSource.Page?> ReadGroupsAsync(
            IReadOnlyList<MySqlGraphPhysicalSource.PointGroup> groups,
            CancellationToken cancellationToken
        )
        {
            RequireCurrent();
            var boundary = (_owner ?? throw new ObjectDisposedException(nameof(PrivateProofSource)))
                .Protection.Frame.Boundary;

            var page = await _range
                .ReadGroupsAsync(_selected, groups, cancellationToken)
                .ConfigureAwait(false);

            try
            {
                RequireCurrent();

                return page;
            }
            catch (Exception primary)
            {
                var cleanup = GraphReadCleanup.Capture(page, null);
                GraphReadCleanup.Throw(
                    cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(boundary, primary, cleanup));

                throw;
            }
        }
    }
}
