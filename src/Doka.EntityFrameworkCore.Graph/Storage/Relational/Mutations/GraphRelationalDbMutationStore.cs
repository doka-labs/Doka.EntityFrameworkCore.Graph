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
    internal async Task InitializeAsync(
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

    internal override async Task ProtectDefinitionAsync(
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

    internal override Task FinishDerivedStateAsync(
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.FinishAsync(this, before, after, cancellationToken);

    internal override Task RequireVersionsAsync(
        IReadOnlyList<GraphVersionState> versions,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.RequireVersionsAsync(this, versions, role, ownerKey, cancellationToken);

    internal override Task RecordChangedAsync(
        GraphSourceKind kind,
        GraphSourceKey ownerKey,
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.RecordChangedAsync(this, kind, ownerKey, cancellationToken);

    internal override Task RecordInstanceChangedAsync(
        CancellationToken cancellationToken
    ) => GraphRelationalMutationState.RecordInstanceChangedAsync(this, cancellationToken);
}
