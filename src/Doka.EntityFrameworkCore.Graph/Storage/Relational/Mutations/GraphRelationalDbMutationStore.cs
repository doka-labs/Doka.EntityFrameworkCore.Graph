namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Executes protected native row operations while the common writer owns graph rules.</summary>
internal sealed partial class GraphRelationalDbMutationStore : GraphRelationalMutationStore
{
    private readonly List<BeforeImage> _before;
    private readonly Dictionary<(StoreObjectIdentifier Store, int Hash), List<BeforeImage>> _beforeBuckets;
    private readonly GraphRelationalDbMutationStoreFactory.Boundary _boundary;
    private readonly GraphRelationalMutationDialect _dialect;

    private readonly List<GraphRelationalDbMutationStore> _hostViews;

    // WHY: SQL Server preserves only 32 savepoint-name characters; the complete private name must fit.
    private readonly string _marker = "dg"
        + Guid
            .NewGuid()
            .ToString("N")[..30];

    private readonly GraphRelationalDbMutationStore _owner;
    private readonly GraphRelationalOwnedReadSession _session;
    private long _beforeBucketReservations;
    private bool _disposed;
    private bool _hasUnverifiedDispatch;
    private bool _hostDispatchUnverified;
    private bool _hostEffectsConfirmed;
    private bool _hostEffectsStarted;
    private GraphRelationalNativeGraphDomains? _nativeDomains;
    private bool _nativeDomainsInitialized;
    private bool _protected;
    private Dictionary<IEntityType, GraphRelationalMutationTable>? _tables;

    internal GraphRelationalDbMutationStore(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphRelationalOwnedReadSession session,
        GraphRelationalReadPlatform platform,
        GraphRelationalMutationDialect dialect,
        GraphRelationalDbMutationStoreFactory.Boundary boundary,
        GraphRelationalDbMutationStore? owner = null
    )
    {
        Binding = binding;
        GraphKey = graphKey;
        _session = session;
        ReadPlatform = platform;
        _dialect = dialect;
        _boundary = boundary;
        session.BindMutationBoundary(boundary);
        _owner = owner ?? this;
        _before = owner?._before ?? [];
        _beforeBuckets = owner?._beforeBuckets ?? [];
        _hostViews = owner?._hostViews ?? [this];
    }

    private bool UnverifiedDispatch
    {
        get => _owner._hasUnverifiedDispatch;
        set => _owner._hasUnverifiedDispatch = value;
    }

    private string Marker => _owner._marker;

    internal override GraphBinding Binding { get; }
    internal override GraphInstanceKey GraphKey { get; }
    internal override GraphExecutionScope Execution => _session.Execution;
    internal override GraphRelationalMutationBoundary Boundary => _boundary;
    internal override GraphRelationalReadSession ReadSession => _session;
    internal override GraphRelationalReadPlatform ReadPlatform { get; }
    private GraphRelationalSessionLease Lease => _session.SessionLease;

    /// <summary>Protects the original Host view before creating the private rollback marker.</summary>
    internal async ValueTask InitializeAsync(
        CancellationToken cancellationToken
    )
    {
        await _dialect
            .RequireTransactionAsync(Lease, cancellationToken)
            .ConfigureAwait(false);

        _boundary.EntryTransactionActive = true;
        _boundary.SupportsSavepoints = true;
        await _session
            .RequireReadViewAsync(
                GraphRelationalMutationPhysicalSources
                    .All(Binding.Descriptor)
                    .Select(source => source.Metadata)
                    .Distinct()
                    .ToArray(),
                cancellationToken)
            .ConfigureAwait(false);

        await ProtectDefinitionAsync(GraphKey, cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async ValueTask ProtectDefinitionAsync(
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_protected)
        {
            return;
        }

        // WHY: Stable physical ordering prevents two definitions with overlapping Host sources
        // from taking otherwise correct native protection in opposite orders.
        var sources = GraphRelationalMutationPhysicalSources
            .All(Binding.Descriptor)
            .Where(source => Binding.Descriptor.Sources.Any(actual => ReferenceEquals(actual, source))
                || Binding.Descriptor.Sources.All(actual => !ReferenceEquals(actual.Metadata, source.Metadata)))
            .OrderBy(source => source.Metadata.GetSchema(), StringComparer.Ordinal)
            .ThenBy(source => source.Metadata.GetTableName(), StringComparer.Ordinal)
            .ThenBy(source => source.Path, StringComparer.Ordinal)
            .ToArray();

        var domainSource = sources.FirstOrDefault(GraphRelationalNativeGraphDomains.Needs);

        if (domainSource is not null)
        {
            await EnsureNativeDomainsAsync(domainSource, cancellationToken)
                .ConfigureAwait(false);
        }

        await _dialect
            .ProtectLocalDefinitionAsync(
                Lease,
                Binding.Descriptor,
                graphKey,
                cancellationToken,
                _nativeDomains)
            .ConfigureAwait(false);

        foreach (var source in sources)
        {
            await EnsureNativeDomainsAsync(source, cancellationToken)
                .ConfigureAwait(false);

            await _dialect
                .ProtectAsync(Lease, source, graphKey, cancellationToken)
                .ConfigureAwait(false);
        }

        _protected = true;
    }

    internal override ValueTask FinishDerivedStateAsync(
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.FinishAsync(this, before, after, cancellationToken);

    internal override ValueTask RequireVersionsAsync(
        IReadOnlyList<GraphVersionState> versions,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.RequireVersionsAsync(this, versions, role, ownerKey, cancellationToken);

    internal override ValueTask RecordChangedAsync(
        GraphSourceKind kind,
        GraphSourceKey ownerKey,
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.RecordChangedAsync(this, kind, ownerKey, cancellationToken);

    internal override ValueTask RecordInstanceChangedAsync(
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.RecordInstanceChangedAsync(this, cancellationToken);

    public override async ValueTask CompleteAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);

        if (_boundary.MarkerCreated
            && _dialect.ReleaseSql(Marker) is { } release)
        {
            await CommandAsync(release, cancellationToken)
                .ConfigureAwait(false);
        }

        // WHY: SQL Server retains savepoints until Host completion; it has no RELEASE statement.
        // Completion means every native action required by this engine's marker contract succeeded.
        _boundary.MarkerReleased = true;
        await _owner
            .DropDatabaseImagesAsync(cancellationToken)
            .ConfigureAwait(false);

        await _dialect
            .RequireTransactionAsync(Lease, cancellationToken)
            .ConfigureAwait(false);

        await Lease
            .CloseOpenReferenceAsync()
            .ConfigureAwait(false);

        _boundary.CloseCompleted = true;
        _boundary.CompletionValidated = true;
    }

    public override async ValueTask CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    )
    {
        _boundary.RecordPrimary(primary);

        if (_boundary is { HasQualifiedRollbackMarker: true, MarkerReleased: false })
        {
            try
            {
                await CleanupCommandAsync(_dialect.RollbackSql(Marker), cleanupCancellationToken)
                    .ConfigureAwait(false);

                _boundary.MarkerRolledBack = true;
            }
            catch (Exception cleanup)
            {
                _boundary.RecordCleanup(cleanup);
            }

            try
            {
                if (_dialect.ReleaseSql(Marker) is { } release)
                {
                    await CleanupCommandAsync(release, cleanupCancellationToken)
                        .ConfigureAwait(false);
                }

                _boundary.MarkerReleased = true;
            }
            catch (Exception cleanup)
            {
                _boundary.RecordCleanup(cleanup);
            }
        }

        try
        {
            await Lease
                .CloseOpenReferenceAsync()
                .ConfigureAwait(false);

            _boundary.CloseCompleted = true;
        }
        catch (Exception cleanup)
        {
            if (!ReferenceEquals(primary, cleanup))
            {
                _boundary.RecordCleanup(cleanup);
            }
        }
    }

    public override async ValueTask<GraphRelationalMutationStoreWitness?> CaptureWitnessAsync(
        CancellationToken cleanupCancellationToken
    )
    {
        try
        {
            Lease.ValidateWitness(cleanupCancellationToken);
            var active = await _dialect
                .IsTransactionActiveAsync(Lease, cleanupCancellationToken)
                .ConfigureAwait(false);

            Exception? addressFailure = null;

            try
            {
                Binding.ValidateReferenceAddress();
            }
            catch (Exception failure)
            {
                addressFailure = failure;
            }

            return new Witness(active, addressFailure);
        }
        catch (Exception failure)
        {
            _boundary.RecordCleanup(failure);

            try
            {
                await _owner
                    .DropDatabaseImagesAsync(cleanupCancellationToken)
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                _boundary.RecordCleanup(cleanup);
            }

            // WHY: A failed probe does not establish native activity or whole-Host rollback.
            return null;
        }
    }

    internal override async ValueTask<GraphRelationalMutationReconciliation> ReconcileAsync(
        GraphRelationalMutationStoreWitness witness,
        CancellationToken cleanupCancellationToken
    )
    {
        try
        {
            if (!witness.Active
                || witness.AddressFailure is not null
                || !_protected)
            {
                return GraphRelationalMutationReconciliation.Unverified;
            }

            if (!_boundary.EffectsMayHaveDispatched)
            {
                return GraphRelationalMutationReconciliation.NoTouchedState;
            }

            if (!_boundary.MarkerRolledBack
                || !_boundary.MarkerReleased
                || !_dialect.ProtectionSurvivesSavepointRollback
                || (UnverifiedDispatch && _owner is not { _databaseImageMode: true, _databaseImagesReady: true })
                || _owner._hostDispatchUnverified)
            {
                return GraphRelationalMutationReconciliation.Unverified;
            }

            if (_owner._databaseImageMode)
            {
                return _owner._databaseImagesReady
                    && await _owner
                        .VerifyDatabaseImagesAsync(cleanupCancellationToken)
                        .ConfigureAwait(false)
                        ? GraphRelationalMutationReconciliation.ProtectedPrefixRestored
                        : GraphRelationalMutationReconciliation.Unverified;
            }

            for (var index = _before.Count - 1; index >= 0; index--)
            {
                var image = _before[index];

                if (!await _dialect
                        .ProtectReconciledRowAsync(
                            Lease,
                            image.Source,
                            image.Locator,
                            image.Values is not null,
                            cleanupCancellationToken)
                        .ConfigureAwait(false)
                    || !await VerifyBeforeAsync(image, cleanupCancellationToken)
                        .ConfigureAwait(false))
                {
                    return GraphRelationalMutationReconciliation.Unverified;
                }
            }

            return GraphRelationalMutationReconciliation.ProtectedPrefixRestored;
        }
        finally
        {
            // WHY: The final native witness runs before gates are released. Private image cleanup
            // belongs before that witness, including failed capture and unknown dispatch paths.
            await _owner
                .DropDatabaseImagesAsync(cleanupCancellationToken)
                .ConfigureAwait(false);
        }
    }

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

    private async ValueTask EnsureNativeDomainsAsync(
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

    private async ValueTask EnsureMarkerAsync(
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

    private async ValueTask CommandAsync(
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

    private async ValueTask CleanupCommandAsync(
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

    private sealed class Witness : GraphRelationalMutationStoreWitness
    {
        public Witness(
            bool active,
            Exception? addressFailure
        )
        {
            Active = active;
            AddressFailure = addressFailure;
        }

        public override bool Active { get; }
        public override Exception? AddressFailure { get; }
    }
}
