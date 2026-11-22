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
        if (Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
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

    private enum SourceCapturePhase { BeforeSource, CurrentReadback }

    private enum AcquisitionKind { Local, Host, Bootstrap, Inspection, Rebuild, Online }
}
