namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Exposes source/property operations under the same protected native transaction.</summary>
/// <remarks>Native SQL, equality, protection, generated output and failure evidence belong to this owner.</remarks>
internal abstract class
    GraphRelationalMutationStore : IGraphRelationalMutationScope<GraphRelationalMutationStoreWitness>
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
    internal abstract Task ProtectDefinitionAsync(
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    );

    /// <summary>Establishes the existing private rollback marker before a borrowed private-table writer runs.</summary>
    internal virtual Task PreparePrivateEffectsAsync(
        CancellationToken cancellationToken
    ) => throw new GraphQueryException(
        GraphQueryFailureReason.UnsupportedCombination,
        "This native mutation store does not lend its private-table effect boundary.");

    /// <summary>Closes the finite planned Host-save definition envelope before any possible native effect.</summary>
    internal abstract Task BindHostDefinitionsAsync(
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
    internal abstract Task RegisterDatabaseImageColumnsAsync(
        IEntityType metadata,
        IReadOnlyList<IProperty> properties,
        CancellationToken cancellationToken
    );

    /// <summary>Captures protected source/column before-images in native storage before the effect marker.</summary>
    internal abstract Task PrepareDatabaseBeforeImagesAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Protects the graph as for its images and proves that the database writes no edge on its own.</summary>
    /// <remarks>
    /// The proof covers triggers on any table and referential actions on the graph tables. Without it, a save can
    /// change an edge that EF Core does not track.
    /// </remarks>
    internal abstract Task<bool> TryProtectSavedChangesAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Marks the actual Host EF dispatch boundary before its first possible selected write.</summary>
    internal abstract Task BeforeHostEffectsAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Reads one actual physical owner by its complete native primary locator without Host filters.</summary>
    internal abstract ValueTask<GraphRelationalMutationRow?> ReadPhysicalRowAsync(
        IEntityType metadata,
        IReadOnlyDictionary<IProperty, object?> locator,
        CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? additionalProperties = null
    );

    /// <summary>
    /// Reads the actual physical owners of several complete native primary locators without Host filters, with the
    /// result of <see cref="ReadPhysicalRowAsync" /> for each locator.
    /// </summary>
    /// <remarks>
    /// The result is aligned with the locators; an absent owner is null. The consumer owns every returned row.
    /// </remarks>
    internal abstract ValueTask<GraphRelationalMutationRow?[]> ReadPhysicalRowsAsync(
        IEntityType metadata,
        IReadOnlyList<IReadOnlyDictionary<IProperty, object?>> locators,
        CancellationToken cancellationToken,
        IReadOnlyList<IProperty>? additionalProperties = null
    );

    /// <summary>
    /// Reads the participating rows of one source for several complete logical locators, with the result of
    /// <see cref="ReadRowsAsync" /> bounded to two rows for each locator.
    /// </summary>
    /// <remarks>
    /// The result is aligned with the locators; a locator without a participating row is null. Null instead of an
    /// array means the source needs its owner image and the caller reads each locator on its own.
    /// </remarks>
    internal abstract ValueTask<GraphRelationalMutationRow?[]?> ReadLogicalRowsAsync(
        GraphSourceDescriptor source,
        IReadOnlyList<IReadOnlyDictionary<IProperty, object?>> locators,
        CancellationToken cancellationToken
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

    /// <summary>Deletes an exact retired page or declines before reading the first row.</summary>
    internal virtual ValueTask<int?> TryDeleteRetiredPageAsync(
        GraphSourceDescriptor source,
        ulong generation,
        int maximum,
        CancellationToken cancellationToken
    ) => ValueTask.FromResult<int?>(null);

    /// <summary>Copies one bounded page and reports exhaustion, or declines before dispatch.</summary>
    internal virtual Task<bool?> TryPopulateOnlinePageAsync(
        ulong generation,
        CancellationToken cancellationToken
    ) => Task.FromResult<bool?>(null);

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
    internal virtual Task ProtectOnlinePhaseAsync(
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

    /// <summary>Tests a bounded Host page in order, preserving native equality for every address and claim.</summary>
    internal abstract ValueTask<bool[]> MatchPageAsync(
        IReadOnlyList<(GraphRelationalMutationRow Row, IReadOnlyDictionary<IProperty, object?> Claims)> matches,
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
    internal abstract Task FinishDerivedStateAsync(
        GraphRelationalMutationRow? before,
        GraphRelationalMutationRow? after,
        CancellationToken cancellationToken
    );

    /// <summary>Verifies requested native versions before any effect under this same protection.</summary>
    internal abstract Task RequireVersionsAsync(
        IReadOnlyList<GraphVersionState> versions,
        GraphVersionRole role,
        GraphSourceKey? ownerKey,
        CancellationToken cancellationToken
    );

    /// <summary>Records an actual direct change for the operation-local group and version owner.</summary>
    internal abstract Task RecordChangedAsync(
        GraphSourceKind kind,
        GraphSourceKey ownerKey,
        CancellationToken cancellationToken
    );

    /// <summary>Records an actual direct change of an owner whose key type the typed caller knows.</summary>
    internal Task RecordChangedAsync<TKey>(
        GraphSourceKind kind,
        CancellationToken cancellationToken
    )
        where TKey : notnull => GraphRelationalMutationState.RecordChangedAsync<TKey>(this, kind, cancellationToken);

    /// <summary>Records an actual direct change of this store's own graph instance.</summary>
    internal abstract Task RecordInstanceChangedAsync(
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
