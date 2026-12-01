namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>
    /// Reads bounded current scalar pages from one actual protected source and owns its seek position.
    /// </summary>
    internal sealed class CurrentSource : IDisposable
    {
        private readonly MySqlGraphMutationBoundary _boundary;
        private readonly CanonicalPrincipalRead? _canonical;
        private readonly MaintenanceScope _owner;
        private readonly GraphSourceDescriptor _source;
        private CurrentSource? _attachedTo;
        private CanonicalCompletion _canonicalCompletion;
        private List<CurrentSource>? _canonicalParents;
        private CurrentPage? _page;
        private MySqlGraphWriterSourceQuery.BoundRoot? _root;

        internal CurrentSource(
            MaintenanceScope owner,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            CanonicalPrincipalRead? canonical = null
        )
        {
            _owner = owner;
            _source = source;
            _boundary = owner.Protection.Frame.Boundary;
            _root = root;
            _canonical = canonical;

            if (canonical is not null)
            {
                canonical.ValidateOwner(owner.Protection);
                root.RequireCanonicalPurpose(canonical);

                if (!ReferenceEquals(canonical.Source, source))
                {
                    throw Invariant("The canonical cursor differs from its actual principal source.");
                }
            }
        }

        public void Dispose()
        {
            if (_attachedTo is not null)
            {
                throw Invariant("The attached canonical source must be released by its actual child owner.");
            }

            var failure = Release(null, _boundary);
            _owner.RemoveSource(this);
            GraphReadCleanup.Throw(failure);
        }

        /// <summary>Transfers one successfully observed canonical parent into this child's cleanup order.</summary>
        internal void AttachCanonicalParent(
            CurrentSource parent
        )
        {
            ObjectDisposedException.ThrowIf(_root is null, this);
            ArgumentNullException.ThrowIfNull(parent);
            var protection = _owner.Protection;

            if (!ReferenceEquals(_owner, parent._owner)
                || parent._canonical is not { } purpose
                || parent._root is null
                || parent._attachedTo is not null
                || parent._canonicalCompletion is not (CanonicalCompletion.Page or CanonicalCompletion.Empty)
                || (parent._canonicalCompletion is CanonicalCompletion.Page
                    && parent._page is not { IsDisposed: false }))
            {
                throw Invariant("Attach only an observed live canonical parent from this exact maintenance scope.");
            }

            for (var owner = this; owner is not null; owner = owner._attachedTo)
            {
                if (ReferenceEquals(owner, parent))
                {
                    throw Invariant("A canonical source cannot own itself or one of its cleanup ancestors.");
                }
            }

            purpose.ValidateOwner(protection);
            (_canonicalParents ??= []).Add(parent);
            parent._attachedTo = this;
            _owner.RemoveSource(parent);
        }

        /// <summary>
        /// Gets this actual source's complete current locking query for bounded membership projections.
        /// </summary>
        internal IQueryable CurrentQuery()
        {
            _ = _owner.Protection;
            RequireCanonicalParents();

            if (_canonical is not null)
            {
                throw Invariant("Read actual canonical pages or observed EOF instead of exporting a canonical query.");
            }

            return (_root ?? throw new ObjectDisposedException(nameof(CurrentSource))).CurrentQuery();
        }

        /// <summary>Validates an already observed canonical page or EOF without exporting a query.</summary>
        internal void RequireCanonicalCurrent()
        {
            var protection = _owner.Protection;
            var root = _root ?? throw new ObjectDisposedException(nameof(CurrentSource));
            var canonical = _canonical ?? throw Invariant("This cursor has no actual canonical endpoint purpose.");
            canonical.ValidateOwner(protection);
            root.RequireCanonicalPurpose(canonical);
            RequireCanonicalParents();

            if (_canonicalCompletion is not (CanonicalCompletion.Page or CanonicalCompletion.Empty)
                || (_canonicalCompletion is CanonicalCompletion.Page && _page is not { IsDisposed: false }))
            {
                throw Invariant("The canonical cursor has no live successfully observed page or actual EOF.");
            }
        }

        internal async ValueTask<CurrentPage?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            var protection = _owner.Protection;
            var root = _root ?? throw new ObjectDisposedException(nameof(CurrentSource));

            if (_attachedTo is not null)
            {
                throw Invariant("The attached canonical parent cannot advance independently of its child.");
            }

            RequireCanonicalParents();

            if (_page is { IsDisposed: false })
            {
                throw new InvalidOperationException("Dispose the previous current-source page before advancing.");
            }

            _canonicalCompletion = CanonicalCompletion.None;
            var rows = await root
                .ReadAsync(protection.Frame.Execution, maximum, cancellationToken)
                .ConfigureAwait(false);

            if (rows is not null
                || _canonical is not null)
            {
                try
                {
                    if (_owner.IsCurrentReadback)
                    {
                        // WHY: Proof readback consumes the already protected current owner. It cannot
                        // manufacture another before-membership page after source effects were sealed.
                        _canonical?.ValidateCurrent(protection.Frame, _source);
                    }
                    else if (_canonical is { } canonical)
                    {
                        await protection
                            .ObserveCanonicalPageAsync(canonical, root, rows, cancellationToken)
                            .ConfigureAwait(false);
                    }
                    else if (rows is not null)
                    {
                        await protection
                            .ObserveSourcePageAsync(_source, root, rows, cancellationToken)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception primary)
                {
                    var cleanup = GraphReadCleanup.Capture(rows, null);
                    var failure = cleanup is null
                        ? primary
                        : MySqlGraphMutationCleanup.Append(protection.Frame.Boundary, primary, cleanup);

                    GraphReadCleanup.Throw(root.ReleaseReadPage(failure));

                    throw;
                }
            }

            try
            {
                _page = rows is null
                    ? null
                    : CurrentPage.Create(_owner, _source, root, rows, _canonical);

                RequireCanonicalParents();

                if (_canonical is not null)
                {
                    _canonicalCompletion = rows is null
                        ? CanonicalCompletion.Empty
                        : CanonicalCompletion.Page;
                }

                return _page;
            }
            catch (Exception primary)
            {
                var page = _page;
                _page = null;
                var cleanup = GraphReadCleanup.Capture(page, null);
                var failure = cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(_boundary, primary, cleanup);

                cleanup = GraphReadCleanup.Capture(rows, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(_boundary, failure, cleanup);
                }

                GraphReadCleanup.Throw(root.ReleaseReadPage(failure));

                throw;
            }
        }

        private void RequireCanonicalParents()
        {
            if (_canonicalParents is not { } parents)
            {
                return;
            }

            // WHY: Validate each canonical parent's pointer and completed observation before checking its parent chain.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var parentIndex = 0; parentIndex < parents.Count; parentIndex++)
            {
                var parent = parents[parentIndex];

                if (!ReferenceEquals(parent._attachedTo, this)
                    || parent._root is null
                    || parent._canonical is not { } purpose
                    || parent._canonicalCompletion is not (CanonicalCompletion.Page or CanonicalCompletion.Empty)
                    || (parent._canonicalCompletion is CanonicalCompletion.Page
                        && parent._page is not { IsDisposed: false }))
                {
                    throw Invariant("The canonical parent lost its actual completed observation or child owner.");
                }

                purpose.ValidateOwner(_owner.Protection);
                parent.RequireCanonicalParents();
            }
        }

        internal Exception? Release(
            Exception? failure,
            MySqlGraphMutationBoundary boundary
        )
        {
            var page = _page;
            _page = null;
            var root = _root;
            _root = null;
            _canonicalCompletion = CanonicalCompletion.None;
            var cleanup = GraphReadCleanup.Capture(page, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
            }

            cleanup = GraphReadCleanup.Capture(root, null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(boundary, failure, cleanup);
            }

            if (_canonicalParents is { } parents)
            {
                for (var index = parents.Count - 1; index >= 0; index--)
                {
                    var parent = parents[index];
                    parent._attachedTo = null;
                    failure = parent.Release(failure, boundary);
                }

                parents.Clear();
            }

            return failure;
        }

        private enum CanonicalCompletion { None, Page, Empty }
    }
}
