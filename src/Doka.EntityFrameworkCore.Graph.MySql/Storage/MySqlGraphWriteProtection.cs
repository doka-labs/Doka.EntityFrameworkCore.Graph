namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reports actual post-marker protection facts without deciding the outer failure disposition.</summary>
internal enum MySqlGraphProtectionRollback
{
    Unverified,
    NativeLocksRetained,
    BootstrapStateLost,
}

/// <summary>
/// Owns current scalar witnesses and native protection acquired inside one existing mutation frame.
/// </summary>
/// <remarks>
/// Factories perform real IO. Disposing this handle releases client witnesses, never Host locks or its
/// transaction. Independent participation dependencies require their separately qualified Host proof.
/// </remarks>
internal sealed partial class MySqlGraphWriteProtection : IDisposable
{
    private readonly AcquisitionKind _acquisitionKind;
    private readonly GraphBinding _binding;
    private readonly MySqlGraphMutationBoundary _boundary;
    private readonly object _operation;
    private readonly List<ProtectedRow> _originals = [];
    private readonly List<ProtectedRow> _rows = [];
    private readonly object?[] _scope;
    private readonly GraphRelationalAdjacencyShape? _shape;
    private readonly MySqlGraphNativeProofGuard? _sourceGuard;
    private readonly Dictionary<GraphAdjacencyTableRole, MySqlGraphMutationTable> _tables = [];
    private object? _additionKey;
    private ProtectedRow? _addressFrom;
    private EdgeKind? _addressKind;
    private ProtectedRow? _addressTo;
    private GraphArcSet _arcs;
    private List<CanonicalPrincipalRead>? _canonicalPrincipals;
    private IReadOnlyList<ProtectedRow>? _consumedRows;
    private bool _disposed;
    private MySqlGraphFeatureProtection.Protection? _features;

    private GenerationProtection? _generationState;
    private long _hostAddressReservations;
    private Dictionary<object?[], OriginalAddress>? _hostOriginalAddresses;
    private HostRangeRead? _hostRange;
    private bool _invalidated;
    private long _maintenanceEffectVersion;
    private Dictionary<GraphSourceDescriptor, OriginalAddress>? _originalAddresses;
    private ProofStorageCatalog? _proofStorageCatalog;
    private SourceWitnessCatalog? _sourceWitnesses;

    private MySqlGraphWriteProtection(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphKey,
        object operation,
        AcquisitionKind acquisitionKind = AcquisitionKind.Local,
        MySqlGraphNativeProofGuard? sourceGuard = null,
        MySqlGraphPrivateProofInitializationScope? initialization = null
    )
    {
        Frame = frame;
        _binding = binding;
        _sourceGuard = sourceGuard;
        Initialization = initialization;
        GraphKey = graphKey;
        _operation = operation;
        _acquisitionKind = acquisitionKind;
        _boundary = frame.Boundary;
        var scopeKey = binding
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(key => key is not null);

        _scope = scopeKey is null
            ? [(byte)1]
            : MySqlGraphProjection.Split(scopeKey, graphKey);

        if (binding.Descriptor.Adjacency is { } adjacency)
        {
            var shape = binding.Descriptor.StorageShape
                ?? throw Invariant("The configured adjacency has no complete storage shape.");

            // WHY: The immutable compiler document is encoded once per weakly owned model shape,
            // rather than allocating its complete UTF8 representation for every local edge mutation.
            var encoded = GraphRelationalAdjacencyShape.For(shape);
            _shape = encoded;

            // WHY: Bind only the actual immutable model roles. Table names and copied column mappings
            // are not reconstructed from access-type names, requested compact flags or public keys.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < adjacency.Tables.Count; index++)
            {
                var role = adjacency.Tables[index];
                var metadata = binding.Context.Model.FindEntityType(role.EntityName)
                    ?? throw Invariant("A configured adjacency role is absent from the actual model.");

                _tables.Add(
                    role.Role,
                    new MySqlGraphMutationTable(
                        metadata,
                        binding.Context.GetService<ISqlGenerationHelper>()));
            }

            // WHY: Every derived layout consumes post-DML originals, including layouts that retain
            // their native witness. Reuse the exact guarded address rather than accepting an arbitrary
            // same-frame source row; the no-adjacency route retains no additional address state.
            _originalAddresses = [];
        }
    }

    /// <summary>Gets the existing frame; all dependent work borrows this same lease and execution.</summary>
    internal MySqlGraphMutationScope Frame { get; }

    /// <summary>Gets the actual graph model used to bind every protected witness and storage role.</summary>
    internal GraphModelDescriptor Descriptor => _binding.Descriptor;

    /// <summary>Gets the complete graph-instance operand, without replacing its native comparison.</summary>
    internal object GraphKey { get; }

    /// <summary>Gets this actual typed operation's immutable Host binding for protected source construction.</summary>
    internal GraphBinding Binding
    {
        get
        {
            ValidateSourceOperand(Frame);

            return _binding;
        }
    }

    /// <summary>Gets one protected full scalar row for each distinct existing logical original.</summary>
    internal IReadOnlyList<ProtectedRow> Originals => _originals;

    /// <summary>Gets a live read-only view of actual consumed rows while this protection remains active.</summary>
    /// <remarks>
    /// This view grants no baseline or write permission. A coordinated Host proof must capture its
    /// selected before-effect physical addresses under its actual dependency protection. Later inserted
    /// rows cannot be used to reconstruct an earlier source baseline.
    /// </remarks>
    internal IReadOnlyList<ProtectedRow> ConsumedRows
    {
        get
        {
            Validate();

            // WHY: Ordinary and no-proof mutations allocate no read-only collection wrapper.
            return _consumedRows ??= _rows.AsReadOnly();
        }
    }

    /// <summary>Gets protected claimed endpoints, when this operation requires them.</summary>
    internal ProtectedRow? From { get; private set; }

    /// <summary>Gets the protected target without imposing CLR ordering on its identity.</summary>
    internal ProtectedRow? To { get; private set; }

    /// <summary>Gets the protected source of the addressed simple identity, separately from a creation claim.</summary>
    internal ProtectedRow? AddressFrom => _addressFrom ?? From;

    /// <summary>Gets the protected target of the addressed identity without reversing the original.</summary>
    internal ProtectedRow? AddressTo => _addressTo ?? To;

    /// <summary>Gets the shared arc policy derived from complete native endpoint equality.</summary>
    internal GraphArcSet Arcs => _arcs;

    /// <summary>Gets the native generation/header authority inside this operation's existing boundary.</summary>
    internal GenerationProtection GenerationState
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (_invalidated)
            {
                throw new InvalidOperationException("The native write protection is no longer valid for this frame.");
            }

            // WHY: Read-only generation access stays local; native entry operations validate the frame.
            return _generationState ??= new GenerationProtection(this);
        }
    }

    /// <summary>Gets the actual stored scope representatives captured from this Host transition's header.</summary>
    internal IReadOnlyList<object?> HostScopeValues
    {
        get
        {
            Validate();

            if (_acquisitionKind is not AcquisitionKind.Host)
            {
                throw Invariant("Stored Host scope representatives require an actual Host transition.");
            }

            return _scope;
        }
    }

    private SourceWitnessCatalog SourceWitnesses => _sourceWitnesses ??= new SourceWitnessCatalog(this);

    private ProofStorageCatalog ProofStorages => _proofStorageCatalog ??= new ProofStorageCatalog(this);

    private GraphRelationalAdjacencyShape Shape => _shape
        ?? throw Invariant("This operation requires its configured complete adjacency shape.");

    /// <summary>Releases only client-owned scalar rows and generation reservations.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        var failure = GraphReadCleanup.Capture(_features, null);
        _features = null;

        if (_proofStorageCatalog is { } proofStorages)
        {
            failure = proofStorages.Release(failure);
            _proofStorageCatalog = null;
        }

        // WHY: Each retained witness has one owner even when From and To name the same native row.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < _rows.Count; index++)
        {
            var cleanup = GraphReadCleanup.Capture(_rows[index], null);

            if (cleanup is not null)
            {
                failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
            }
        }

        if (_generationState is { } generations)
        {
            failure = generations.Release(failure);
            _generationState = null;
        }

        _originals.Clear();
        _originalAddresses?.Clear();
        _hostOriginalAddresses?.Clear();
        if (_lifecycle is { } lifecycle)
        {
            failure = lifecycle.Release(failure);
            _lifecycle = null;
        }

        failure = MySqlGraphMutationCleanup.Release(
            Frame.Boundary,
            Frame.Execution,
            _hostAddressReservations,
            failure);

        _hostAddressReservations = 0;
        if (_canonicalPrincipals is { } principals)
        {
            failure = MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, principals.Count, failure);
            principals.Clear();
        }

        if (_sourceWitnesses is { } sourceWitnesses)
        {
            failure = sourceWitnesses.Release(failure);
            _sourceWitnesses = null;
        }

        _rows.Clear();
        From = null;
        To = null;
        _addressFrom = null;
        _addressTo = null;
        _additionKey = null;
        Array.Clear(_scope);
        GraphReadCleanup.Throw(failure);
    }

    /// <summary>Acquires the actual retained-generation envelope for one coordinated Host transition.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> HostAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphKey,
        object operation,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken
    )
    {
        frame.RequireHostBinding(binding);

        return CreateAsync(
            frame,
            binding,
            graphKey,
            operation,
            AcquisitionKind.Host,
            cancellationToken,
            sourceGuard);
    }

    /// <summary>Retains a genuine missing scope point after an admitted new instance insert.</summary>
    /// <remarks>No header, generation or coverage is created; initialization remains an explicit rebuild.</remarks>
    internal static async ValueTask<MySqlGraphWriteProtection> UninitializedHostAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphKey,
        object operation,
        CancellationToken cancellationToken
    )
    {
        frame.RequireHostBinding(binding);
        binding.ValidateReferenceAddress();

        if (!binding.Descriptor.GraphKeyType.IsInstanceOfType(graphKey)
            || binding.Descriptor.Adjacency is null
            || binding.Descriptor.HostReadProofs.Count != 0)
        {
            throw Invariant("New-instance admission requires its actual adjacency-only final graph key.");
        }

        var protection = new MySqlGraphWriteProtection(frame, binding, graphKey, operation, AcquisitionKind.Host);

        try
        {
            await protection
                .RequireRangeIsolationAsync(cancellationToken)
                .ConfigureAwait(false);

            var table = protection._tables[GraphAdjacencyTableRole.Scope];
            var values = protection.ScopeValues(table);
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    protection.Frame,
                    table,
                    values.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            if (index is not "PRIMARY")
            {
                throw Invariant("The new instance's missing scope requires its actual primary index.");
            }

            using var header = await protection
                .ReadSingleAsync(table, values, update: true, cancellationToken)
                .ConfigureAwait(false);

            await MySqlGraphNativeIndexQualification
                .EnsureHeaderUniqueAsync(
                    protection.Frame,
                    table,
                    cancellationToken)
                .ConfigureAwait(false);

            if (header is not null)
            {
                throw Invariant("An admitted new instance cannot bypass an existing adjacency scope.");
            }

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            var cleanup = GraphReadCleanup.Capture(protection, null);
            GraphReadCleanup.Throw(
                cleanup is null
                    ? primary
                    : MySqlGraphMutationCleanup.Append(frame.Boundary, primary, cleanup));

            throw;
        }
    }

    /// <summary>Captures a genuine current source point under its complete native physical key.</summary>
    /// <remarks>Host points extend only this owner; copied tracker values never become source witnesses.</remarks>
    internal async ValueTask<ProtectedRow?> CaptureHostPointAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> address,
        bool before,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host)
        {
            throw Invariant("Host point capture requires its dedicated transition protection.");
        }

        var table = SourceWitnesses.ModelTable(source.Metadata);
        var index = await MySqlGraphNativeIndexQualification
            .QualifyIndexAsync(
                Frame,
                table,
                address.Keys.ToArray(),
                cancellationToken)
            .ConfigureAwait(false);

        var read = await DrainAsync(table, address, null, index, cancellationToken)
            .ConfigureAwait(false);

        var native = read.RequireNativePrefix(Frame, table);
        var row = await CaptureRootAsync(
                source,
                BindCurrentAddress(source, address, native.Primary(Frame, table)),
                before
                    ? SourceCapturePhase.BeforeSource
                    : SourceCapturePhase.CurrentReadback,
                cancellationToken)
            .ConfigureAwait(false);

        if (row is not null
            && source.Kind is GraphSourceKind.Edge)
        {
            // WHY: The key is the actual owned row array, not a caller-supplied address. Multiple
            // Host originals share one generation envelope without weakening local writer witnesses.
            (_hostOriginalAddresses ??= new Dictionary<object?[], OriginalAddress>(ReferenceEqualityComparer.Instance))
                .Add(
                    row.Values,
                    new OriginalAddress(
                        table,
                        address.ToDictionary(pair => pair.Key, pair => pair.Value),
                        null,
                        native));

            if (before)
            {
                _originals.Add(row);
            }
        }

        return row;
    }

    /// <summary>Enumerates only originals incident to one actual protected node, retaining native gap locks.</summary>
    internal async ValueTask<IReadOnlyList<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Address)>>
        CaptureHostIncidentAddressesAsync(
            ProtectedRow node,
            CancellationToken cancellationToken
        )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host
            || !_rows.Contains(node)
            || node.Source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw Invariant("Incident Host capture requires this protection's genuine node witness.");
        }

        var result = new List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)>();

        // WHY: CaptureHostIncidentAddressesAsync walks Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < Descriptor.Sources.Count; sourceIndex++)
        {
            var source = Descriptor.Sources[sourceIndex];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            for (var side = 0; side < 2; side++)
            {
                var endpoint = side == 0
                    ? source.SourceKey!
                    : source.TargetKey!;

                if (!await CanAddressEndpointAsync(endpoint, node, cancellationToken)
                    .ConfigureAwait(false))
                {
                    continue;
                }

                var address = ScopeValues(source);
                AddEndpointValues(address, endpoint, node);
                await CaptureHostAddressesAsync(source, address, result, cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        return result;
    }

    /// <summary>Captures a genuinely declared dependency impact domain, not the whole graph after every save.</summary>
    internal async ValueTask<IReadOnlyList<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Address)>>
        CaptureHostDomainAddressesAsync(
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host
            || _sourceGuard is null)
        {
            throw Invariant("A nonlocal Host impact requires its actual declared proof-domain protection.");
        }

        var result = new List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)>();
        await CaptureHostAddressesAsync(source, ScopeValues(source), result, cancellationToken)
            .ConfigureAwait(false);

        return result;
    }

    /// <summary>Captures one structurally changed instance's originals under its actual owned point.</summary>
    internal async ValueTask<IReadOnlyList<(GraphSourceDescriptor Source, Dictionary<IProperty, object?> Address)>>
        CaptureHostInstanceAddressesAsync(
            ProtectedRow instance,
            GraphSourceDescriptor source,
            CancellationToken cancellationToken
        )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host
            || instance.Source.Kind is not GraphSourceKind.Instance
            || !_rows.Any(row => ReferenceEquals(row.Root, instance.Root)
                && ReferenceEquals(row.Values, instance.Values)))
        {
            throw Invariant("A structural instance impact requires its actual owned before point.");
        }

        var result = new List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)>();
        await CaptureHostAddressesAsync(
                source,
                ScopeValues(source),
                result,
                cancellationToken,
                Descriptor.FixedInstanceKey is not null)
            .ConfigureAwait(false);

        return result;
    }

    private async ValueTask CaptureHostAddressesAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> address,
        List<(GraphSourceDescriptor, Dictionary<IProperty, object?>)> result,
        CancellationToken cancellationToken,
        bool fixedInstance = false
    )
    {
        MySqlGraphNativeProtectionRead.Prefix? native = null;
        var table = SourceWitnesses.ModelTable(source.Metadata);

        if (address.Count != 0)
        {
            var index = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    Frame,
                    table,
                    address.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            var read = await DrainAsync(table, address, null, index, cancellationToken)
                .ConfigureAwait(false);

            native = read
                .RequireNativePrefix(Frame, table)
                .Primary(Frame, table);
        }
        else if (_sourceGuard is null
            && !fixedInstance)
        {
            throw Invariant("An inherited Host impact needs the captured complete native domain guard.");
        }

        var purpose = new HostRangeRead(
            this,
            source,
            address,
            native,
            SourceWitnesses.TryRequireGuardedRead(source));

        // WHY: Only this actual capture publishes the purpose. A copied address/native prefix
        // cannot manufacture a reusable range capability outside the owning capture lifetime.
        _hostRange = purpose;

        try
        {
            using var root = MySqlGraphWriterSourceQuery.BindHostRange(purpose);

            while (true)
            {
                using var rows = await root
                    .ReadAsync(Frame.Execution, 128, cancellationToken)
                    .ConfigureAwait(false);

                if (rows is null)
                {
                    break;
                }

                var locator = source.Metadata.FindPrimaryKey()!.Properties;

                for (var row = 0; row < rows.Count; row++)
                {
                    Frame.Execution.Retain(1);
                    _hostAddressReservations++;
                    var point = new Dictionary<IProperty, object?>(locator.Count);

                    // WHY: CaptureHostAddressesAsync appends locator entries directly in their existing traversal
                    // order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var column = 0; column < locator.Count; column++)
                    {
                        var property = locator[column];
                        point.Add(
                            property,
                            property
                                .GetKeyValueComparer()
                                .Snapshot(root.Value(rows[row], property)));
                    }

                    result.Add((source, point));
                }
            }
        }
        finally
        {
            _hostRange = null;
        }
    }

    /// <summary>Acquires actual current graph/endpoints/originals and complete logical addition guards.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => LocalCoreAsync(frame, request, null, cancellationToken, acquired);

    /// <summary>Consumes the real already protected closure before reading current source participants.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(guard);

        return LocalCoreAsync(frame, request, guard, cancellationToken, acquired);
    }

    private static async ValueTask<MySqlGraphWriteProtection> LocalCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                request.Binding.HostBinding,
                request.Binding.Graph.Key,
                request,
                AcquisitionKind.Local,
                cancellationToken,
                guard,
                acquired: acquired)
            .ConfigureAwait(false);

        var transferred = acquired is not null;

        try
        {
            protection._additionKey = request.Key;
            protection.From = await protection
                .RequireNodeAsync(request.Structure.Source, cancellationToken)
                .ConfigureAwait(false);

            protection.To = await protection
                .RequireNodeAsync(request.Structure.Target, cancellationToken)
                .ConfigureAwait(false);

            var kind = request.Binding.ResolveKind(request.Structure);
            await protection
                .ResolveOriginalsAsync<TNodeKey, TEdgeKey>(request.Key, kind, cancellationToken)
                .ConfigureAwait(false);

            await protection
                .LockLogicalAsync(request.Key, cancellationToken)
                .ConfigureAwait(false);

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            if (!transferred)
            {
                var cleanup = GraphReadCleanup.Capture(protection, null);

                if (cleanup is not null)
                {
                    frame.Boundary.RecordCleanup(cleanup);
                }
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    /// <summary>Protects a complete logical removal even when no participating original is found.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => LocalCoreAsync(frame, request, null, cancellationToken, acquired);

    /// <summary>Consumes the real already protected closure before reading current source participants.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> LocalAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(guard);

        return LocalCoreAsync(frame, request, guard, cancellationToken, acquired);
    }

    private static async ValueTask<MySqlGraphWriteProtection> LocalCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphMutationScope frame,
        GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        MySqlGraphNativeProofGuard? guard,
        CancellationToken cancellationToken,
        Action<MySqlGraphWriteProtection>? acquired = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                request.Binding.HostBinding,
                request.Binding.Graph.Key,
                request,
                AcquisitionKind.Local,
                cancellationToken,
                guard,
                acquired: acquired)
            .ConfigureAwait(false);

        var transferred = acquired is not null;

        try
        {
            EdgeKind? kind = null;

            if (!protection.Descriptor.IsMultigraph)
            {
                if (request.Key is not SimpleEdgeKey<TNodeKey> simple)
                {
                    throw Invariant("A simple writer requires its complete structural edge key.");
                }

                simple.EnsureValid();
                protection.From = await protection
                    .RequireNodeAsync(simple.First, cancellationToken)
                    .ConfigureAwait(false);

                protection.To = await protection
                    .RequireNodeAsync(simple.Second, cancellationToken)
                    .ConfigureAwait(false);

                kind = simple.Kind;
            }

            await protection
                .ResolveOriginalsAsync<TNodeKey, TEdgeKey>(request.Key, kind, cancellationToken)
                .ConfigureAwait(false);

            await protection
                .LockLogicalAsync(request.Key, cancellationToken)
                .ConfigureAwait(false);

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            if (!transferred)
            {
                var cleanup = GraphReadCleanup.Capture(protection, null);

                if (cleanup is not null)
                {
                    frame.Boundary.RecordCleanup(cleanup);
                }
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    /// <summary>Creates a real unvalidated target inside the marker under a complete write-pause barrier.</summary>
    internal static ValueTask<MySqlGraphWriteProtection> BootstrapAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull => CreateAsync(frame, binding, graphKey, binding, bootstrap: true, cancellationToken);

    /// <summary>Acquires complete current inspection barriers without creating a target or changing coverage.</summary>
    internal static async ValueTask<MaintenanceScope> InspectAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                graphKey,
                binding,
                AcquisitionKind.Inspection,
                cancellationToken)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Acquires all requested feature sources under the guard selected before source observation.</summary>
    internal static async ValueTask<MaintenanceScope> InspectAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken,
        IReadOnlyList<GraphPrivateProofSchema.Binding>? privateStorage = null
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                graphKey,
                binding,
                AcquisitionKind.Inspection,
                cancellationToken,
                sourceGuard,
                requiredSources,
                privateStorage)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Owns a new target under the complete native recovery barrier without trusting old coverage.</summary>
    internal static async ValueTask<MaintenanceScope> AcquireRebuildAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                graphKey,
                binding,
                AcquisitionKind.Rebuild,
                cancellationToken)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Prepares the same declared source closure before allocating an owned rebuild target.</summary>
    internal static async ValueTask<MaintenanceScope> AcquireRebuildAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken,
        IReadOnlyList<GraphPrivateProofSchema.Binding>? privateStorage = null
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                graphKey,
                binding,
                AcquisitionKind.Rebuild,
                cancellationToken,
                sourceGuard,
                requiredSources,
                privateStorage)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Rejects a stale handle or an attempt to attach it to a different immutable operation.</summary>
    internal void RequireOperation(
        object operation
    )
    {
        Validate();

        if (!ReferenceEquals(_operation, operation))
        {
            throw new InvalidOperationException("The native protection belongs to another logical operation.");
        }
    }

    /// <summary>Checks the original frame before dependent reads, compact resolution or derived effects.</summary>
    internal void Validate() => ValidateSourceOperand(Frame);

    /// <summary>
    /// Checks the actual source operand without validating rows or recursively entering a source read.
    /// </summary>
    internal void ValidateSourceOperand(
        MySqlGraphMutationScope frame
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (_invalidated
            || !ReferenceEquals(frame, Frame)
            || !ReferenceEquals(_boundary, Frame.Boundary)
            || (_sourceGuard is null
                && _acquisitionKind is not AcquisitionKind.Host
                && !ReferenceEquals(_binding, Frame.Binding))
            || !ReferenceEquals(_binding.Context, Frame.Lease.Context))
        {
            throw new InvalidOperationException("The native write protection is no longer valid for this frame.");
        }

        if (_sourceGuard is not null
            || _acquisitionKind is AcquisitionKind.Host)
        {
            Frame.RequireHostBinding(_binding);
        }

        _binding.Validate();
        Frame.Validate(Frame.Execution.CancellationToken);
    }

    /// <summary>Rejects source authority retrofitted by another guard or after an unguarded acquisition.</summary>
    internal void ValidateSourceGuard(
        MySqlGraphMutationScope frame,
        MySqlGraphNativeProofGuard guard
    )
    {
        ValidateSourceOperand(frame);

        if (!ReferenceEquals(_sourceGuard, guard))
        {
            throw new InvalidOperationException(
                "The source capability does not belong to the guard selected before this operation's acquisition.");
        }
    }

    /// <summary>Prepares the declared source's native locator under this frame.</summary>
    internal ValueTask EnsureSourceLocatorAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    ) => SourceWitnesses.EnsureSourceLocatorAsync(source, cancellationToken);

    /// <summary>Prepares source columns before publishing page or membership queries.</summary>
    internal ValueTask EnsureSourceReadBasisAsync(
        GraphSourceDescriptor source,
        CancellationToken cancellationToken
    ) => SourceWitnesses.EnsureSourceReadBasisAsync(source, cancellationToken);

    /// <summary>Requires held post-MDL source facts without issuing another catalog read.</summary>
    internal void RequireSourceReadBasis(
        GraphSourceDescriptor source
    ) => SourceWitnesses.RequireSourceReadBasis(source);

    /// <summary>Borrows the current native columns of this declared source.</summary>
    internal MySqlGraphNativeColumnFacts.ProtectedColumns? RequireSourceColumns(
        GraphSourceDescriptor source
    ) => SourceWitnesses.RequireSourceColumns(source);

    /// <summary>Requires this frame's complete-primary locator certificate.</summary>
    internal MySqlGraphNativeLocator RequireSourceLocator(
        GraphSourceDescriptor source
    ) => SourceWitnesses.RequireSourceLocator(source);

    /// <summary>Borrows this declared source's complete scoped native acquisition when available.</summary>
    internal MySqlGraphNativeProtectionRead.Prefix? TryRequireSourceScope(
        GraphSourceDescriptor source
    ) => SourceWitnesses.TryRequireSourceScope(source);

    private void RetainSourceLocator(
        IEntityType metadata,
        MySqlGraphNativeLocator locator
    ) => SourceWitnesses.RetainSourceLocator(metadata, locator);

    private void RequireDeclaredSource(
        GraphSourceDescriptor source
    )
    {
        if (!Descriptor.Sources.Any(candidate => ReferenceEquals(candidate, source)))
        {
            throw Invariant("The source locator belongs to another graph definition.");
        }
    }

    /// <summary>Bootstraps a real current scope or point before any metadata-only certificate is allowed.</summary>
    internal static async ValueTask<(MySqlGraphNativeLocator Locator, MySqlGraphNativeProtectionRead.Prefix Prefix)>
        AcquireCurrentLocatorAsync(
            MySqlGraphMutationScope frame,
            MySqlGraphMutationTable table,
            IReadOnlyDictionary<IProperty, object?> values,
            MySqlGraphWriterLock locking,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> comparisons,
            CancellationToken cancellationToken
        )
    {
        await RequireRangeIsolationAsync(frame, frame.Binding, cancellationToken)
            .ConfigureAwait(false);

        MySqlGraphNativeProtectionRead? read = null;
        MySqlGraphNativeLocator? locator = null;
        Exception? failure = null;
        var mismatch = false;

        try
        {
            var opened = await MySqlGraphNativeProtectionRead
                .OpenRangeAsync(
                    frame,
                    table,
                    values,
                    locking,
                    cancellationToken,
                    comparisons: comparisons)
                .ConfigureAwait(false);

            read = opened.Read;
            var native = read.RequireNativeReader();
            var projection = locking is MySqlGraphWriterLock.Share
                ? table.Properties.Length
                : 1;

            if (native.FieldCount != projection + comparisons.Count)
            {
                throw Invariant("The actual first current-source read lost its closed native projection.");
            }

            while (await read
                .ReadNativeAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                frame.Execution.AcquireTransition();
                frame.Validate(cancellationToken);

                for (var comparison = 0; comparison < comparisons.Count; comparison++)
                {
                    mismatch |= !native.GetBoolean(projection + comparison);
                }
            }

            if (await read
                .NextNativeResultAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The actual first current-source read returned another native result.");
            }

            frame.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, read, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                locator = await (read ?? throw Invariant("The first current-source producer is absent."))
                    .CompleteLocatorAsync(cancellationToken)
                    .ConfigureAwait(false);

                locator.RequireCurrent(frame, table);

                if (mismatch)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "The native source address contradicts its actual graph scope.");
                }
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        GraphReadCleanup.Throw(failure);

        return (locator ?? throw Invariant("The first current-source locator was not completed."),
            (read ?? throw Invariant("The first current-source producer is absent."))
            .RequireNativePrefix(frame, table));
    }

    /// <summary>Touches only actual table metadata after a genuine first InnoDB marker already exists.</summary>
    internal static async ValueTask<MySqlGraphNativeLocator> AcquireMetadataLocatorAsync(
        MySqlGraphMutationScope frame,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphNativeProtectionRead? read = null;
        MySqlGraphNativeLocator? locator = null;
        Exception? failure = null;

        try
        {
            read = await MySqlGraphNativeProtectionRead
                .OpenLocatorMetadataAsync(frame, table, cancellationToken)
                .ConfigureAwait(false);

            var native = read.RequireNativeReader();

            if (native.FieldCount != 1
                || await read
                    .ReadNativeAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await read
                    .NextNativeResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("The metadata-only source locator returned an unexpected native result.");
            }

            frame.Validate(cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(frame.Boundary, read, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                locator = await (read ?? throw Invariant("The source metadata producer is absent."))
                    .CompleteLocatorAsync(Array.Empty<IProperty>(), "PRIMARY", cancellationToken)
                    .ConfigureAwait(false);

                locator.RequireCurrent(frame, table);
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        GraphReadCleanup.Throw(failure);

        return locator ?? throw Invariant("The actual source locator was not completed.");
    }

    /// <summary>Records possible dispatch before issuing any original, compact or derived DML.</summary>
    internal void BeforeEffect()
    {
        Validate();

        if (_acquisitionKind is AcquisitionKind.Inspection or AcquisitionKind.Rebuild or AcquisitionKind.Online)
        {
            _maintenanceEffectVersion = checked(_maintenanceEffectVersion + 1);
        }

        _boundary.RecordPossibleEffect();
    }

    /// <summary>
    /// Invalidates the ended operation and reports whether its actual native barriers survived compensation.
    /// </summary>
    internal MySqlGraphProtectionRollback ReconcileRollback()
    {
        _invalidated = true;

        if (!ReferenceEquals(_boundary, Frame.Boundary)
            || !_boundary.HasQualifiedRollbackMarker
            || !_boundary.MarkerRolledBack
            || !_boundary.MarkerReleased
            || !_boundary.FinalIdentityVerified
            || _boundary.FinalTransactionActive is not true
            || _boundary.CleanupFailures.Count != 0)
        {
            return MySqlGraphProtectionRollback.Unverified;
        }

        // WHY: InnoDB retains acquired locks after ROLLBACK TO, but inserted header/target rows are
        // undone. Their vanished anchor can never be represented by a reusable protected handle.
        return _generationState?.BootstrapChangedState is true
            ? MySqlGraphProtectionRollback.BootstrapStateLost
            : MySqlGraphProtectionRollback.NativeLocksRetained;
    }

    private static async ValueTask<MySqlGraphWriteProtection> CreateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphKey,
        object operation,
        bool bootstrap,
        CancellationToken cancellationToken
    ) => await CreateAsync(
            frame,
            binding,
            graphKey,
            operation,
            bootstrap
                ? AcquisitionKind.Bootstrap
                : AcquisitionKind.Local,
            cancellationToken)
        .ConfigureAwait(false);

    private static async ValueTask<MySqlGraphWriteProtection> CreateAsync(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        object graphKey,
        object operation,
        AcquisitionKind acquisitionKind,
        CancellationToken cancellationToken,
        MySqlGraphNativeProofGuard? sourceGuard = null,
        IReadOnlyList<GraphSourceDescriptor>? requiredSources = null,
        IReadOnlyList<GraphPrivateProofSchema.Binding>? privateStorage = null,
        Action<MySqlGraphWriteProtection>? acquired = null,
        MySqlGraphPrivateProofInitializationScope? initialization = null
    )
    {
        var bootstrap = acquisitionKind is AcquisitionKind.Bootstrap or AcquisitionKind.Rebuild;
        var maintenance = acquisitionKind is AcquisitionKind.Inspection or AcquisitionKind.Rebuild;
        var selected = requiredSources?.ToArray();

        if (selected is not null)
        {
            foreach (var property in selected)
            {
                _ = GraphSourceScope.Resolve(binding.Descriptor, property);
            }
        }

        frame.Validate(cancellationToken);
        binding.ValidateReferenceAddress();

        if ((sourceGuard is null
                && acquisitionKind is not AcquisitionKind.Host
                && !ReferenceEquals(binding, frame.Binding))
            || !ReferenceEquals(binding.Context, frame.Lease.Context)
            || !binding.Descriptor.GraphKeyType.IsInstanceOfType(graphKey))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The protected operation does not belong to the frame's complete graph binding.");
        }

        if (sourceGuard is not null)
        {
            if (binding.Descriptor.HostReadProofs.Count == 0)
            {
                throw Unsupported("A guarded source path requires its actual declared Host proof closure.");
            }

            // WHY: This consumes admission already captured by B. It never registers a new
            // definition or widens the closed native envelope after source effects.
            frame.RequireHostBinding(binding);
        }

        var protection = new MySqlGraphWriteProtection(
            frame,
            binding,
            graphKey,
            operation,
            acquisitionKind,
            sourceGuard,
            initialization);

        var transferred = false;

        try
        {
            if (acquired is not null)
            {
                acquired(protection);
                transferred = true;
            }

            await protection
                .RequireRangeIsolationAsync(cancellationToken)
                .ConfigureAwait(false);

            // WHY: CreateAsync walks protection.Descriptor.Sources in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < protection.Descriptor.Sources.Count; index++)
            {
                var source = protection.Descriptor.Sources[index];

                if (source.Kind is GraphSourceKind.Instance
                        or GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                        or GraphSourceKind.Edge
                    || selected?.Contains(source) is true)
                {
                    if (initialization is not null)
                    {
                        initialization.RequireCurrent(frame, binding);
                        _ = MySqlGraphWriterSourceQuery.InspectShape(binding, source);
                    }
                    else if (sourceGuard is null)
                    {
                        MySqlGraphWriterSourceQuery.ValidateShape(source);
                    }
                    else
                    {
                        _ = MySqlGraphWriterSourceQuery.InspectShape(binding, source);

                        if (binding.Descriptor.HostReadProofs.Any(proof =>
                            proof.SourcePaths.Contains(source.Path, StringComparer.Ordinal)
                            || ReferenceEquals(proof.OwnerSource, source)))
                        {
                            var read = await sourceGuard
                                .OpenSourceReadAsync(protection, source, cancellationToken)
                                .ConfigureAwait(false);

                            protection.SourceWitnesses.RetainGuardedRead(source, read);
                        }
                    }
                }
            }

            if (protection.Descriptor.Adjacency is not null)
            {
                await protection
                    .GenerationState
                    .LockHeaderAsync(bootstrap, cancellationToken)
                    .ConfigureAwait(false);
            }

            if (bootstrap
                || maintenance
                || protection.Descriptor.Adjacency is null)
            {
                if (selected?.Any(source => GraphSourceScope.IsAuxiliary(source.Kind)) is true)
                {
                    var physical = protection
                        .Descriptor
                        .Sources
                        .Where(source => selected.Contains(source)
                            || source.Kind is GraphSourceKind.Instance
                                or GraphSourceKind.Node
                                or GraphSourceKind.HostNode
                                or GraphSourceKind.Edge)
                        .ToArray();

                    protection._features = await MySqlGraphFeatureProtection
                        .AcquireAsync(
                            frame,
                            binding,
                            graphKey,
                            physical,
                            cancellationToken)
                        .ConfigureAwait(false);
                }
                else
                {
                    await protection
                        .LockPhysicalScopesAsync(cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            // WHY: CreateAsync walks protection.Descriptor.Sources in stored order, completing each native operation
            // before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < protection.Descriptor.Sources.Count; index++)
            {
                var source = protection.Descriptor.Sources[index];

                if (source.Kind is GraphSourceKind.Instance
                        or GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                        or GraphSourceKind.Edge
                    || selected?.Contains(source) is true)
                {
                    await protection
                        .EnsureSourceReadBasisAsync(source, cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await protection
                .PrepareCanonicalPrincipalsAsync(selected, cancellationToken)
                .ConfigureAwait(false);

            privateStorage ??= MySqlGraphVersions.PrivateStorage(protection.Descriptor);

            if (privateStorage.Count != 0)
            {
                // WHY: Missing and orphan rows require a complete graph-address range, not
                // the finding sample or lazily acquired point locks after source inspection.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < privateStorage.Count; index++)
                {
                    await protection
                        .PrepareProofStorageAsync(privateStorage[index], cancellationToken)
                        .ConfigureAwait(false);
                }
            }

            await protection
                .RequireGraphAsync(cancellationToken)
                .ConfigureAwait(false);

            if (bootstrap)
            {
                if (acquisitionKind is AcquisitionKind.Rebuild
                    && protection.GenerationState.ObservedGenerations is { } observations
                    && observations.Any(observation => observation.Generation == 0 || !observation.ShapeMatches))
                {
                    throw Unsupported("A retained incompatible decoder requires its coordinated mapping migration.");
                }

                await protection
                    .GenerationState
                    .AllocateTargetAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            protection.Validate();

            return protection;
        }
        catch (Exception primary)
        {
            if (!transferred)
            {
                var cleanup = GraphReadCleanup.Capture(protection, null);

                if (cleanup is not null)
                {
                    frame.Boundary.RecordCleanup(cleanup);
                }
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    private ValueTask PrepareProofStorageAsync(
        GraphPrivateProofSchema.Binding expected,
        CancellationToken cancellationToken
    ) => ProofStorages.PrepareAsync(expected, cancellationToken);

    private ProofStorage RequireProofStorage(
        GraphPrivateProofSchema.Binding expected
    ) => ProofStorages.Require(expected);

    /// <summary>Gets an actually selected immutable table binding from this protected graph layout.</summary>
    internal MySqlGraphMutationTable Table(
        GraphAdjacencyTableRole role
    )
    {
        Validate();

        return _tables.TryGetValue(role, out var table)
            ? table
            : throw Unsupported("The actual graph layout does not select this compact storage role.");
    }

    private ValueTask RequireRangeIsolationAsync(
        CancellationToken cancellationToken
    ) => RequireRangeIsolationAsync(Frame, _binding, cancellationToken);

    /// <summary>Checks the existing qualified native range-isolation contract on a borrowed frame.</summary>
    internal static async ValueTask RequireRangeIsolationAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        CancellationToken cancellationToken
    )
    {
        var transaction = scope.Lease.Connection.CurrentTransaction?.GetDbTransaction();

        if (transaction is not MySqlTransaction
            || transaction.IsolationLevel is not (IsolationLevel.RepeatableRead
                or IsolationLevel.Unspecified
                or IsolationLevel.Snapshot))
        {
            throw Unsupported(
                "This native absence-protection route requires the qualified RepeatableRead transaction.");
        }

        // WHY: The pinned native driver issues SET TRANSACTION REPEATABLE READ for Unspecified
        // and Snapshot too. Its transaction property retains the requested enum, unlike that SQL.
        // A mutable session default is not evidence of the already-started transaction's isolation.
        var state = await MySqlGraphRuntimeFacts
            .ReadTransactionStateAsync(
                scope.Lease,
                scope.Execution,
                cancellationToken)
            .ConfigureAwait(false);

        binding.ReferenceProvider.ValidateExecutionAddress(
            binding.ReferenceDomain.StoreAddress,
            scope.Lease.NativeConnection,
            state.Database);

        if (!state.Active)
        {
            throw Unsupported("The native range barrier requires the active original Host transaction.");
        }

        scope.Validate(cancellationToken);
    }

    /// <summary>Revalidates final instance participation before publishing a structural Host transition.</summary>
    internal ValueTask RequireHostInstanceAsync(
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_acquisitionKind is not AcquisitionKind.Host)
        {
            throw Invariant("Final Host instance verification requires the actual Host transition.");
        }

        return RequireGraphAsync(cancellationToken, SourceCapturePhase.CurrentReadback);
    }

    private async ValueTask RequireGraphAsync(
        CancellationToken cancellationToken,
        SourceCapturePhase phase = SourceCapturePhase.BeforeSource
    )
    {
        var declared = false;
        var found = false;

        // WHY: RequireGraphAsync walks Descriptor.Sources in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Instance)
            {
                continue;
            }

            declared = true;

            if (SourceWitnesses.TryRequireGuardedRead(source) is not null)
            {
                var captured = await CaptureRootAsync(
                        source,
                        SourceWitnesses.BindScope(source, MySqlGraphWriterLock.Share),
                        phase,
                        cancellationToken)
                    .ConfigureAwait(false);

                found |= captured is not null;

                continue;
            }

            using var root = SourceWitnesses.BindScope(source, MySqlGraphWriterLock.Share);

            using var rows = await root
                .ReadAsync(Frame.Execution, 1, cancellationToken)
                .ConfigureAwait(false);

            found |= rows is { Count: > 0 };
        }

        if (declared && !found)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Graph,
                "The required graph instance is absent from its protected current population.");
        }
    }

    private async ValueTask LockPhysicalScopesAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: This physical scan deliberately has no participation/global predicate. Presently
        // excluded rows and empty ranges are part of the barrier before ordinary EF current reads.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge))
            {
                continue;
            }

            await SourceWitnesses
                .EnsureScopeAsync(source, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private Dictionary<IProperty, object?> ScopeValues(
        GraphSourceDescriptor source
    )
    {
        var values = new Dictionary<IProperty, object?>();

        if (source.GraphKey is { } key)
        {
            var parts = MySqlGraphProjection.Split(key, GraphKey);

            for (var index = 0; index < key.Components.Count; index++)
            {
                var component = key.Components[index];

                if (component.Property is { } property)
                {
                    values.Add(property.Metadata, parts[index]);
                }
            }
        }

        return values;
    }

    private async ValueTask PrepareCanonicalPrincipalsAsync(
        GraphSourceDescriptor[]? selected,
        CancellationToken cancellationToken
    )
    {
        if (selected is null)
        {
            return;
        }

        foreach (var dependent in selected)
        {
            RequireDeclaredSource(dependent);

            foreach (var endpoint in Endpoints(dependent))
            {
                if (endpoint.PrincipalSourcePath is null
                    || _canonicalPrincipals?.Any(read =>
                        ReferenceEquals(read.Dependent, dependent) && ReferenceEquals(read.Endpoint, endpoint)) is true)
                {
                    continue;
                }

                var read = await CanonicalPrincipalRead
                    .BindAsync(this, dependent, endpoint, cancellationToken)
                    .ConfigureAwait(false);

                Frame.Execution.Retain(1);

                try
                {
                    (_canonicalPrincipals ??= []).Add(read);
                }
                catch (Exception primary)
                {
                    GraphReadCleanup.Throw(
                        MySqlGraphMutationCleanup.Release(
                            Frame.Boundary,
                            Frame.Execution,
                            1,
                            primary));

                    throw;
                }
            }
        }

        static IEnumerable<GraphKeyDescriptor> Endpoints(
            GraphSourceDescriptor source
        )
        {
            if (source.SourceKey is { } first)
            {
                yield return first;
            }

            if (source.TargetKey is { } second)
            {
                yield return second;
            }

            // WHY: Yield role key bindings in captured source-role order after the direct endpoint key bindings.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                if (role.KeyBinding is { } key)
                {
                    yield return key;
                }
            }
        }
    }

    internal Dictionary<IProperty, object?> ScopeValues(
        MySqlGraphMutationTable table
    )
    {
        var header = _tables[GraphAdjacencyTableRole.Scope];
        var properties = header.Metadata.FindPrimaryKey()!.Properties;
        var values = new Dictionary<IProperty, object?>(properties.Count);

        if (properties.Count != _scope.Length)
        {
            throw Invariant("The installed scope tuple differs from the complete canonical graph scope.");
        }

        for (var index = 0; index < properties.Count; index++)
        {
            values.Add(table.Property(properties[index].Name), _scope[index]);
        }

        return values;
    }

    private async ValueTask<MySqlGraphNativeProtectionRead> DrainAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        IReadOnlyDictionary<IProperty, object?>? alternative,
        string index,
        CancellationToken cancellationToken,
        MySqlGraphWriterLock locking = MySqlGraphWriterLock.Update
    )
    {
        // WHY: The sole native range producer captures the prefix once and chooses wide S
        // versus constant X projection. This caller never rebuilds that native statement.
        MySqlGraphNativeProtectionRead? protectionRead = null;
        Exception? failure = null;

        try
        {
            var opened = await MySqlGraphNativeProtectionRead
                .OpenRangeAsync(
                    Frame,
                    table,
                    values,
                    locking,
                    cancellationToken,
                    alternative)
                .ConfigureAwait(false);

            protectionRead = opened.Read;

            if (opened.Index != index)
            {
                throw Unsupported("The actual source guard changed before its protected native read.");
            }

            while (await protectionRead
                .ReadNativeAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                // WHY: Every protected physical row is search work even when a later EF
                // participation predicate excludes it; the scanned population is never retained.
                Frame.Execution.AcquireTransition();
                Frame.Execution.Checkpoint(cancellationToken);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, protectionRead, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        var completed = protectionRead ?? throw Invariant("The native physical protection reader is absent.");

        if (Descriptor.Sources.Any(source => ReferenceEquals(source.Metadata, table.Metadata)))
        {
            var locator = await completed
                .CompleteLocatorAsync(cancellationToken)
                .ConfigureAwait(false);

            RetainSourceLocator(table.Metadata, locator);
        }
        else
        {
            await completed
                .CompleteAsync(cancellationToken)
                .ConfigureAwait(false);
        }

        Frame.Validate(cancellationToken);

        return completed;
    }

    private ValueTask<bool> AcceptLiteralsAsync(
        GraphKeyDescriptor key,
        object value,
        CancellationToken cancellationToken
    ) => MatchLiteralPartsAsync(key, MySqlGraphProjection.Split(key, value), cancellationToken);

    private ValueTask<bool> MatchLiteralPartsAsync(
        GraphKeyDescriptor key,
        IReadOnlyList<object?> components,
        CancellationToken cancellationToken
    ) => MySqlGraphNativeLiteralEquality.MatchAsync(Frame, key, components, cancellationToken);

    private async ValueTask<ProtectedRow> RequireNodeAsync(
        object key,
        CancellationToken cancellationToken
    )
    {
        ProtectedRow? found = null;

        // WHY: RequireNodeAsync walks Descriptor.Sources in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || source.Key is not { } identity
                || !await AcceptLiteralsAsync(identity, key, cancellationToken)
                    .ConfigureAwait(false))
            {
                continue;
            }

            var values = KeyValues(source, identity, key);
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null;

            if (TryRequireSourceScope(source) is null)
            {
                var table = SourceWitnesses.ModelTable(source.Metadata);
                var guardIndex = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        Frame,
                        table,
                        values.Keys.ToArray(),
                        cancellationToken)
                    .ConfigureAwait(false);

                var completed = await DrainAsync(
                        table,
                        values,
                        null,
                        guardIndex,
                        cancellationToken,
                        MySqlGraphWriterLock.Share)
                    .ConfigureAwait(false);

                nativeAddress = completed
                    .RequireNativePrefix(Frame, table)
                    .Primary(Frame, table);
            }

            var row = await CaptureAsync(source, values, cancellationToken, nativeAddress)
                .ConfigureAwait(false);

            if (row is null)
            {
                continue;
            }

            if (found is not null
                && !await SamePhysicalAsync(found, row, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("One canonical node identity resolves to different protected native principals.");
            }

            found ??= row;
        }

        return found
            ?? throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required endpoint is absent from its protected current graph population.");
    }

    private Dictionary<IProperty, object?> KeyValues(
        GraphSourceDescriptor source,
        GraphKeyDescriptor key,
        object value
    )
    {
        if (key.BindingKind is not GraphEndpointBindingKind.Direct)
        {
            throw Unsupported("A canonical principal must be protected through its own direct source mapping.");
        }

        var parts = MySqlGraphProjection.Split(key, value);
        var values = ScopeValues(source);

        for (var index = 0; index < key.Components.Count; index++)
        {
            if (key.Components[index].Property is { } property)
            {
                values[property.Metadata] = parts[index];
            }
        }

        return values;
    }

    private ValueTask<ProtectedRow?> CaptureAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    ) => CaptureRootAsync(
        source,
        BindCurrentAddress(source, values, nativeAddress),
        SourceCapturePhase.BeforeSource,
        cancellationToken);

    private ValueTask<ProtectedRow?> CaptureReadbackAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    ) => CaptureRootAsync(
        source,
        BindCurrentAddress(source, values, nativeAddress),
        SourceCapturePhase.CurrentReadback,
        cancellationToken);

    private MySqlGraphWriterSourceQuery.BoundRoot BindCurrentAddress(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    )
    {
        IEnumerable<KeyValuePair<IProperty, object?>> address = values;

        if (nativeAddress is null
            && TryRequireSourceScope(source) is not null
            && source.GraphKey is { } graph)
        {
            var identity = MySqlGraphWriterSourceQuery.AddressProperties(source);

            // WHY: These entries originated in ScopeValues, not in the requested identity.
            // Their actual native scope is already captured; independent identity overlaps stay ANDed.
            address = values.Where(pair => !graph.Properties.Any(property =>
                    ReferenceEquals(property.Metadata, pair.Key))
                || identity?.Contains(pair.Key) is true);
        }

        // WHY: This private dictionary and metadata filter stay unchanged while both aligned address arrays are built.
        // ReSharper disable once PossibleMultipleEnumeration
        var properties = address
            .Select(pair => pair.Key)
            .ToArray();

        // WHY: Re-read the same unchanged dictionary projection so operands keep their corresponding property order.
        // ReSharper disable once PossibleMultipleEnumeration
        var operands = address
            .Select(pair => pair.Value)
            .ToArray();

        return SourceWitnesses.BindAddress(
            source,
            properties,
            operands,
            MySqlGraphWriterLock.Share,
            _acquisitionKind is AcquisitionKind.Inspection or AcquisitionKind.Rebuild or AcquisitionKind.Online
                ? MaintenanceScope.RequiredProperties(source)
                : null,
            nativeAddress);
    }

    private async ValueTask<ProtectedRow?> CaptureRootAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        SourceCapturePhase phase,
        CancellationToken cancellationToken
    )
    {
        var transferred = false;
        Exception? primaryFailure = null;

        try
        {
            using var batch = await root
                .ReadAsync(Frame.Execution, 2, cancellationToken)
                .ConfigureAwait(false);

            if (batch is null)
            {
                return null;
            }

            if (batch.Count != 1)
            {
                throw Invariant("One complete logical address has multiple participating physical originals.");
            }

            if (phase is SourceCapturePhase.BeforeSource
                && SourceWitnesses.TryRequireGuardedRead(source) is { } read)
            {
                await ObserveSourceBeforeAsync(read, root, batch, cancellationToken)
                    .ConfigureAwait(false);
            }

            Frame.Execution.Retain(1);
            ProtectedRow row;
            var nativeReserved = false;

            try
            {
                var snapshot = new object?[root.Properties.Count];

                for (var index = 0; index < snapshot.Length; index++)
                {
                    snapshot[index] = root
                        .Properties[index]
                        .GetKeyValueComparer()
                        .Snapshot(batch[0][index]);
                }

                Dictionary<IProperty, object?>? nativeValues = null;
                var direct = source.Kind is GraphSourceKind.Edge
                    && MySqlGraphMutationGroup.Find(_binding) is { CaptureDirect: true } group
                    && ReferenceEquals(group.Scope.Binding.Descriptor, Descriptor);

                if (Descriptor.PrivateInstanceProofs is not null
                    || Descriptor.Sources.Any(candidate =>
                        candidate.PrivateProofs is not null || GraphPrivateProofSchema.HasMappedComponents(candidate))
                    || direct)
                {
                    var native = root.BorrowNativePage(batch);
                    var selected = (direct
                            ? GraphWorksetDescriptor
                                .NativeReadFields(Descriptor, source)
                                .Select(field => field.Origin)
                            : MySqlGraphSourceQuery
                                .Locator(source)
                                .Concat(source.Key?.Properties.Select(property => property.Metadata) ?? [])
                                .Concat(
                                    source
                                        .Roles
                                        .Where(role => role.Kind is GraphRoleKind.Version
                                            or GraphRoleKind.Incarnation)
                                        .SelectMany(role => role.Properties)
                                        .Select(property => property.Metadata)))
                        .Where(property => root.Properties.Contains(property))
                        .Distinct()
                        .ToArray();

                    nativeValues = new Dictionary<IProperty, object?>(selected.Length);
                    foreach (var property in selected)
                    {
                        nativeValues.Add(
                            property,
                            native.ProviderValue(0, property)
                                .Value);
                    }

                    Frame.Execution.Retain(1);
                    nativeReserved = true;
                }

                row = new ProtectedRow(source, root, snapshot, Frame.Execution, nativeValues);
                _rows.Add(row);
                transferred = true;
            }
            catch
            {
                Frame.Execution.Release(
                    nativeReserved
                        ? 2
                        : 1);

                throw;
            }

            return row;
        }
        catch (Exception primary)
        {
            primaryFailure = primary;

            throw;
        }
        finally
        {
            var failure = root.ReleaseReadPage(primaryFailure);

            if (!transferred)
            {
                var cleanup = GraphReadCleanup.Capture(root, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }
            }

            if (!ReferenceEquals(failure, primaryFailure))
            {
                GraphReadCleanup.Throw(failure);
            }
        }
    }

    private async ValueTask ObserveSourceBeforeAsync(
        MySqlGraphNativeProofGuard.SourceRead read,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        var native = root.BorrowNativePage(rows);

        var page = await (_sourceGuard ?? throw Invariant("The actual protected source guard is absent."))
            .ObserveSourceBeforeAsync(
                read,
                [MySqlGraphHostDomainProtection.SourceAddress.FromNative(Frame, _binding, native, 0)],
                cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (page.Count != 1
                || !page.Participates(0))
            {
                throw Invariant(
                    "The current participant has no membership under the captured ordinary source baseline.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var cleanup = GraphReadCleanup.Capture(page, null);

        if (cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }

    private ValueTask ObserveCanonicalPageAsync(
        CanonicalPrincipalRead purpose,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]>? rows,
        CancellationToken cancellationToken
    ) => ObserveCanonicalPageAsync(
        purpose,
        rows is null
            ? null
            : root.BorrowNativePage(rows),
        cancellationToken);

    private async ValueTask ObserveCanonicalPageAsync(
        CanonicalPrincipalRead purpose,
        MySqlGraphOrdinarySourceRead.Page? native,
        CancellationToken cancellationToken
    )
    {
        purpose.ValidateOwner(this);
        native?.RequireCurrent(Frame, purpose.Source);

        if (purpose.Proof is not { } proof)
        {
            return;
        }

        var addresses = Array.Empty<MySqlGraphHostDomainProtection.SourceAddress>();

        if (native is not null)
        {
            addresses = new MySqlGraphHostDomainProtection.SourceAddress[native.Count];

            for (var row = 0; row < native.Count; row++)
            {
                addresses[row] = MySqlGraphHostDomainProtection.SourceAddress.FromNative(Frame, _binding, native, row);
            }
        }

        var observed = await proof
            .Guard
            .ObserveCanonicalPrincipalBeforeAsync(proof, addresses, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (observed.Count != addresses.Length)
            {
                throw Invariant("The canonical principal page lost its original ordinary correspondence.");
            }

            for (var index = 0; index < observed.Count; index++)
            {
                if (!observed.Participates(index))
                {
                    throw Invariant("The current Host principal is absent under its original captured headers.");
                }
            }

            purpose.ValidateOwner(this);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var cleanup = GraphReadCleanup.Capture(observed, null);

        if (cleanup is not null)
        {
            failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
        }

        GraphReadCleanup.Throw(failure);
    }

    private async ValueTask ObserveSourcePageAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        MySqlGraphRows<object?[]> rows,
        CancellationToken cancellationToken
    )
    {
        if (SourceWitnesses.TryRequireGuardedRead(source) is not { } read)
        {
            return;
        }

        read.ValidateOwner(this);
        var native = root.BorrowNativePage(rows);
        var addresses = new MySqlGraphHostDomainProtection.SourceAddress[rows.Count];

        for (var row = 0; row < rows.Count; row++)
        {
            addresses[row] = MySqlGraphHostDomainProtection.SourceAddress.FromNative(Frame, _binding, native, row);
        }

        var observed = await (_sourceGuard ?? throw Invariant("The actual source guard is absent."))
            .ObserveSourceBeforeAsync(read, addresses, cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (observed.Count != rows.Count)
            {
                throw Invariant("The captured source page lost its complete current correspondence.");
            }

            for (var index = 0; index < rows.Count; index++)
            {
                if (!observed.Participates(index))
                {
                    throw Invariant("A current source row is absent from the captured ordinary source baseline.");
                }
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        var cleanup = GraphReadCleanup.Capture(observed, null);
        GraphReadCleanup.Throw(
            cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup));
    }

    private async ValueTask<bool> SamePhysicalAsync(
        ProtectedRow first,
        ProtectedRow second,
        CancellationToken cancellationToken
    )
    {
        var correspondence = MySqlGraphPhysicalIdentity.Correspondence(first.Source, second.Source);

        if (correspondence is null)
        {
            return false;
        }

        var table = SourceWitnesses.ModelTable(first.Source.Metadata);
        var parameters = new List<MySqlGraphParameter>();
        var left = new Dictionary<IProperty, object?>();
        var right = new Dictionary<IProperty, object?>();

        // WHY: Ordinary and protected aliases now share the exact same complete native
        // primary-column correspondence. Current physical SQL and locks remain this reader's owner.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            left.Add(pair.First, first.Value(pair.First));
            right.Add(pair.First, second.Value(pair.Second));
        }

        var sql = $$"""
            SELECT 1 FROM {{Address(table)}} WHERE {{Match(table, left, parameters)}} AND
             {{Match(table, right, parameters)}} LOCK IN SHARE MODE
            """;

        var same = false;

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            same = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        Frame.Validate(cancellationToken);

        return same;
    }

    /// <summary>Compares complete protected canonical nodes using actual current native column semantics.</summary>
    internal async ValueTask<bool> SameNodeAsync(
        ProtectedRow first,
        ProtectedRow second,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (!_rows.Contains(first)
            || !_rows.Contains(second))
        {
            throw new InvalidOperationException("A node comparison requires this operation's actual protected rows.");
        }

        var left = SourceWitnesses.ModelTable(first.Source.Metadata);
        var right = SourceWitnesses.ModelTable(second.Source.Metadata);
        var firstKey = first.Source.Key!;
        var secondKey = second.Source.Key!;
        var parameters = new List<MySqlGraphParameter>();
        var predicates = new List<string>(firstKey.Components.Count);

        if (firstKey.Components.Count != secondKey.Components.Count)
        {
            throw Invariant("Protected canonical node tuples have different complete shapes.");
        }

        // WHY: SameNodeAsync appends firstKey.Components entries directly in their existing traversal order.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < firstKey.Components.Count; index++)
        {
            predicates.Add(
                $$"""
                ({{
                    Component(firstKey.Components[index], left, "first")
                }} <=> {{
                    Component(secondKey.Components[index], right, "second")
                }})
                """);
        }

        var firstLocator = left.Metadata.FindPrimaryKey()!.Properties.ToDictionary(
            property => property,
            first.Value);

        var secondLocator = right.Metadata.FindPrimaryKey()!.Properties.ToDictionary(
            property => property,
            second.Value);

        var sql = $$"""
            SELECT {{string.Join(" AND ", predicates)}} FROM {{Address(left)}} AS {{Quote("first")}} CROSS
             JOIN {{Address(right)}} AS {{Quote("second")}} WHERE {{
                 Match(left, firstLocator, parameters, "first")
             }} AND {{
                 Match(right, secondLocator, parameters, "second")
             }} LOCK IN SHARE MODE
            """;

        var same = false;

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("A protected canonical node lost its current native principal.");
            }

            same = reader.DbDataReader.GetBoolean(0);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);

        Frame.Validate(cancellationToken);

        return same;

        string Component(
            GraphKeyComponentDescriptor component,
            MySqlGraphMutationTable table,
            string alias
        )
        {
            if (component.Property is { } property)
            {
                return $$"""{{Quote(alias)}}.{{Column(table, property.Metadata)}}""";
            }

            var mappings = _binding.Context.GetService<IRelationalTypeMappingSource>();
            var mapping = MySqlGraphProjection.NativeMapping(component, mappings);
            var name = "canonical" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(new MySqlGraphParameter(name, mapping, component.Literal!.Value, false));

            return $$"""
                @{{name}}{{
                    (component.NativeValue is { ProviderClrType: var provider, Collation: { } collation }
                        && provider == typeof(string)
                            ? $$""" COLLATE {{Quote(collation)}}"""
                            : string.Empty)
                }}
                """;
        }
    }

    private async ValueTask ResolveOriginalsAsync<TNodeKey, TEdgeKey>(
        TEdgeKey key,
        EdgeKind? requestedKind,
        CancellationToken cancellationToken
    )
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var kind = requestedKind;

        if (!Descriptor.IsMultigraph)
        {
            if (key is not SimpleEdgeKey<TNodeKey> simple)
            {
                throw Invariant("A simple graph requires its complete structural edge identity.");
            }

            simple.EnsureValid();
            kind = simple.Kind;
            _addressFrom = await RequireNodeAsync(simple.First, cancellationToken)
                .ConfigureAwait(false);

            _addressTo = await RequireNodeAsync(simple.Second, cancellationToken)
                .ConfigureAwait(false);
        }

        if (kind is { } actualKind)
        {
            var from = _addressFrom ?? From!;
            var to = _addressTo ?? To!;
            var self = await SameNodeAsync(from, to, cancellationToken)
                .ConfigureAwait(false);

            _arcs = GraphArcSet.Create(Descriptor.Rules, actualKind, self);
            _addressKind = actualKind;
        }

        // WHY: ResolveOriginalsAsync walks Descriptor.Sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < Descriptor.Sources.Count; index++)
        {
            var source = Descriptor.Sources[index];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            Dictionary<IProperty, object?> address;
            Dictionary<IProperty, object?>? reverse = null;

            if (Descriptor.IsMultigraph)
            {
                if (source.Key is not { } identity
                    || !await AcceptLiteralsAsync(identity, key, cancellationToken)
                        .ConfigureAwait(false))
                {
                    continue;
                }

                address = KeyValues(source, identity, key);
            }
            else
            {
                var forward = await CanAddressEndpointAsync(source.SourceKey!, _addressFrom!, cancellationToken)
                        .ConfigureAwait(false)
                    && await CanAddressEndpointAsync(source.TargetKey!, _addressTo!, cancellationToken)
                        .ConfigureAwait(false);

                var backward = _arcs.Count == 2
                    && await CanAddressEndpointAsync(source.SourceKey!, _addressTo!, cancellationToken)
                        .ConfigureAwait(false)
                    && await CanAddressEndpointAsync(source.TargetKey!, _addressFrom!, cancellationToken)
                        .ConfigureAwait(false);

                if (!forward
                    && !backward)
                {
                    continue;
                }

                // WHY: A physical source can represent only one orientation of a cross-family
                // undirected edge. Check both complete families before reading either mapped tuple.
                address = forward
                    ? EdgeAddress(source, _addressFrom!, _addressTo!, kind!.Value)
                    : EdgeAddress(source, _addressTo!, _addressFrom!, kind!.Value);

                if (forward && backward)
                {
                    reverse = EdgeAddress(source, _addressTo!, _addressFrom!, kind.Value);
                }
            }

            MySqlGraphMutationTable? table = null;
            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null;

            if (TryRequireSourceScope(source) is null)
            {
                table = SourceWitnesses.ModelTable(source.Metadata);
                var guardIndex = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        Frame,
                        table,
                        address.Keys.ToArray(),
                        cancellationToken)
                    .ConfigureAwait(false);

                var completed = await DrainAsync(table, address, reverse, guardIndex, cancellationToken)
                    .ConfigureAwait(false);

                nativeAddress = completed.RequireNativePrefix(Frame, table);
            }

            if (_originalAddresses is not null)
            {
                _originalAddresses.Add(
                    source,
                    new OriginalAddress(
                        table
                        ?? throw Invariant("A derived original lost its actual guarded native table."),
                        address,
                        reverse,
                        nativeAddress));
            }

            await RetainOriginalAsync(
                    source,
                    address,
                    cancellationToken,
                    nativeAddress?.Primary(
                        Frame,
                        table
                        ?? throw Invariant("The captured original address has no actual native table.")))
                .ConfigureAwait(false);

            if (reverse is not null)
            {
                await RetainOriginalAsync(
                        source,
                        reverse,
                        cancellationToken,
                        nativeAddress?.Alternative(
                            Frame,
                            table
                            ?? throw Invariant("The captured reverse address has no actual native table.")))
                    .ConfigureAwait(false);
            }
        }

        if (_originals.Count > 1)
        {
            throw Invariant("Different physical sources claim the same complete logical edge identity.");
        }
    }

    /// <summary>Binds creation to the actual held addition key and its qualified endpoint family.</summary>
    internal async ValueTask<CreationAddress?> BindOriginalCreationValuesAsync(
        GraphSourceDescriptor source,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (_additionKey is null
            || From is not { } from
            || To is not { } to
            || source.Kind is not GraphSourceKind.Edge
            || !Descriptor.Sources.Any(candidate => ReferenceEquals(candidate, source)))
        {
            throw new InvalidOperationException("Original creation requires this actual protected addition.");
        }

        await RequireClaimedStructureAsync(null, kind, cancellationToken)
            .ConfigureAwait(false);

        var forward = await CanAddressEndpointAsync(source.SourceKey!, from, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, to, cancellationToken)
                .ConfigureAwait(false);

        var backward = kind is EdgeKind.Undirected
            && await CanAddressEndpointAsync(source.SourceKey!, to, cancellationToken)
                .ConfigureAwait(false)
            && await CanAddressEndpointAsync(source.TargetKey!, from, cancellationToken)
                .ConfigureAwait(false);

        if ((!forward && !backward)
            || (Descriptor.IsMultigraph
                && !await AcceptLiteralsAsync(source.Key!, _additionKey, cancellationToken)
                    .ConfigureAwait(false)))
        {
            return null;
        }

        var reversed = !forward;
        var values = EdgeAddress(
            source,
            reversed
                ? to
                : from,
            reversed
                ? from
                : to,
            kind);

        Dictionary<IProperty, object?> held;

        if (Descriptor.IsMultigraph)
        {
            held = KeyValues(source, source.Key!, _additionKey);

            foreach (var pair in held)
            {
                values[pair.Key] = pair.Value;
            }
        }
        else
        {
            held = new Dictionary<IProperty, object?>(values);
        }

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            var value = source.Metadata.GetDiscriminatorValue()
                ?? throw Unsupported("The selected TPH source has no retained actual discriminator value.");

            if (values.TryGetValue(discriminator, out var supplied))
            {
                var creation = source.CreationProperties.SingleOrDefault(item =>
                    ReferenceEquals(item.Property.Metadata, discriminator));

                if (creation?.Property.NativeFacts is not { Count: 1 } facts)
                {
                    throw Unsupported("The selected discriminator has no qualified native creation-column facts.");
                }

                if (!await MySqlGraphNativeLiteralEquality
                    .MatchMappedAsync(
                        Frame,
                        discriminator.GetRelationalTypeMapping(),
                        facts[0].Collation,
                        supplied,
                        value,
                        cancellationToken)
                    .ConfigureAwait(false))
                {
                    return null;
                }
            }

            // WHY: The selected EF leaf already owns this structural constant, including in a
            // generated/runtime model. Do not invoke a Host constructor or invent its default.
            values[discriminator] = value;
        }

        _originalAddresses ??= [];

        if (!_originalAddresses.TryGetValue(source, out var address))
        {
            // WHY: The no-adjacency route already holds its complete unfiltered physical
            // scope. Retain its exact logical address only when an actual creation consumes it.
            if (TryRequireSourceScope(source) is null)
            {
                throw Invariant("The addition source has no actual held physical or logical barrier.");
            }

            var table = SourceWitnesses.ModelTable(source.Metadata);

            var reverse = !Descriptor.IsMultigraph && forward && backward
                ? EdgeAddress(
                    source,
                    reversed
                        ? from
                        : to,
                    reversed
                        ? to
                        : from,
                    kind)
                : null;

            address = new OriginalAddress(table, held, reverse, null);
            _originalAddresses.Add(source, address);
        }

        return new CreationAddress(this, source, address, values, reversed, kind);
    }

    /// <summary>
    /// Reads the inserted row through its same held address and verifies actual structure and participation.
    /// </summary>
    internal async ValueTask<ProtectedRow> ReadInsertedOriginalAsync(
        GraphSourceDescriptor source,
        CreationAddress creation,
        CancellationToken cancellationToken
    )
    {
        Validate();
        creation.Require(this, source);
        var row = await CaptureReadbackAsync(
                source,
                creation.Address.Forward,
                cancellationToken,
                creation.Address.Native?.Primary(Frame, creation.Address.Table))
            .ConfigureAwait(false);

        if (row is null
            && creation.Address.Reverse is { } reverse)
        {
            row = await CaptureReadbackAsync(
                    source,
                    reverse,
                    cancellationToken,
                    creation.Address.Native?.Alternative(Frame, creation.Address.Table))
                .ConfigureAwait(false);
        }

        if (row is null)
        {
            throw Invariant("The inserted original does not participate at its exact held native address.");
        }

        await RequireOriginalAddressAsync(source, row.Root, row.Values, cancellationToken)
            .ConfigureAwait(false);

        await RequireClaimedStructureAsync(row, creation.Kind, cancellationToken)
            .ConfigureAwait(false);

        return row;
    }

    /// <summary>
    /// Checks a creation or existing original claim through the same qualified native node authority.
    /// </summary>
    internal async ValueTask RequireClaimedStructureAsync(
        ProtectedRow? existing,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        Validate();
        var from = From ?? throw Invariant("The addition has no protected claimed source.");
        var to = To ?? throw Invariant("The addition has no protected claimed target.");
        _ = GraphArcSet.Create(
            Descriptor.Rules,
            kind,
            await SameNodeAsync(from, to, cancellationToken)
                .ConfigureAwait(false));

        if (existing is null)
        {
            if (!Descriptor.IsMultigraph
                && (_addressKind != kind
                    || AddressFrom is not { } addressFrom
                    || AddressTo is not { } addressTo
                    || !await SameStructureAsync(from, to, addressFrom, addressTo, kind, cancellationToken)
                        .ConfigureAwait(false)))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.IdentityConflict,
                    "The claimed structure differs from the complete addressed simple-edge identity.");
            }

            return;
        }

        if (!_rows.Contains(existing))
        {
            throw new InvalidOperationException("The claimed original is not this protection's actual captured row.");
        }

        var endpoints = await ReadOriginalEndpointsAsync(
                existing.Source,
                existing.Root,
                existing.Values,
                cancellationToken)
            .ConfigureAwait(false);

        Exception? failure = null;

        try
        {
            if (endpoints.Kind != kind
                || !await SameStructureAsync(from, to, endpoints.From, endpoints.To, kind, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw new GraphMutationRejectedException(
                    GraphMutationRejectionReason.IdentityConflict,
                    "The existing original differs from the explicitly claimed structure.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = endpoints.Release(failure);
        GraphReadCleanup.Throw(failure);
    }

    private async ValueTask<bool> SameStructureAsync(
        ProtectedRow from,
        ProtectedRow to,
        ProtectedRow actualFrom,
        ProtectedRow actualTo,
        EdgeKind kind,
        CancellationToken cancellationToken
    )
    {
        if (await SameNodeAsync(from, actualFrom, cancellationToken)
                .ConfigureAwait(false)
            && await SameNodeAsync(to, actualTo, cancellationToken)
                .ConfigureAwait(false))
        {
            return true;
        }

        return kind is EdgeKind.Undirected
            && await SameNodeAsync(from, actualTo, cancellationToken)
                .ConfigureAwait(false)
            && await SameNodeAsync(to, actualFrom, cancellationToken)
                .ConfigureAwait(false);
    }

    /// <summary>
    /// Checks actual post-DML physical readback against this operation's complete held logical address.
    /// </summary>
    internal async ValueTask RequireOriginalAddressAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        Validate();
        root.ValidateOwner(Frame, source, GraphKey, this);

        var address = _hostOriginalAddresses?.GetValueOrDefault(row)
            ?? _originalAddresses?.GetValueOrDefault(source);

        if (address is null)
        {
            throw Invariant("The actual original source has no logical address held by this operation.");
        }

        var parameters = new List<MySqlGraphParameter>();
        var held = address.Table.Match(address.Forward, parameters);

        if (address.Reverse is not null)
        {
            held = $$"""({{held}}) OR ({{address.Table.Match(address.Reverse, parameters)}})""";
        }

        var locator = source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("Original correlation requires its actual complete physical primary key.");

        var actual = new Dictionary<IProperty, object?>(locator.Count);

        // WHY: RequireOriginalAddressAsync appends locator entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < locator.Count; index++)
        {
            actual.Add(locator[index], root.Value(row, locator[index]));
        }

        var sql = $$"""
            SELECT 1 FROM {{address.Table.Address}} WHERE ({{held}}) AND
             ({{address.Table.Match(actual, parameters)}}) LOCK IN SHARE MODE
            """;

        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw Invariant("The actual post-DML original does not match this operation's held native identity.");
            }

            Frame.Execution.AcquireTransition();
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        Validate();
    }

    /// <summary>
    /// Resolves an actual stored original's principal rows for one bounded derived insertion.
    /// </summary>
    internal ValueTask<OriginalEndpoints> ReadOriginalEndpointsAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => ReadOriginalEndpointsCoreAsync(source, root, row, null, cancellationToken);

    /// <summary>Borrows one genuine current page for its native original and endpoint structure.</summary>
    internal ValueTask<OriginalEndpoints> ReadOriginalEndpointsAsync(
        CurrentPage page,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        page.RequireRow(page.Owner, row);

        return ReadOriginalEndpointsCoreAsync(page.Source, page.Root, row, page, cancellationToken);
    }

    private async ValueTask<OriginalEndpoints> ReadOriginalEndpointsCoreAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CurrentPage? page,
        CancellationToken cancellationToken
    )
    {
        Validate();
        root.ValidateOwner(Frame, source, GraphKey, this);

        if (source.Kind is not GraphSourceKind.Edge
            || !Descriptor.Sources.Any(candidate => ReferenceEquals(candidate, source)))
        {
            throw new InvalidOperationException("Stored endpoints require this frame's actual original source.");
        }

        var start = _rows.Count;

        try
        {
            var from = await ReadOriginalEndpointAsync(source.SourceKey!, root, row, cancellationToken)
                .ConfigureAwait(false);

            var to = await ReadOriginalEndpointAsync(source.TargetKey!, root, row, cancellationToken)
                .ConfigureAwait(false);

            var shape = await ReadStoredOriginalArcsCoreAsync(source, root, row, page, cancellationToken)
                .ConfigureAwait(false);

            Validate();

            return new OriginalEndpoints(
                this,
                _rows
                    .Skip(start)
                    .ToArray(),
                from,
                to,
                shape.Kind,
                shape.Arcs);
        }
        catch (Exception primary)
        {
            // WHY: A second endpoint or final native comparison can fail after the first snapshot
            // was acquired. Release only this producer's captures, preserving the originating failure.
            var owned = _rows
                .Skip(start)
                .ToArray();

            ReleaseEndpointRows(owned, primary);

            throw;
        }
    }

    /// <summary>
    /// Derives orientations from captured original values without requiring participating endpoint nodes.
    /// </summary>
    internal ValueTask<(EdgeKind Kind, GraphArcSet Arcs)> ReadStoredOriginalArcsAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    ) => ReadStoredOriginalArcsCoreAsync(source, root, row, null, cancellationToken);

    private async ValueTask<(EdgeKind Kind, GraphArcSet Arcs)> ReadStoredOriginalArcsCoreAsync(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CurrentPage? page,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        MySqlGraphNativeReadDependency.RowInputs? inputs = null;
        MySqlGraphMutationScope.NativeObservation? processing = null;
        Exception? failure = null;
        var reserved = false;
        var self = false;
        var actualKind = default(EdgeKind);

        try
        {
            if (page is not null)
            {
                processing = Frame.BeginNativeScalarObservation(cancellationToken);
                inputs = page.NativeInputs(row);
            }

            var parameters = new List<MySqlGraphParameter>();
            var stored = page is null
                ? BindStoredOriginalSql(source, root, row, parameters)
                : BindStoredOriginalSql(
                    page,
                    row,
                    parameters,
                    processing
                    ?? throw Invariant("The native original read lost its actual scalar loan."));

            var structure = BindStoredStructure(source, root, row, stored, parameters);
            var sql = $$"""
                SELECT {{structure.Self}}, {{structure.Directed}}, {{structure.Undirected}}
                 FROM {{string.Join(" CROSS JOIN ", stored.Tables)}} WHERE
                 {{string.Join(" AND ", stored.Predicates)}} LOCK IN SHARE MODE
                """;

            Frame.Execution.Retain(1);
            reserved = true;
            RequireNative(cancellationToken);
            reader = await MySqlGraphCommand
                .ReadAsync(
                    Frame.Lease,
                    Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            RequireNative(cancellationToken);
            var found = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            RequireNative(cancellationToken);

            if (!found)
            {
                throw Invariant("The protected original lost an actual physical endpoint witness.");
            }

            Frame.Execution.AcquireTransition();
            self = reader.DbDataReader.GetBoolean(0);
            var isDirected = reader.DbDataReader.GetBoolean(1);
            var isUndirected = reader.DbDataReader.GetBoolean(2);

            if (isDirected == isUndirected)
            {
                throw Invariant("The captured original has no unique declared native structural kind.");
            }

            actualKind = isDirected
                ? EdgeKind.Directed
                : EdgeKind.Undirected;

            var duplicate = await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false);

            RequireNative(cancellationToken);

            if (duplicate)
            {
                Frame.Execution.AcquireTransition();

                throw Invariant("The captured original endpoint tuple resolves to multiple physical principals.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(_boundary, reader, failure)
            .ConfigureAwait(false);

        try
        {
            RequireNative(CancellationToken.None);
        }
        catch (Exception secondary)
        {
            failure = MySqlGraphMutationCleanup.Append(_boundary, failure, secondary);
        }

        if (processing is { } observation)
        {
            try
            {
                observation.Dispose();
            }
            catch (Exception secondary)
            {
                failure = MySqlGraphMutationCleanup.Append(_boundary, failure, secondary);
            }
        }

        if (reserved)
        {
            failure = MySqlGraphMutationCleanup.Release(_boundary, Frame.Execution, 1, failure);
        }

        GraphReadCleanup.Throw(failure);
        Validate();

        return (actualKind, GraphArcSet.Create(Descriptor.Rules, actualKind, self));

        void RequireNative(
            CancellationToken operationCancellationToken
        )
        {
            if (inputs is not null)
            {
                var scalarObservation = processing
                    ?? throw Invariant("The native original read lost its actual scalar loan.");

                scalarObservation.RequireScalarCurrent(Frame, operationCancellationToken);
                inputs.RequireCurrent(Frame, Descriptor);
            }
        }
    }

    /// <summary>Shares captured native kind and self predicates without reinterpreting mapped role constants.</summary>
    internal (string Self, string Directed, string Undirected) BindStoredStructure(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        StoredOriginalSql stored,
        List<MySqlGraphParameter> parameters
    )
    {
        var equality = new string[stored.From.Count];

        for (var index = 0; index < equality.Length; index++)
        {
            equality[index] = $$"""({{stored.From[index]}} <=> {{stored.To[index]}})""";
        }

        var table = stored.OriginalTable;
        var directed = Descriptor.Kind is GraphKind.Undirected
            ? "0"
            : "1";

        var undirected = Descriptor.Kind is GraphKind.Undirected
            ? "1"
            : "0";

        if (source.EdgeKind is { } kindProperty)
        {
            var mapping = kindProperty.Metadata.GetRelationalTypeMapping();
            var captured = "kind" + parameters.Count.ToString(CultureInfo.InvariantCulture);
            parameters.Add(new MySqlGraphParameter(captured, mapping, root.Value(row, kindProperty.Metadata), false));

            // WHY: CASE inherits the actual column's native comparison type and collation while
            // comparing the captured BEFORE value. Reading the current payload instead would lose
            // the old structural kind during an explicitly coordinated Host participation change.
            var native = $$"""
                (CASE WHEN 0 THEN {{
                    table.Column(kindProperty.Metadata, "original")
                }} ELSE @{{captured}} END)
                """;

            directed = Kind(EdgeKind.Directed);
            undirected = Kind(EdgeKind.Undirected);

            string Kind(
                EdgeKind kind
            )
            {
                var constant = MySqlGraphOriginalIdentity.KindConstant(source, kind);

                var name = "kind" + parameters.Count.ToString(CultureInfo.InvariantCulture);
                parameters.Add(new MySqlGraphParameter(name, mapping, constant.Value, false));

                return $$"""({{native}} <=> @{{name}})""";
            }
        }

        return ($$"""({{string.Join(" AND ", equality)}})""", directed, undirected);
    }

    /// <summary>Binds captured original values and native principal joins for both orientation consumers.</summary>
    internal StoredOriginalSql BindStoredOriginalSql(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        List<MySqlGraphParameter> parameters
    ) => BindStoredOriginalSqlCore(source, root, row, parameters, null);

    /// <summary>Binds the complete native PK of one actual page row under its caller's scalar loan.</summary>
    internal StoredOriginalSql BindStoredOriginalSql(
        CurrentPage page,
        object?[] row,
        List<MySqlGraphParameter> parameters,
        MySqlGraphMutationScope.NativeObservation observation
    )
    {
        observation.RequireScalarCurrent(Frame, Frame.Execution.CancellationToken);
        var inputs = page.NativeInputs(row);
        inputs.RequireCurrent(Frame, Descriptor);

        return BindStoredOriginalSqlCore(page.Source, page.Root, row, parameters, inputs);
    }

    private StoredOriginalSql BindStoredOriginalSqlCore(
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        List<MySqlGraphParameter> parameters,
        MySqlGraphNativeReadDependency.RowInputs? inputs
    )
    {
        Validate();
        root.ValidateOwner(Frame, source, GraphKey, this);

        if (source.Kind is not GraphSourceKind.Edge
            || !Descriptor.Sources.Any(candidate => ReferenceEquals(candidate, source)))
        {
            throw new InvalidOperationException("Stored SQL requires this frame's actual original source.");
        }

        var table = SourceWitnesses.ModelTable(source.Metadata);
        var fromTables = new List<string> { $$"""{{table.Address}} AS {{Quote("original")}}""" };
        var locator = source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Invariant("A stored original requires its complete physical locator.");

        var predicates = new List<string>();

        if (inputs is null)
        {
            var values = locator.ToDictionary(property => property, property => root.Value(row, property));
            predicates.Add(table.Match(values, parameters, "original"));
        }
        else
        {
            inputs.RequireCurrent(Frame, Descriptor);

            if (inputs.Count != locator.Count)
            {
                throw Invariant("The genuine original row lost its complete native primary key.");
            }

            var uses = locator
                .Select((property, index) => (index, property))
                .ToArray();

            predicates.Add(MySqlGraphSourceQuery.NativeInputPredicate(table, "original", inputs, uses, parameters));
        }

        var from = Parts(source.SourceKey!, "from");
        var to = Parts(source.TargetKey!, "to");

        return new StoredOriginalSql(
            this,
            table,
            parameters,
            fromTables,
            predicates,
            from,
            to);

        List<string> Parts(
            GraphKeyDescriptor endpoint,
            string alias
        )
        {
            var result = new List<string>(endpoint.Components.Count);

            if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                var principal = Descriptor.Sources.Single(candidate => candidate.Path == endpoint.PrincipalSourcePath);
                var principalTable = SourceWitnesses.ModelTable(principal.Metadata);

                fromTables.Add($$"""{{principalTable.Address}} AS {{Quote(alias)}}""");
                if (inputs is null)
                {
                    var address = new Dictionary<IProperty, object?>(endpoint.PrincipalKey.Count);

                    for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
                    {
                        address.Add(
                            endpoint.PrincipalKey[index].Metadata,
                            root.Value(row, endpoint.DependentForeignKey[index].Metadata));
                    }

                    predicates.Add(principalTable.Match(address, parameters, alias));
                }
                else
                {
                    // WHY: BindStoredOriginalSqlCore appends endpoint.PrincipalKey entries directly in their existing
                    // traversal order.
                    // ReSharper disable once LoopCanBeConvertedToQuery
                    for (var index = 0; index < endpoint.PrincipalKey.Count; index++)
                    {
                        predicates.Add(
                            $$"""
                            ({{
                                principalTable.Column(endpoint.PrincipalKey[index].Metadata, alias)
                            }} <=> {{
                                table.Column(endpoint.DependentForeignKey[index].Metadata, "original")
                            }})
                            """);
                    }
                }

                // WHY: BindStoredOriginalSqlCore appends endpoint.Components entries directly in their existing
                // traversal order.
                // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                for (var index = 0; index < endpoint.Components.Count; index++)
                {
                    var component = endpoint.Components[index];
                    result.Add(
                        component.Property is { } property
                            ? principalTable.Column(property.Metadata, alias)
                            : StoredParameter(component, component.Literal!.Value, parameters));
                }
            }
            else if (endpoint.BindingKind is GraphEndpointBindingKind.Direct)
            {
                if (inputs is null)
                {
                    var components = root.Components(endpoint, row);

                    for (var index = 0; index < endpoint.Components.Count; index++)
                    {
                        var component = endpoint.Components[index];
                        var nativeColumn = component.Property is { } property
                            ? table.Column(property.Metadata, "original")
                            : null;

                        result.Add(StoredParameter(component, components[index], parameters, nativeColumn));
                    }
                }
                else
                {
                    // WHY: BindStoredOriginalSqlCore appends endpoint.Components entries directly in their existing
                    // traversal order.
                    // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
                    for (var index = 0; index < endpoint.Components.Count; index++)
                    {
                        var component = endpoint.Components[index];
                        result.Add(
                            component.Property is { } property
                                ? table.Column(property.Metadata, "original")
                                : StoredParameter(component, component.Literal!.Value, parameters));
                    }
                }
            }
            else
            {
                throw Invariant("A captured original endpoint has an unknown native binding kind.");
            }

            return result;
        }
    }

    /// <summary>Renders a captured or literal canonical value with its existing native mapping and collation.</summary>
    private string StoredParameter(
        GraphKeyComponentDescriptor component,
        object? value,
        List<MySqlGraphParameter> parameters,
        string? nativeColumn = null
    )
    {
        var mapping = MySqlGraphProjection.NativeMapping(
            component,
            _binding.Context.GetService<IRelationalTypeMappingSource>());

        var name = "endpoint" + parameters.Count.ToString(CultureInfo.InvariantCulture);
        parameters.Add(new MySqlGraphParameter(name, mapping, value, false));

        if (nativeColumn is not null)
        {
            // WHY: Captured BEFORE values retain the actual column's comparison domain. Plain
            // parameters instead inherit the connection collation, which can disagree on PAD
            // aliases and turn one native self edge into two orientations. The column supplies
            // type/collation only; its current payload must not replace the captured value.
            return $$"""(CASE WHEN 0 THEN {{nativeColumn}} ELSE @{{name}} END)""";
        }

        return $$"""
            @{{name}}{{
                (component.NativeValue is { ProviderClrType: var provider, Collation: { } collation }
                    && provider == typeof(string)
                        ? $$""" COLLATE {{Quote(collation)}}"""
                        : string.Empty)
            }}
            """;
    }

    /// <summary>Captures actual current principal witnesses through the endpoint's declared native binding.</summary>
    private async ValueTask<ProtectedRow> ReadOriginalEndpointAsync(
        GraphKeyDescriptor endpoint,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        CancellationToken cancellationToken
    )
    {
        var parts = endpoint.BindingKind is GraphEndpointBindingKind.Direct
            ? root.Components(endpoint, row)
            : null;

        ProtectedRow? found = null;

        // WHY: Visit the immutable source declarations in their captured order without retaining
        // another candidate collection or inventing CLR ordering for native key values.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < Descriptor.Sources.Count; sourceIndex++)
        {
            var source = Descriptor.Sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || source.Key is not { } identity
                || identity.CanonicalType != endpoint.CanonicalType
                || (endpoint.PrincipalSourcePath is { } path && source.Path != path))
            {
                continue;
            }

            var values = ScopeValues(source);

            if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
            {
                if (source.Metadata.Name != endpoint.PrincipalEntityName
                    || endpoint.PrincipalSourcePath is null)
                {
                    continue;
                }

                for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
                {
                    values[endpoint.PrincipalKey[index].Metadata] =
                        root.Value(row, endpoint.DependentForeignKey[index].Metadata);
                }
            }
            else if (parts is not null)
            {
                if (!await MatchLiteralPartsAsync(identity, parts, cancellationToken)
                    .ConfigureAwait(false))
                {
                    continue;
                }

                for (var index = 0; index < identity.Components.Count; index++)
                {
                    if (identity.Components[index].Property is { } property)
                    {
                        values[property.Metadata] = parts[index];
                    }
                }
            }
            else
            {
                throw Invariant("The stored original endpoint has an unknown native binding kind.");
            }

            MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null;

            if (TryRequireSourceScope(source) is null)
            {
                // WHY: Only the completed unfiltered physical barrier covers every declared source
                // and alias already. Reuse that same authority as RequireNodeAsync; current Capture
                // below still checks this endpoint's actual participation and complete native address.
                var table = SourceWitnesses.ModelTable(source.Metadata);

                var guard = await MySqlGraphNativeIndexQualification
                    .QualifyIndexAsync(
                        Frame,
                        table,
                        values.Keys.ToArray(),
                        cancellationToken)
                    .ConfigureAwait(false);

                var completed = await DrainAsync(
                        table,
                        values,
                        null,
                        guard,
                        cancellationToken,
                        MySqlGraphWriterLock.Share)
                    .ConfigureAwait(false);

                nativeAddress = completed
                    .RequireNativePrefix(Frame, table)
                    .Primary(Frame, table);
            }

            var principal = await CaptureReadbackAsync(source, values, cancellationToken, nativeAddress)
                .ConfigureAwait(false);

            if (principal is null
                || !await CanAddressEndpointAsync(endpoint, principal, cancellationToken)
                    .ConfigureAwait(false))
            {
                continue;
            }

            if (found is not null
                && !await SamePhysicalAsync(found, principal, cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invariant("A stored canonical endpoint resolves to different participating native principals.");
            }

            found ??= principal;
        }

        return found
            ?? throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A stored original endpoint is absent from its actual current graph population.");
    }

    /// <summary>Releases one temporary producer's snapshots, retaining ordered cleanup failures.</summary>
    private Exception? ReleaseEndpointRows(
        ProtectedRow[] rows,
        Exception? failure
    )
    {
        foreach (var row in rows)
        {
            _rows.Remove(row);

            try
            {
                row.Dispose();
            }
            catch (Exception cleanup)
            {
                failure = MySqlGraphMutationCleanup.Append(_boundary, failure, cleanup);
            }
        }

        return failure;
    }

    /// <summary>
    /// Checks a declared endpoint's full literal/principal family before reading FK values or selecting a source.
    /// </summary>
    internal async ValueTask<bool> CanAddressEndpointAsync(
        GraphKeyDescriptor endpoint,
        ProtectedRow principal,
        CancellationToken cancellationToken
    )
    {
        Validate();

        if (!_rows.Contains(principal)
            || !Descriptor.Sources.Any(source => ReferenceEquals(source.SourceKey, endpoint)
                || ReferenceEquals(source.TargetKey, endpoint)))
        {
            throw new InvalidOperationException(
                "Endpoint admission requires this frame's declared key and protected node.");
        }

        if (endpoint.PrincipalSourcePath is not null
            || endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            var declared = Descriptor.Sources.SingleOrDefault(source => source.Path == endpoint.PrincipalSourcePath);
            var metadata = _binding.Context.Model.FindEntityType(endpoint.PrincipalEntityName!);

            if (declared is null
                || metadata is null
                || !ReferenceEquals(declared.Metadata, metadata))
            {
                throw Invariant("A joined endpoint lost its actual selected principal population.");
            }

            // WHY: Identical CLR property names, GUIDs or column layouts do not identify a
            // different principal root. The compiler binds one actual population and its key family.
            if (!ReferenceEquals(declared, principal.Source)
                || !ReferenceEquals(metadata, principal.Source.Metadata))
            {
                return false;
            }
        }
        else if (endpoint.BindingKind is not GraphEndpointBindingKind.Direct)
        {
            throw Invariant("A declared endpoint has an unknown native binding kind.");
        }

        var identity = principal.Source.Key
            ?? throw Invariant("The protected principal has no complete canonical node key.");

        if (endpoint.CanonicalType != identity.CanonicalType
            || endpoint.CanonicalPaths.Count != identity.CanonicalPaths.Count
            || endpoint
                .CanonicalPaths
                .Where((path, index) =>
                    !path.SequenceEqual(identity.CanonicalPaths[index]))
                .Any())
        {
            throw Invariant("An endpoint differs from its protected principal's complete canonical coordinate shape.");
        }

        var components = principal.Root.Components(identity, principal.Values);

        return await MatchLiteralPartsAsync(endpoint, components, cancellationToken)
            .ConfigureAwait(false);
    }

    private async ValueTask RetainOriginalAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> address,
        CancellationToken cancellationToken,
        MySqlGraphNativeProtectionRead.Prefix? nativeAddress = null
    )
    {
        var row = await CaptureAsync(source, address, cancellationToken, nativeAddress)
            .ConfigureAwait(false);

        if (row is null)
        {
            return;
        }

        // WHY: RetainOriginalAsync walks _originals in stored order, completing each native operation before
        // advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _originals.Count; index++)
        {
            if (await SamePhysicalAsync(_originals[index], row, cancellationToken)
                .ConfigureAwait(false))
            {
                return;
            }
        }

        _originals.Add(row);
    }

    private Dictionary<IProperty, object?> EdgeAddress(
        GraphSourceDescriptor source,
        ProtectedRow from,
        ProtectedRow to,
        EdgeKind kind
    )
    {
        var values = ScopeValues(source);
        AddEndpointValues(values, source.SourceKey!, from);
        AddEndpointValues(values, source.TargetKey!, to);

        if (source.EdgeKind is { } discriminator)
        {
            var mapped = MySqlGraphOriginalIdentity.KindConstant(source, kind);

            values[discriminator.Metadata] = mapped.Value;
        }

        return values;
    }

    private static void AddEndpointValues(
        Dictionary<IProperty, object?> values,
        GraphKeyDescriptor endpoint,
        ProtectedRow principal
    )
    {
        if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin)
        {
            for (var index = 0; index < endpoint.DependentForeignKey.Count; index++)
            {
                values[endpoint.DependentForeignKey[index].Metadata] =
                    principal.Value(endpoint.PrincipalKey[index].Metadata);
            }
        }
        else
        {
            var parts = principal.Root.Components(principal.Source.Key!, principal.Values);

            for (var index = 0; index < endpoint.Components.Count; index++)
            {
                if (endpoint.Components[index].Property is { } property)
                {
                    values[property.Metadata] = parts[index];
                }
            }
        }
    }

    private async ValueTask LockLogicalAsync<TEdgeKey>(
        TEdgeKey key,
        CancellationToken cancellationToken
    )
        where TEdgeKey : notnull
    {
        if (Descriptor.Adjacency is not { } adjacency)
        {
            return;
        }

        var table = _tables[Descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiOwner
            : GraphAdjacencyTableRole.SimpleArc];

        // WHY: LockLogicalAsync walks GenerationState.Generations in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < GenerationState.Generations.Count; index++)
        {
            var generation = GenerationState.Generations[index];

            if (GenerationState.IsPartialOnlineGeneration(generation))
            {
                // WHY: The complete active guard protects the logical address. A partial target
                // may not yet contain either compact endpoint and cannot supply a before proof.
                continue;
            }

            var values = ScopeValues(table);
            values.Add(table.Property("Generation"), generation);
            Dictionary<IProperty, object?>? reverse = null;

            if (Descriptor.IsMultigraph)
            {
                var identity = Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
                    .Key!;

                var parts = MySqlGraphProjection.Split(identity, key);

                for (var component = 0; component < parts.Length; component++)
                {
                    values.Add(
                        table.Property("L" + component.ToString(CultureInfo.InvariantCulture)),
                        parts[component]);
                }
            }
            else
            {
                values.Add(table.Property("Kind"), (byte)_addressKind!.Value);
                var from = _addressFrom!;
                var to = _addressTo!;

                if (adjacency.Tables.Any(role => role.Role is GraphAdjacencyTableRole.CompactNode))
                {
                    values.Add(
                        table.Property("FromNode"),
                        await FindCompactNodeAsync(
                                from,
                                generation,
                                cancellationToken)
                            .ConfigureAwait(false));

                    values.Add(
                        table.Property("ToNode"),
                        await FindCompactNodeAsync(
                                to,
                                generation,
                                cancellationToken)
                            .ConfigureAwait(false));

                    if (_arcs.Count == 2)
                    {
                        reverse = new Dictionary<IProperty, object?>(values)
                        {
                            [table.Property("FromNode")] = values[table.Property("ToNode")],
                            [table.Property("ToNode")] = values[table.Property("FromNode")],
                        };
                    }
                }
                else
                {
                    if (_arcs.Count == 2)
                    {
                        reverse = new Dictionary<IProperty, object?>(values);
                    }

                    // WHY: A reused narrow Host anchor can have a different CLR type from the
                    // canonical node key. Logical locking and actual insertion share one native
                    // endpoint decoder, including its independent canonical equality coordinates.
                    MySqlGraphAdjacencyStore.AddEndpointValues(values, this, from, GraphAdjacencyEndpointSide.From);
                    MySqlGraphAdjacencyStore.AddEndpointValues(values, this, to, GraphAdjacencyEndpointSide.To);

                    if (reverse is not null)
                    {
                        MySqlGraphAdjacencyStore.AddEndpointValues(reverse, this, to, GraphAdjacencyEndpointSide.From);
                        MySqlGraphAdjacencyStore.AddEndpointValues(reverse, this, from, GraphAdjacencyEndpointSide.To);
                    }
                }
            }

            var guardIndex = await MySqlGraphNativeIndexQualification
                .QualifyIndexAsync(
                    Frame,
                    table,
                    values.Keys.ToArray(),
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: Both undirected addresses enter one native primary-index range query. No CLR
            // string/Guid ordering, componentwise Min/Max or ORDER BY-only locking claim is used.
            await DrainAsync(table, values, reverse, guardIndex, cancellationToken)
                .ConfigureAwait(false);
        }
    }

    private ValueTask<ulong> FindCompactNodeAsync(
        ProtectedRow node,
        ulong generation,
        CancellationToken cancellationToken
    ) => MySqlGraphCompactReferences.GetNodeAsync(
        this,
        generation,
        node.Source,
        node.Root,
        node.Values,
        cancellationToken);

    private async ValueTask<NativeRow?> ReadSingleAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        bool update,
        CancellationToken cancellationToken
    )
    {
        Frame.Execution.Retain(1);
        MySqlGraphNativeProtectionRead? protectionRead = null;
        RelationalDataReader? reader = null;
        NativeRow? result = null;
        Exception? failure = null;

        try
        {
            protectionRead = await MySqlGraphNativeProtectionRead
                .OpenAsync(
                    Frame,
                    table,
                    table.Properties,
                    values,
                    null,
                    update
                        ? MySqlGraphWriterLock.Update
                        : MySqlGraphWriterLock.Share,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = protectionRead.Reader;

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                Frame.Execution.AcquireTransition();
                var row = new object?[table.Properties.Length];

                for (var index = 0; index < row.Length; index++)
                {
                    row[index] = MySqlGraphValueReader.Read(
                        reader.DbDataReader,
                        index,
                        table
                            .Properties[index]
                            .GetRelationalTypeMapping());
                }

                if (await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invariant("A complete native principal address returned multiple physical rows.");
                }

                result = new NativeRow(table, row, Frame.Execution);
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(Frame.Boundary, protectionRead, failure)
            .ConfigureAwait(false);

        if (failure is null)
        {
            try
            {
                await (protectionRead ?? throw Invariant("The native header protection reader is absent."))
                    .CompleteAsync(cancellationToken)
                    .ConfigureAwait(false);

                Frame.Validate(cancellationToken);
            }
            catch (Exception validation)
            {
                failure = validation;
            }
        }

        if (failure is not null
            || result is null)
        {
            if (result is not null)
            {
                var cleanup = GraphReadCleanup.Capture(result, null);

                if (cleanup is not null)
                {
                    failure = MySqlGraphMutationCleanup.Append(Frame.Boundary, failure, cleanup);
                }
            }
            else
            {
                failure = MySqlGraphMutationCleanup.Release(Frame.Boundary, Frame.Execution, 1, failure);
            }

            GraphReadCleanup.Throw(failure);

            return null;
        }

        return result;
    }

    private ValueTask<int> InsertAsync(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    ) => table.InsertAsync(this, values, cancellationToken);

    private static string Assign(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters
    ) => table.Assign(values, parameters);

    private static string Match(
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> values,
        List<MySqlGraphParameter> parameters,
        string? alias = null
    ) => table.Match(values, parameters, alias);

    private static string Address(
        MySqlGraphMutationTable table
    ) => table.Address;

    private string Quote(
        string value
    ) => _binding
        .Context
        .GetService<ISqlGenerationHelper>()
        .DelimitIdentifier(value);

    private static string Column(
        MySqlGraphMutationTable table,
        IProperty property
    ) => table.Column(property);

    private static GraphMutationRejectedException Invariant(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    /// <summary>Borrows only a genuine Host impact range, separately from complete point identities.</summary>
    internal sealed class HostRangeRead
    {
        internal HostRangeRead(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            IReadOnlyDictionary<IProperty, object?> address,
            MySqlGraphNativeProtectionRead.Prefix? native,
            MySqlGraphNativeProofGuard.SourceRead? read
        )
        {
            if (owner._acquisitionKind is not AcquisitionKind.Host)
            {
                throw Invariant("A Host impact range requires its actual transition owner.");
            }

            Owner = owner;
            Source = source;
            Properties = address.Keys.ToArray();
            Values = address.Values.ToArray();
            NativeAddress = native;
            Read = read;
        }

        internal MySqlGraphWriteProtection Owner { get; }
        internal GraphSourceDescriptor Source { get; }
        internal IReadOnlyList<IProperty> Properties { get; }
        internal IReadOnlyList<object?> Values { get; }
        internal MySqlGraphNativeProofGuard.SourceRead? Read { get; }
        internal MySqlGraphNativeProtectionRead.Prefix? NativeAddress { get; }

        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Owner.ValidateSourceOperand(frame);

            if (!ReferenceEquals(Owner._hostRange, this)
                || !ReferenceEquals(Source, source)
                || (NativeAddress is null
                    && Read is null
                    && Owner.Descriptor.FixedInstanceKey is null))
            {
                throw Invariant("A Host impact range lost its actual native range or fixed-instance closure.");
            }

            if (NativeAddress is not null)
            {
                var table = Owner.SourceWitnesses.ModelTable(source.Metadata);
                NativeAddress.RequireCurrent(frame, table);
            }

            Read?.ValidateOwner(Owner);
        }
    }

    private sealed record ProofStorage(
        GraphPrivateProofSchema.Binding Binding,
        MySqlGraphPhysicalSource.Range Range,
        MySqlGraphNativeColumnFacts.ProtectedColumns Columns
    );

    /// <summary>Owns the exact declared Host-principal purpose under already acquired native source barriers.</summary>
    internal sealed class CanonicalPrincipalRead
    {
        private readonly long _effectVersion;
        private readonly MySqlGraphNativeLocator _locator;
        private readonly MySqlGraphNativeProtectionRead.Prefix _scope;
        private readonly MySqlGraphMutationTable _table;

        private CanonicalPrincipalRead(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            GraphSourceDescriptor principal,
            MySqlGraphMutationTable table,
            MySqlGraphNativeLocator locator,
            MySqlGraphNativeProtectionRead.Prefix scope,
            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? proof
        )
        {
            Owner = owner;
            Dependent = dependent;
            Endpoint = endpoint;
            Source = principal;
            Proof = proof;
            _table = table;
            _locator = locator;
            _scope = scope;
            _effectVersion = owner._maintenanceEffectVersion;
        }

        internal MySqlGraphWriteProtection Owner { get; }
        internal MySqlGraphMutationScope Frame => Owner.Frame;
        internal GraphBinding Binding => Owner.Binding;
        internal GraphSourceDescriptor Dependent { get; }
        internal GraphKeyDescriptor Endpoint { get; }
        internal GraphSourceDescriptor Source { get; }
        internal object GraphOperand => Owner.GraphKey;
        internal MySqlGraphNativeProofGuard.CanonicalPrincipalProof? Proof { get; }

        internal static async ValueTask<CanonicalPrincipalRead> BindAsync(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor dependent,
            GraphKeyDescriptor endpoint,
            CancellationToken cancellationToken
        )
        {
            owner.ValidateSourceOperand(owner.Frame);
            owner.RequireDeclaredSource(dependent);
            var principal = owner.Descriptor.Sources.SingleOrDefault(source =>
                    source.Path == endpoint.PrincipalSourcePath)
                ?? throw Invariant("The declared canonical endpoint has no actual principal source.");

            var navigation = endpoint.NavigationName is { } name
                ? dependent.Metadata.FindNavigation(name)
                : null;

            if (!(ReferenceEquals(dependent.SourceKey, endpoint)
                    || ReferenceEquals(dependent.TargetKey, endpoint)
                    || dependent.Roles.Any(role => ReferenceEquals(role.KeyBinding, endpoint)))
                || principal.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
                || endpoint.PrincipalEntityName != principal.Metadata.Name
                || navigation is null
                || navigation.TargetEntityType.Name != principal.Metadata.Name
                || endpoint.DependentForeignKey.Count == 0
                || !navigation.ForeignKey.Properties.SequenceEqual(
                    endpoint.DependentForeignKey.Select(property => property.Metadata))
                || !navigation.ForeignKey.PrincipalKey.Properties.SequenceEqual(
                    endpoint.PrincipalKey.Select(property => property.Metadata))
                || principal.Key is not { } canonical
                || canonical.CanonicalType != endpoint.CanonicalType
                || !canonical
                    .Properties
                    .Select(property => property.Metadata)
                    .SequenceEqual(
                        endpoint.CanonicalPrincipalKey.Select(property => property.Metadata)))
            {
                throw Invariant("A canonical read requires the exact declared endpoint and complete Host FK.");
            }

            var support = MySqlGraphWriterSourceQuery.InspectCanonicalShape(owner.Binding, principal);
            await owner
                .EnsureSourceLocatorAsync(principal, cancellationToken)
                .ConfigureAwait(false);

            await owner
                .EnsureSourceReadBasisAsync(principal, cancellationToken)
                .ConfigureAwait(false);

            var locator = owner.RequireSourceLocator(principal);
            var scope = owner.TryRequireSourceScope(principal)
                ?? throw Invariant("A canonical principal requires its actual complete native graph scope.");

            MySqlGraphNativeProofGuard.CanonicalPrincipalProof? proof = null;

            if (owner.SourceWitnesses.TryRequireGuardedRead(principal) is not null)
            {
                proof = await (owner._sourceGuard ?? throw Invariant("The selected principal guard is absent."))
                    .OpenCanonicalPrincipalProofAsync(owner, dependent, endpoint, principal, cancellationToken)
                    .ConfigureAwait(false);
            }
            else if (owner._sourceGuard is not null
                && owner.Descriptor.HostReadProofs.Any(declaration =>
                    declaration.SourcePaths.Contains(principal.Path, StringComparer.Ordinal)
                    || ReferenceEquals(declaration.OwnerSource, principal)))
            {
                throw Invariant("The declared principal proof was not selected before native acquisition.");
            }

            if (support.Status is GraphSupportStatus.Conditional
                && proof is null)
            {
                throw Unsupported("The canonical Host filter requires its actual selected protection union.");
            }

            var table = owner.SourceWitnesses.ModelTable(principal.Metadata);
            var read = new CanonicalPrincipalRead(
                owner,
                dependent,
                endpoint,
                principal,
                table,
                locator,
                scope,
                proof);

            read.ValidateCurrent(owner.Frame, principal);

            return read;
        }

        /// <summary>Reobserves the captured original B/header/P union without acquiring another baseline.</summary>
        internal ValueTask ObserveCapturedAsync(
            CancellationToken cancellationToken
        )
        {
            ValidateOwner(Owner);

            return Owner.ObserveCanonicalPageAsync(this, null, cancellationToken);
        }

        /// <summary>Checks exact original purpose, native scope, presence facts and current effect version.</summary>
        internal void ValidateCurrent(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source
        )
        {
            Owner.ValidateSourceOperand(frame);

            if (!ReferenceEquals(Source, source)
                || _effectVersion != Owner._maintenanceEffectVersion)
            {
                throw Invariant("The canonical principal purpose belongs to another source or effect version.");
            }

            _locator.RequireCurrent(frame, _table);
            _scope.RequireCurrent(frame, _table);
            Owner.RequireSourceReadBasis(Source);
            Proof?.ValidateOwner(Owner);
        }

        internal void ValidateOwner(
            MySqlGraphWriteProtection owner
        )
        {
            if (!ReferenceEquals(Owner, owner))
            {
                throw Invariant("The canonical principal purpose belongs to another native operation owner.");
            }

            ValidateCurrent(owner.Frame, Source);
        }
    }

    private enum SourceCapturePhase { BeforeSource, CurrentReadback }

    private enum AcquisitionKind { Local, Host, Bootstrap, Inspection, Rebuild, Online }

    /// <summary>Retains complete scalar values and their actual current-source decoder.</summary>
    internal sealed class ProtectedRow : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly Dictionary<IProperty, object?>? _nativeValues;
        private readonly bool _ownsRoot;
        private readonly object?[] _values;
        private bool _disposed;

        internal ProtectedRow(
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] values,
            GraphExecutionScope execution,
            Dictionary<IProperty, object?>? nativeValues,
            bool ownsRoot = true
        )
        {
            Source = source;
            Root = root;
            _values = values;
            _execution = execution;
            _nativeValues = nativeValues;
            _ownsRoot = ownsRoot;
        }

        /// <summary>Gets the actual source, including its alias and complete physical key mapping.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets the current-row decoder borrowed by compact/original store consumers.</summary>
        internal MySqlGraphWriterSourceQuery.BoundRoot Root { get; }

        /// <summary>Gets this owner's scalar snapshot; no Host entity was materialized.</summary>
        internal object?[] Values
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                return _values;
            }
        }

        /// <summary>Releases its actual cursor and scalar-row reservation once.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // WHY: A qualified generated batch owns its shared root separately; disposing one
            // borrowed scalar row must not invalidate the remaining rows from that same native read.
            var failure = _ownsRoot
                ? GraphReadCleanup.Capture(Root, null)
                : null;

            Array.Clear(_values);
            if (_nativeValues is not null)
            {
                foreach (var value in _nativeValues.Values)
                {
                    if (value is byte[] bytes)
                    {
                        Array.Clear(bytes);
                    }
                }

                _nativeValues.Clear();
            }

            try
            {
                _execution.Release(
                    _nativeValues is null
                        ? 1
                        : 2);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }

        /// <summary>Reads a mapped property from the retained complete current row.</summary>
        internal object? Value(
            IProperty property
        ) => Root.Value(Values, property);

        /// <summary>Reads only a genuine native scalar captured before this source page was released.</summary>
        internal object? NativeValue(
            IProperty property
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _nativeValues is not null && _nativeValues.TryGetValue(property, out var value)
                ? value
                : throw Invariant("The actual protected row did not capture this required native proof scalar.");
        }
    }

    /// <summary>Owns bounded captured-original expressions and borrows the caller's native parameters.</summary>
    internal sealed class StoredOriginalSql
    {
        private readonly MySqlGraphWriteProtection _owner;
        private readonly List<MySqlGraphParameter> _parameters;

        public StoredOriginalSql(
            MySqlGraphWriteProtection owner,
            MySqlGraphMutationTable originalTable,
            List<MySqlGraphParameter> parameters,
            IReadOnlyList<string> tables,
            IReadOnlyList<string> predicates,
            IReadOnlyList<string> from,
            IReadOnlyList<string> to
        )
        {
            _owner = owner;
            _parameters = parameters;
            OriginalTable = originalTable;
            Tables = tables;
            Predicates = predicates;
            From = from;
            To = to;
        }

        internal MySqlGraphMutationTable OriginalTable { get; }
        internal IReadOnlyList<string> Tables { get; }
        internal IReadOnlyList<string> Predicates { get; }
        internal IReadOnlyList<string> From { get; }
        internal IReadOnlyList<string> To { get; }

        /// <summary>Projects an unfiltered principal through the captured-value native literal renderer.</summary>
        internal IReadOnlyList<string> PrincipalParts(
            GraphKeyDescriptor key,
            MySqlGraphMutationTable table,
            string alias
        )
        {
            var result = new string[key.Components.Count];

            for (var index = 0; index < result.Length; index++)
            {
                var component = key.Components[index];
                result[index] = component.Property is { } property
                    ? table.Column(property.Metadata, alias)
                    : _owner.StoredParameter(component, component.Literal!.Value, _parameters);
            }

            return result;
        }
    }

    /// <summary>Owns only the temporary current principal snapshots for one stored original.</summary>
    internal sealed class OriginalEndpoints : IDisposable
    {
        private readonly MySqlGraphWriteProtection _owner;
        private ProtectedRow[]? _owned;

        internal OriginalEndpoints(
            MySqlGraphWriteProtection owner,
            ProtectedRow[] owned,
            ProtectedRow from,
            ProtectedRow to,
            EdgeKind kind,
            GraphArcSet arcs
        )
        {
            _owner = owner;
            _owned = owned;
            From = from;
            To = to;
            Kind = kind;
            Arcs = arcs;
        }

        /// <summary>Gets the actual original source principal, without request-oriented reversal.</summary>
        internal ProtectedRow From { get; }

        /// <summary>Gets the actual original target principal.</summary>
        internal ProtectedRow To { get; }

        /// <summary>Gets the stored structural kind through the qualified model's scalar value.</summary>
        internal EdgeKind Kind { get; }

        /// <summary>Gets the shared complete orientation set, with native self equality already applied.</summary>
        internal GraphArcSet Arcs { get; }

        /// <summary>Releases this producer's snapshots without touching independently owned witnesses.</summary>
        public void Dispose() => GraphReadCleanup.Throw(Release(null));

        /// <summary>Releases temporary captures while preserving a producer's existing primary failure.</summary>
        internal Exception? Release(
            Exception? failure
        )
        {
            if (_owned is not { } owned)
            {
                return failure;
            }

            _owned = null;

            return _owner.ReleaseEndpointRows(owned, failure);
        }
    }

    /// <summary>Owns actual addition structure and its already held native original address.</summary>
    internal sealed class CreationAddress
    {
        private readonly MySqlGraphWriteProtection _owner;
        private readonly GraphSourceDescriptor _source;

        internal CreationAddress(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source,
            OriginalAddress address,
            IReadOnlyDictionary<IProperty, object?> values,
            bool reversed,
            EdgeKind kind
        )
        {
            _owner = owner;
            _source = source;
            Address = address;
            Values = values;
            Reversed = reversed;
            Kind = kind;
        }

        internal OriginalAddress Address { get; }
        internal IReadOnlyDictionary<IProperty, object?> Values { get; }
        internal bool Reversed { get; }
        internal EdgeKind Kind { get; }

        internal void Require(
            MySqlGraphWriteProtection owner,
            GraphSourceDescriptor source
        )
        {
            if (!ReferenceEquals(_owner, owner)
                || !ReferenceEquals(_source, source)
                || owner._originalAddresses is null
                || !owner._originalAddresses.TryGetValue(source, out var held)
                || !ReferenceEquals(held, Address))
            {
                throw new InvalidOperationException(
                    "The creation address belongs to another actual protected addition.");
            }

            owner.Validate();
        }
    }

    internal sealed record OriginalAddress(
        MySqlGraphMutationTable Table,
        IReadOnlyDictionary<IProperty, object?> Forward,
        IReadOnlyDictionary<IProperty, object?>? Reverse,
        MySqlGraphNativeProtectionRead.Prefix? Native
    );

    private sealed class NativeRow
        : IDisposable
    {
        private readonly GraphExecutionScope _execution;
        private readonly MySqlGraphMutationTable _table;
        private readonly object?[] _values;

        private bool _disposed;

        public NativeRow(
            MySqlGraphMutationTable table,
            object?[] values,
            GraphExecutionScope execution
        )
        {
            _table = table;
            _values = values;
            _execution = execution;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_values);
            _execution.Release(1);
        }

        internal object? Value(
            string name
        ) => _values[Array.IndexOf(_table.Properties, _table.Property(name))];

        internal Dictionary<IProperty, object?> Snapshot()
        {
            var result = new Dictionary<IProperty, object?>(_table.Properties.Length);

            for (var index = 0; index < _table.Properties.Length; index++)
            {
                var property = _table.Properties[index];
                result.Add(
                    property,
                    property
                        .GetKeyValueComparer()
                        .Snapshot(_values[index]));
            }

            return result;
        }
    }
}
