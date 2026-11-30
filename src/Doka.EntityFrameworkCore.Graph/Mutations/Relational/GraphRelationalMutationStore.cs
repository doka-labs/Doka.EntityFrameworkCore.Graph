namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Creates the native storage owner used by shared mutation semantics.</summary>
internal abstract class GraphRelationalMutationStoreFactory
{
    /// <summary>Gets the actual registered EF database provider name.</summary>
    internal abstract string ProviderName { get; }

    /// <summary>Creates an empty native evidence owner before opening can fail.</summary>
    internal abstract GraphRelationalMutationBoundary CreateBoundary();

    /// <summary>Acquires one original Host transaction without saving or committing Host work.</summary>
    internal abstract ValueTask<GraphRelationalMutationStore> OpenAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        GraphExecutionScope execution,
        GraphRelationalMutationBoundary boundary,
        CancellationToken cancellationToken
    );
}

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Exposes source/property operations under the same protected native transaction.</summary>
/// <remarks>Native SQL, equality, protection, generated output and failure evidence belong to this owner.</remarks>
internal abstract class GraphRelationalMutationStore
    : IGraphRelationalMutationScope<GraphRelationalMutationStoreWitness>
{
    /// <summary>Gets the exact captured Host rental and graph definition.</summary>
    internal abstract GraphBinding Binding { get; }

    /// <summary>Gets the complete graph-instance key captured by this native operation.</summary>
    internal abstract GraphInstanceKey GraphKey { get; }

    /// <summary>Gets the single execution clock and accounting owner.</summary>
    internal abstract GraphExecutionScope Execution { get; }

    /// <summary>Gets the native evidence owner also consumed by the outer shared runner.</summary>
    internal abstract GraphRelationalMutationBoundary Boundary { get; }

    /// <summary>Gets the borrowed same-frame read session for native result and delta workspaces.</summary>
    internal abstract GraphRelationalReadSession ReadSession { get; }

    /// <summary>Gets the native read platform without acquiring a second session or read view.</summary>
    internal abstract GraphRelationalReadPlatform ReadPlatform { get; }

    /// <summary>Gets whether this actual native store supplies complete explicitly attributed batch readback.</summary>
    internal virtual bool SupportsBundledGeneratedReadback => false;

    /// <summary>Completes the native marker while retaining gates for final cleanup proof.</summary>
    public abstract ValueTask CompleteAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Attempts marker rollback and cleanup without consuming an expired forward budget.</summary>
    public abstract ValueTask CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    );

    /// <summary>Produces fresh original-transaction activity and address evidence.</summary>
    public abstract ValueTask<GraphRelationalMutationStoreWitness?> CaptureWitnessAsync(
        CancellationToken cleanupCancellationToken
    );

    /// <inheritdoc />
    public abstract ValueTask DisposeAsync();

    /// <summary>Protects the complete source/dependency closure before any possible effect.</summary>
    internal abstract ValueTask ProtectDefinitionAsync(
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    );

    /// <summary>Establishes the existing private rollback marker before a borrowed private-table writer runs.</summary>
    internal virtual ValueTask PreparePrivateEffectsAsync(
        CancellationToken cancellationToken
    ) => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "This native mutation store does not lend its private-table effect boundary.");

    /// <summary>Closes the finite planned Host-save definition envelope before any possible native effect.</summary>
    internal abstract ValueTask BindHostDefinitionsAsync(
        IReadOnlyList<GraphRelationalMutationStoreBinding> bindings,
        CancellationToken cancellationToken
    );

    /// <summary>Borrows an admitted definition on the same original transaction, budget and rollback marker.</summary>
    internal abstract ValueTask<GraphRelationalMutationStore> ForBindingAsync(
        GraphBinding binding,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    );

    /// <summary>Closes additional selected Host scalar fields before native database-image capture.</summary>
    internal abstract ValueTask RegisterDatabaseImageColumnsAsync(
        IEntityType metadata,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    );

    /// <summary>Captures protected source/column before-images in native storage before the effect marker.</summary>
    internal abstract ValueTask PrepareDatabaseBeforeImagesAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Marks the actual Host EF dispatch boundary before its first possible selected write.</summary>
    internal abstract ValueTask BeforeHostEffectsAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Reads one actual physical owner by its complete native primary locator without Host filters.</summary>
    internal abstract ValueTask<GraphRelationalMutationRow?> ReadPhysicalRowAsync(
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> locator,
        CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? additionalProperties = null
    );

    /// <summary>Streams native filtered rows under retained protection and bounded reader buffers.</summary>
    /// <remarks>
    /// The consumer owns each returned row until disposal; predicates use mapped native equality.
    /// An explicit maximum bounds native materialization before any transport buffer is retained.
    /// </remarks>
    internal abstract IAsyncEnumerable<GraphRelationalMutationRow> ReadRowsAsync(
        GraphSourceDescriptor source,
        GraphKeyDescriptor? key,
        GraphKeyValue? keyValue,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        CancellationToken cancellationToken,
        int? maximumRows = null
    );

    /// <summary>Streams a bounded search scan and charges work before materializing admitted records.</summary>
    internal abstract IAsyncEnumerable<GraphRelationalMutationRow> ReadScanRowsAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?>? predicates,
        CancellationToken cancellationToken
    );

    /// <summary>Populates a qualified complete generation without per-original transport.</summary>
    internal virtual ValueTask<long?> TryPopulateAdjacencyAsync(
        ulong generation,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<long?>(null);

    /// <summary>Proves both directions of a qualified complete population through native anti-joins.</summary>
    internal virtual ValueTask<bool> TryValidateAdjacencyPopulationAsync(
        ulong generation,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult(false);

    /// <summary>Proves qualified authoritative identities and endpoint participation as native relations.</summary>
    internal virtual ValueTask<bool> TryValidateAdjacencyStructureAsync(
        CancellationToken cancellationToken
    ) => ValueTask.FromResult(false);

    /// <summary>Clears qualified private roles under the already captured broad rollback reference.</summary>
    internal virtual ValueTask<bool> TryClearAdjacencyAsync(
        CancellationToken cancellationToken
    ) => ValueTask.FromResult(false);

    /// <summary>Reads a bounded current native anti-join against the target's complete physical witnesses.</summary>
    internal virtual IAsyncEnumerable<GraphRelationalMutationRow> ReadOnlineMissingRowsAsync(
        GraphSourceDescriptor source,
        ulong generation,
        int maximumRows,
        CancellationToken cancellationToken
    ) => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The native row store does not provide bounded online capture population.");

    /// <summary>Closes ordinary writer admission for one bounded online phase without copying graph state.</summary>
    internal virtual ValueTask ProtectOnlinePhaseAsync(
        CancellationToken cancellationToken
    ) => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "The native row store does not provide online phase admission protection.");

    /// <summary>Resolves the actual current canonical node, edge or owner key of a row.</summary>
    internal async ValueTask<GraphSourceKey> ReadKeyAsync(
        GraphRelationalMutationRow row,
        GraphKeyDescriptor key,
        CancellationToken cancellationToken
    ) => GraphSourceKey.FromTracked(
        key.CanonicalType,
        await ReadCanonicalKeyAsync(row, key, cancellationToken)
            .ConfigureAwait(false));

    /// <summary>Resolves the actual current canonical key of a row as its configured key type.</summary>
    internal async ValueTask<TKey> ReadKeyAsync<TKey>(
        GraphRelationalMutationRow row,
        GraphKeyDescriptor key,
        CancellationToken cancellationToken
    )
        where TKey : notnull => await ReadCanonicalKeyAsync(row, key, cancellationToken)
        .ConfigureAwait(false) is TKey typed
        ? typed
        : throw new InvalidOperationException("A canonical key does not match its configured key type.");

    /// <summary>Resolves the actual current graph-instance key of a row.</summary>
    internal async ValueTask<GraphInstanceKey> ReadGraphKeyAsync(
        GraphRelationalMutationRow row,
        GraphKeyDescriptor key,
        CancellationToken cancellationToken
    ) => GraphInstanceKey.FromTracked(
        key.CanonicalType,
        await ReadCanonicalKeyAsync(row, key, cancellationToken)
            .ConfigureAwait(false));

    /// <summary>Resolves the actual current canonical key, including principal-join and literal components.</summary>
    /// <remarks>
    /// The key is composed from mapped column values that EF Core reads as object; the typed readers above check
    /// it against its configured key type before any engine code receives it.
    /// </remarks>
    private protected abstract ValueTask<object> ReadCanonicalKeyAsync(
        GraphRelationalMutationRow row,
        GraphKeyDescriptor key,
        CancellationToken cancellationToken
    );

    /// <summary>Builds a typed old-Host projection from actual protected source and principal populations.</summary>
    /// <remarks>The internal builder receives only roots in the selected source's declared ownership closure.</remarks>
    internal abstract ValueTask<IQueryable<object?[]>> ProjectHostSourceAsync(
        GraphSourceDescriptor source,
        Func<ParameterExpression, Func<GraphSourceDescriptor, IQueryable>, Expression[]> cells,
        CancellationToken cancellationToken
    );

    /// <summary>Projects selected configured roles through the protected current native source expression.</summary>
    internal abstract ValueTask<object?[]> ProjectAsync(
        GraphRelationalMutationRow row,
        IReadOnlyList<GraphRoleDescriptor> roles,
        CancellationToken cancellationToken
    );

    /// <summary>Resolves canonical creation coordinates to local columns through native principal keys.</summary>
    /// <returns>Mapped local values, or null when this source cannot represent the complete canonical value.</returns>
    internal abstract ValueTask<IReadOnlyDictionary<IProperty, object?>?> BindKeyAsync(
        GraphSourceDescriptor source,
        GraphKeyDescriptor key,
        GraphKeyValue canonicalValue,
        CancellationToken cancellationToken
    );

    /// <summary>Tests mapped claims against the protected physical locator through native equality.</summary>
    internal abstract ValueTask<bool> MatchAsync(
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> claims,
        CancellationToken cancellationToken
    );

    /// <summary>Inserts mapped values and returns every requested native generated locator component.</summary>
    internal abstract ValueTask<IReadOnlyDictionary<IProperty, object?>> InsertAsync(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        IReadOnlyList<IProperty> returningProperties,
        CancellationToken cancellationToken
    );

    /// <summary>Reads complete generated originals under native locator equality instead of output ordering.</summary>
    internal virtual IAsyncEnumerable<GraphGeneratedOriginal> ReadGeneratedBatchAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<GraphGeneratedLocator> locators,
        CancellationToken cancellationToken
    ) => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "This native store has no qualified bundled generated-original reader.");

    /// <summary>Updates only the retained exact physical row and reports its actual affected count.</summary>
    internal abstract ValueTask<int> UpdateAsync(
        GraphRelationalMutationRow row,
        IReadOnlyDictionary<IProperty, object?> values,
        CancellationToken cancellationToken
    );

    /// <summary>Deletes only the retained exact physical row and reports its actual affected count.</summary>
    internal abstract ValueTask<int> DeleteAsync(
        GraphRelationalMutationRow row,
        CancellationToken cancellationToken
    );

    /// <summary>Atomically maintains derived adjacency and validates affected Host proof domains.</summary>
    internal abstract ValueTask FinishDerivedStateAsync(
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    );

    /// <summary>Verifies requested native versions before any effect under this same protection.</summary>
    internal abstract ValueTask RequireVersionsAsync(
        IReadOnlyList<GraphVersionState> versions,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    );

    /// <summary>Records an actual direct change for the operation-local group and version owner.</summary>
    internal abstract ValueTask RecordChangedAsync(
        GraphSourceKind kind,
        GraphSourceKey ownerKey,
        CancellationToken cancellationToken
    );

    /// <summary>Records an actual direct change of an owner whose key type the typed caller knows.</summary>
    internal ValueTask RecordChangedAsync<TKey>(
        GraphSourceKind kind,
        CancellationToken cancellationToken
    )
        where TKey : notnull => GraphRelationalMutationState.RecordChangedAsync<TKey>(this, kind, cancellationToken);

    /// <summary>Records an actual direct change of this store's own graph instance.</summary>
    internal abstract ValueTask RecordInstanceChangedAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Creates native typed input storage owned until the complete mutation boundary finishes.</summary>
    internal abstract ValueTask<GraphRelationalMutationInputStage> CreateInputStageAsync(
        IReadOnlyList<GraphRelationalMutationInputColumn> columns,
        CancellationToken cancellationToken
    );

    /// <summary>Verifies actual restored before-images or qualified native whole-Host abort.</summary>
    internal abstract ValueTask<GraphRelationalMutationReconciliation> ReconcileAsync(
        GraphRelationalMutationStoreWitness witness,
        CancellationToken cleanupCancellationToken
    );
}

/// <summary>Retains fresh same-scope native facts without turning inactivity into rollback proof.</summary>
internal abstract class GraphRelationalMutationStoreWitness : IGraphRelationalMutationWitness
{
    /// <inheritdoc />
    public abstract bool Active { get; }

    /// <inheritdoc />
    public abstract Exception? AddressFailure { get; }
}

/// <summary>Owns detached model-value snapshots and their explicit retained-state reservations.</summary>
internal sealed class GraphRelationalMutationRow : IDisposable
{
    private readonly GraphExecutionScope _execution;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly Dictionary<IProperty, object?> _values;
    private EdgeKind? _capturedKind;
    private bool _disposed;

    private long _keyReservations;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private Dictionary<GraphKeyDescriptor, object>? _keys;

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Captures one complete physical row without retaining a Host entity or change tracker entry.</summary>
    internal GraphRelationalMutationRow(
        GraphSourceDescriptor source,
        IReadOnlyDictionary<IProperty, object?> values,
        GraphExecutionScope execution
    )
    {
        Source = source;
        _execution = execution;
        _values = new Dictionary<IProperty, object?>(values.Count);
        execution.Retain(1);

        try
        {
            foreach (var pair in values)
            {
                execution.Retain(1);

                try
                {
                    _values.Add(pair.Key, GraphRelationalProjection.Snapshot(pair.Key, pair.Value));
                }
                catch
                {
                    execution.Release(1);

                    throw;
                }
            }
        }
        catch
        {
            execution.Release(_values.Count + 1L);
            _values.Clear();

            throw;
        }
    }

    /// <summary>Gets the exact declared source whose physical row was protected.</summary>
    internal GraphSourceDescriptor Source { get; }

    // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
    // ADO.NET exchange them as object.
    /// <summary>Gets detached mapped values while this row owns its reservation.</summary>
    internal IReadOnlyDictionary<IProperty, object?> Values
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _values;
        }
    }

    /// <summary>Gets whether the actual private proof was retired before a restricted physical owner delete.</summary>
    internal bool PrivateRetired { get; private set; }

    /// <summary>Gets the original native structural kind captured before its owner can change.</summary>
    internal EdgeKind? CapturedKind
    {
        get
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _capturedKind;
        }
    }

    /// <summary>Releases client snapshots only; native protection remains with the original Host transaction.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _execution.Release(_values.Count + 1L + _keyReservations);
        _keyReservations = 0;
        _keys?.Clear();
        _values.Clear();
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Reads a retained mapped component; omission is an invariant failure.</summary>
    internal object? Value(
        IProperty property
    ) => Values.TryGetValue(property, out var value)
        ? value
        : throw new GraphMutationRejectedException(
            GraphMutationRejectionReason.StateInvariantViolation,
            "The protected physical row omitted a required mapped component.");

    /// <summary>Records only the completed shared private-retirement producer on this original row witness.</summary>
    internal void MarkPrivateRetired() => PrivateRetired = true;

    /// <summary>Retains only the actual resolved directed or undirected kind of this frozen row.</summary>
    internal void CaptureKind(
        EdgeKind kind
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (kind is not (EdgeKind.Directed or EdgeKind.Undirected)
            || (_capturedKind is { } captured && captured != kind))
        {
            throw GraphRelationalMutationRows.Invariant(
                "A frozen original cannot change its captured structural kind.");
        }

        _capturedKind = kind;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Gets an original canonical-key witness already observed before an owner mutation.</summary>
    internal bool TryGetKey(
        GraphKeyDescriptor key,
        out object? value
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        value = null;

        return _keys?.TryGetValue(key, out value) is true;
    }

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Captures native canonical coordinates before their original owner can change or disappear.</summary>
    internal object CaptureKey(
        GraphKeyDescriptor key,
        object value
    )
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        if (TryGetKey(key, out var existing))
        {
            return existing ?? throw GraphRelationalMutationRows.Invariant("A required canonical key is null.");
        }

        var count = key.Components.Count + 1L;
        _execution.Retain(count);

        try
        {
            var snapshot = GraphRelationalProjection.Compose(key, GraphRelationalProjection.Split(key, value));
            (_keys ??= new Dictionary<GraphKeyDescriptor, object>(ReferenceEqualityComparer.Instance))
                .Add(key, snapshot);

            _keyReservations += count;

            return snapshot;
        }
        catch
        {
            _execution.Release(count);

            throw;
        }
    }
}

/// <summary>Captures one actual Host-save graph definition and its complete instance operand.</summary>
internal sealed record GraphRelationalMutationStoreBinding(
    GraphBinding Binding,
    GraphInstanceKey GraphKey
);
