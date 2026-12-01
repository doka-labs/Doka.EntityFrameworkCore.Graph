namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    public override async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        if (!ReferenceEquals(_owner, this))
        {
            return;
        }

        Exception? failure = null;

        try
        {
            await _session
                .DisposeAsync()
                .ConfigureAwait(false);

            _boundary.CloseCompleted = true;
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        _boundary.GatesReleased = Lease.GatesReleased;

        // WHY: Dispose indexed before-images sequentially while retaining the first cleanup failure and releasing
        // charges.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _before.Count; index++)
        {
            failure = GraphReadCleanup.Capture(_before[index], failure);
            failure = GraphReadCleanup.Release(Execution, 1, failure);
        }

        // WHY: Dispose indexed database images sequentially while carrying forward the first cleanup failure.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < _databaseImages.Count; index++)
        {
            failure = GraphReadCleanup.Capture(_databaseImages[index], failure);
        }

        _databaseImages.Clear();
        _databaseImageColumns.Clear();
        _before.Clear();
        _beforeBuckets.Clear();
        failure = GraphReadCleanup.Release(Execution, _beforeBucketReservations, failure);
        _beforeBucketReservations = 0;

        // WHY: Close indexed Host views independently so later views still receive cleanup after a failure.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _hostViews.Count; index++)
        {
            try
            {
                GraphRelationalMutationState.Close(_hostViews[index]);
            }
            catch (Exception cleanup)
            {
                failure = failure is null
                    ? cleanup
                    : new AggregateException(failure, cleanup);
            }
        }

        GraphReadCleanup.Throw(failure);
    }

    private async Task EnsureNativeDomainsAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    )
    {
        if (!_nativeDomainsInitialized
            || (_nativeDomains is null && GraphRelationalNativeGraphDomains.Needs(source)))
        {
            _nativeDomains = await GraphRelationalNativeGraphDomains
                .OpenAsync(
                    _session,
                    Binding.Descriptor,
                    GraphKey,
                    ReadPlatform,
                    cancellationToken,
                    source)
                .ConfigureAwait(false);

            _nativeDomainsInitialized = true;
        }
        else if (_nativeDomains is not null)
        {
            await _nativeDomains
                .PrepareSourceAsync(source, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private async Task EnsureMarkerAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_boundary.MarkerCreated)
        {
            return;
        }

        if (_owner is { _databaseImageMode: true, _databaseImagesReady: false })
        {
            await _owner
                .PrepareDatabaseBeforeImagesAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        _boundary.BeforeMarker();
        await CommandAsync(_dialect.SavepointSql(Marker), cancellationToken)
            .ConfigureAwait(false);

        _boundary.MarkerSucceeded();
    }

    private void Validate(
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Lease.Validate(Execution, cancellationToken);
    }

    private async Task CommandAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        var command = Lease.CreateCommand(sql, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Validate(cancellationToken);
    }

    private async Task CleanupCommandAsync(
        string sql,
        CancellationToken cancellationToken
    )
    {
        var command = Lease.CreateCleanupCommand(sql, cancellationToken);
        await using var commandDisposal = command.ConfigureAwait(false);
        await command
            .ExecuteNonQueryAsync(cancellationToken)
            .ConfigureAwait(false);

        Lease.ValidateWitness(cancellationToken);
    }
}
