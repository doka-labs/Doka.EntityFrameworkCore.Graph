namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns one genuine current source page and its native, scalar and canonical-purpose loans.</summary>
internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    // WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core
    // and ADO.NET accept them only as object.
    /// <summary>Owns a genuine native source page and its corresponding typed scalar rows.</summary>
    internal sealed class CurrentPage : IDisposable
    {
        private readonly MySqlGraphMutationBoundary _boundary;
        private readonly CanonicalPrincipalRead? _canonical;
        private MySqlGraphOrdinarySourceRead.Page? _nativePage;
        private MySqlGraphDirectQuery.PointRelation? _nativeRelation;
        private MySqlGraphRows<object?[]>? _rows;

        private CurrentPage(
            MaintenanceScope owner,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            MySqlGraphRows<object?[]> rows,
            MySqlGraphOrdinarySourceRead.Page nativePage,
            CanonicalPrincipalRead? canonical
        )
        {
            var protection = owner.Protection;
            root.ValidateOwner(protection.Frame, source, protection.GraphKey, protection);
            nativePage.RequireCurrent(protection.Frame, source);

            if (canonical is not null)
            {
                canonical.ValidateOwner(protection);
                root.RequireCanonicalPurpose(canonical);
            }

            _canonical = canonical;

            if (rows.Count != nativePage.Count)
            {
                throw Invariant("The current model page lost its actual native correspondence.");
            }

            Owner = owner;
            Source = source;
            Root = root;
            _boundary = protection.Frame.Boundary;
            _rows = rows;
            _nativePage = nativePage;
        }

        internal MaintenanceScope Owner { get; }
        internal GraphSourceDescriptor Source { get; }
        internal MySqlGraphWriterSourceQuery.BoundRoot Root { get; }
        internal bool IsDisposed => _rows is null;

        internal int Count => RequireRows()
            .Count;

        internal object?[] this[
            int index
        ] => RequireRows()[index];

        /// <summary>Borrows the genuine raw owner; its disposal revokes further page-dependent use.</summary>
        internal MySqlGraphOrdinarySourceRead.Page NativePage
        {
            get
            {
                _ = RequireRows();

                return _nativePage ?? throw new ObjectDisposedException(nameof(CurrentPage));
            }
        }

        /// <summary>Borrows this actual source's current view without changing its native page ownership.</summary>
        internal MySqlGraphWriterSourceQuery.BoundRoot.CurrentView CurrentView
            => MySqlGraphWriterSourceQuery.BoundRoot.CurrentView.ForPage(this);

        /// <summary>Borrows only the actual validated native ordinal relation for this page.</summary>
        internal MySqlGraphDirectQuery.PointRelation NativeRelation
        {
            get
            {
                _ = RequireRows();
                var relation = _nativeRelation
                    ?? throw new InvalidOperationException("Prepare native point ordinals before projection.");

                _ = relation.Query;

                return relation;
            }
        }

        /// <summary>Releases typed values, ordinal parameters and native snapshots in their owning order.</summary>
        public void Dispose()
        {
            var rows = _rows;
            var relation = _nativeRelation;
            var native = _nativePage;
            _rows = null;
            _nativeRelation = null;
            _nativePage = null;
            var failure = Release(rows, _boundary, null);
            failure = Release(relation, _boundary, failure);
            GraphReadCleanup.Throw(Release(native, _boundary, failure));
        }

        /// <summary>Takes only sidecars produced for the exact model batch returned by this root.</summary>
        internal static CurrentPage Create(
            MaintenanceScope owner,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            MySqlGraphRows<object?[]> rows,
            CanonicalPrincipalRead? canonical = null
        )
        {
            MySqlGraphOrdinarySourceRead.Page? native = null;
            var boundary = owner.Protection.Frame.Boundary;

            try
            {
                native = root.TakeNativePage(rows);

                return new CurrentPage(owner, source, root, rows, native, canonical);
            }
            catch (Exception primary)
            {
                var failure = Release(rows, boundary, primary);
                failure = Release(native, boundary, failure);
                GraphReadCleanup.Throw(root.ReleaseReadPage(failure));

                throw;
            }
        }

        /// <summary>Requires the actual private canonical purpose used to produce this observed page.</summary>
        internal void RequireCanonicalPurpose(
            CanonicalPrincipalRead purpose
        )
        {
            _ = RequireRows();

            if (!ReferenceEquals(_canonical, purpose))
            {
                throw Invariant("The observed page was not produced by this actual canonical endpoint purpose.");
            }

            purpose.ValidateOwner(Owner.Protection);
            Root.RequireCanonicalPurpose(purpose);
        }

        /// <summary>Copies observed canonical rows at the server without a client codec roundtrip.</summary>
        internal async ValueTask<int> CopyObservedAsync(
            MySqlGraphObservedRelation.CopyTarget target,
            CancellationToken cancellationToken
        )
        {
            RequireCanonicalPurpose(target.Purpose);
            var protection = Owner.Protection;
            var frame = protection.Frame;
            target.RequireCurrent(frame, protection.Binding, this);
            await ObserveCanonicalAsync(cancellationToken)
                .ConfigureAwait(false);

            await EnsureNativeRelationAsync(cancellationToken)
                .ConfigureAwait(false);

            ObservedCopy? copy = null;

            try
            {
                copy = ObservedCopy.Create(this, target, cancellationToken);
                var affected = await MySqlGraphCommand
                    .CopyObservedPageAsync(copy, cancellationToken)
                    .ConfigureAwait(false);

                copy.RequireCurrent();

                if (affected != Count)
                {
                    throw Invariant("The native observed copy changed its complete source-page row count.");
                }

                var cleanup = GraphReadCleanup.Capture(copy, null);
                copy = null;
                GraphReadCleanup.Throw(
                    cleanup is null
                        ? null
                        : MySqlGraphMutationCleanup.Append(frame.Boundary, null, cleanup));

                await ObserveCanonicalAsync(cancellationToken)
                    .ConfigureAwait(false);

                RequireCanonicalPurpose(target.Purpose);
                target.RequireCurrent(frame, protection.Binding, this);

                return affected;
            }
            catch (Exception primary)
            {
                var cleanup = GraphReadCleanup.Capture(copy, null);
                GraphReadCleanup.Throw(
                    cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));

                throw;
            }
        }

        /// <summary>Reobserves actual canonical page addresses under their original ordinary headers and P.</summary>
        internal Task ObserveCanonicalAsync(
            CancellationToken cancellationToken
        )
        {
            _ = RequireRows();
            var protection = Owner.Protection;

            if (Owner.IsCurrentReadback)
            {
                _canonical?.ValidateCurrent(protection.Frame, Source);

                return Task.CompletedTask;
            }

            return _canonical is { } canonical
                ? protection.ObserveCanonicalPageAsync(canonical, NativePage, cancellationToken)
                : Task.CompletedTask;
        }

        /// <summary>Prepares native point ordinals only for an explicit feature or proof projection.</summary>
        internal async Task EnsureNativeRelationAsync(
            CancellationToken cancellationToken
        )
        {
            _ = RequireRows();

            if (_nativeRelation is not null)
            {
                _ = _nativeRelation.Query;

                return;
            }

            var relation = await MySqlGraphDirectQuery
                .PointsCurrentAsync(this, cancellationToken)
                .ConfigureAwait(false);

            try
            {
                _ = RequireRows();
                _nativeRelation = relation;
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(relation, _boundary, primary));

                throw;
            }
        }

        private MySqlGraphRows<object?[]> RequireRows()
        {
            var rows = _rows ?? throw new ObjectDisposedException(nameof(CurrentPage));
            var protection = Owner.Protection;
            Root.ValidateOwner(protection.Frame, Source, protection.GraphKey, protection);
            (_nativePage ?? throw new ObjectDisposedException(nameof(CurrentPage))).RequireCurrent(
                protection.Frame,
                Source);

            return rows;
        }

        internal void RequireRow(
            MaintenanceScope owner,
            object?[] row
        )
        {
            var rows = RequireRows();

            if (!ReferenceEquals(Owner, owner))
            {
                throw new InvalidOperationException("The current page belongs to another maintenance acquisition.");
            }

            for (var index = 0; index < rows.Count; index++)
            {
                if (ReferenceEquals(rows[index], row))
                {
                    return;
                }
            }

            throw new InvalidOperationException("A supplied row was not read by this actual current-source page.");
        }

        /// <summary>Borrows complete native PK inputs only for this page's exact returned model row.</summary>
        internal MySqlGraphNativeReadDependency.RowInputs NativeInputs(
            object?[] row
        )
        {
            var rows = RequireRows();

            for (var index = 0; index < rows.Count; index++)
            {
                if (ReferenceEquals(rows[index], row))
                {
                    var protection = Owner.Protection;

                    return MySqlGraphNativeReadDependency.ObserveSourceRow(
                        protection.Frame,
                        protection.Binding,
                        NativePage,
                        index);
                }
            }

            throw new InvalidOperationException("A supplied row was not read by this actual current-source page.");
        }

        private static Exception? Release(
            IDisposable? resource,
            MySqlGraphMutationBoundary boundary,
            Exception? failure
        )
        {
            var cleanup = GraphReadCleanup.Capture(resource, null);

            return cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
        }
    }
}
