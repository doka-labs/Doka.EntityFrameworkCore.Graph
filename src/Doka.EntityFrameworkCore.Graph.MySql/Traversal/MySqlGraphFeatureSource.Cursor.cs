namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphFeatureSource
{
    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>
    /// Owns either one native root or bounded child roots selected from actual protected parent pages.
    /// </summary>
    /// <remarks>
    /// ReadAsync advances chunks automatically. Query consumers instead advance with MoveNextRootAsync
    /// and use only that chunk's CurrentQuery. No complete global SQL predicate is invented for an
    /// opaque converted owner, and no whole-graph key collection is retained.
    /// </remarks>
    internal sealed class Cursor : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly MySqlGraphFeatureSource _features;
        private readonly bool _ownerScan;
        private readonly GraphSourceDescriptor _source;
        private MySqlGraphWriteProtection.CurrentSource? _current;
        private bool _disposed;
        private bool _ended;
        private int _parentOrdinal;
        private MySqlGraphWriteProtection.CurrentPage? _parentPage;
        private Cursor? _parents;
        private MySqlGraphWriteProtection.CurrentPage? _publishedPage;
        private bool _started;

        internal Cursor(
            MySqlGraphFeatureSource features,
            GraphSourceDescriptor source
        )
        {
            _features = features;
            _source = source;
            _execution = features._scope.Protection.Frame.Execution;
            _ownerScan = features.RequiresOwnerScan(source);
            _execution.Retain(1);

            try
            {
                features._cursors.Add(this);
            }
            catch
            {
                _execution.Release(1);

                throw;
            }
        }

        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        /// <summary>Returns each actual source page once, retaining only the active owner chain.</summary>
        internal async ValueTask<MySqlGraphWriteProtection.CurrentPage?> ReadAsync(
            int maximum,
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maximum);

            try
            {
                while (true)
                {
                    _execution.Checkpoint(cancellationToken);

                    if (_current is null
                        && !await MoveNextRootAsync(cancellationToken)
                            .ConfigureAwait(false))
                    {
                        return null;
                    }

                    _publishedPage = await _current!
                        .ReadAsync(maximum, cancellationToken)
                        .ConfigureAwait(false);

                    if (_publishedPage is not null)
                    {
                        return _publishedPage;
                    }

                    GraphReadCleanup.Throw(ReleaseCurrent(null));
                }
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(primary));

                throw;
            }
        }

        /// <summary>Advances one complete current root chunk after the preceding published page is disposed.</summary>
        internal async ValueTask<bool> MoveNextRootAsync(
            CancellationToken cancellationToken
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            try
            {
                _execution.Checkpoint(cancellationToken);

                if (_publishedPage is { IsDisposed: false })
                {
                    throw new InvalidOperationException("Dispose the current feature page before advancing its root.");
                }

                _publishedPage = null;
                GraphReadCleanup.Throw(ReleaseCurrent(null));

                if (_ended)
                {
                    return false;
                }

                if (!_ownerScan)
                {
                    if (_started)
                    {
                        _ended = true;

                        return false;
                    }

                    _started = true;
                    _current = _features.OpenRoot(_source);

                    return true;
                }

                _parents ??= _features.Open(
                    _features
                        .Owners(_source)[1]);

                while (true)
                {
                    _execution.Checkpoint(cancellationToken);

                    if (_parentPage is null
                        || _parentOrdinal == _parentPage.Count)
                    {
                        _parentPage?.Dispose();
                        _parentPage = null;
                        _parentOrdinal = 0;
                        var maximum = _execution.RemainingRetainedRecords is { } remaining
                            ? (int)Math.Max(1, Math.Min(MySqlGraphAdjacencyValidation.BatchSize, (remaining - 3) / 2))
                            : MySqlGraphAdjacencyValidation.BatchSize;

                        _parentPage = await _parents
                            .ReadAsync(maximum, cancellationToken)
                            .ConfigureAwait(false);

                        if (_parentPage is null)
                        {
                            _ended = true;

                            return false;
                        }
                    }

                    // WHY: Each opaque owner is bound through its actual model converter from one
                    // protected witness. Ancestor pages remain owned until the nested child finishes.
                    _current = await _features
                        .OpenOwnedAsync(
                            _source,
                            _parentPage,
                            _parentOrdinal++,
                            cancellationToken)
                        .ConfigureAwait(false);

                    return true;
                }
            }
            catch (Exception primary)
            {
                GraphReadCleanup.Throw(Release(primary));

                throw;
            }
        }

        /// <summary>Gets only the currently selected complete chunk; callers must first advance to it.</summary>
        internal IQueryable CurrentQuery()
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return (_current ?? throw new InvalidOperationException("Advance to an actual feature root first."))
                .CurrentQuery();
        }

        private Exception? ReleaseCurrent(
            Exception? primary
        )
        {
            var current = _current;
            _current = null;

            if (current is null)
            {
                return primary;
            }

            var scope = _features._scope;
            var failure = current.Release(primary, _features._cleanupBoundary);
            scope.RemoveSource(current);

            return failure;
        }

        internal Exception? Release(
            Exception? primary
        )
        {
            if (_disposed)
            {
                return primary;
            }

            _disposed = true;
            var failure = ReleaseCurrent(primary);
            failure = GraphReadCleanup.Capture(_parentPage, failure);
            _parentPage = null;
            _publishedPage = null;
            failure = _parents?.Release(failure) ?? failure;
            _parents = null;
            _features._cursors.Remove(this);

            return GraphReadCleanup.Release(_execution, 1, failure);
        }
    }
}
