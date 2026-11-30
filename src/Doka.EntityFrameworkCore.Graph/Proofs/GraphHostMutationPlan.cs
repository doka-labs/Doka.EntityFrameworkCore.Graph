namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Freezes finite relevant entry values and domain projections before the Host persistence boundary.</summary>
internal sealed class GraphHostMutationPlan : IDisposable
{
    private readonly List<DomainSnapshot> _domains;
    private readonly List<EntrySnapshot> _entries;
    private readonly List<GraphHostProofOutputSlot> _outputs;
    private bool _captured;
    private bool _disposed;
    private long _reserved;

    private GraphHostMutationPlan(
        GraphContextRental rental,
        GraphHostProofModelIndex index,
        List<EntrySnapshot> entries,
        List<DomainSnapshot> domains,
        List<GraphHostProofOutputSlot> outputs,
        GraphExecutionScope execution
    )
    {
        Rental = rental;
        Index = index;
        _entries = entries;
        Entries = entries.AsReadOnly();
        _domains = domains;
        _outputs = outputs;
        Domains = domains.AsReadOnly();
        Outputs = outputs.AsReadOnly();
        Execution = execution;
    }

    /// <summary>Gets the exact rental whose actual update-entry identities were captured.</summary>
    internal GraphContextRental Rental { get; }

    /// <summary>Gets the existing model-wide mapping and alias authority.</summary>
    internal GraphHostProofModelIndex Index { get; }

    /// <summary>Gets the clock and budgets started before selected model and tracker preparation.</summary>
    internal GraphExecutionScope Execution { get; }

    /// <summary>Gets frozen actual entry values, without replacing EF's final write list.</summary>
    internal IReadOnlyList<EntrySnapshot> Entries { get; }

    /// <summary>Gets the complete original/current domain projections selected by the model.</summary>
    internal IReadOnlyList<DomainSnapshot> Domains { get; }

    /// <summary>Gets indispensable unknown generated slots in the existing capture order.</summary>
    private IReadOnlyList<GraphHostProofOutputSlot> Outputs { get; }

    /// <summary>Gets whether preparation found any actual selected write.</summary>
    internal bool HasSelectedWrites => _entries.Count != 0;

    /// <summary>Releases operation-local entry references and scalar snapshots, never the Host context.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        // WHY: Keep ordered index access to release retained values in their existing cleanup order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _entries.Count; index++)
        {
            _entries[index]
                .Release();
        }

        _entries.Clear();
        _domains.Clear();
        _outputs.Clear();

        if (_reserved != 0)
        {
            var reserved = _reserved;
            _reserved = 0;
            Execution.Release(reserved);
        }
    }

    /// <summary>Creates the owner before preparation so the outer boundary can release partial captures.</summary>
    internal static GraphHostMutationPlan Create(
        DbContext context,
        GraphExecutionScope execution,
        GraphModelDescriptor? directCapture = null
    )
    {
        var model = context.Model;
        var rental = GraphContextRental.Capture(context, model);
        var index = GraphModelMapping.GetHostSaveIndex(model);

        if (directCapture is not null)
        {
            if (directCapture.Sources.Any(source => !ReferenceEquals(source.Metadata.Model, model)))
            {
                throw GraphHostProofSavePlan.Invalid("Direct capture requires this actual model's source mapping.");
            }

            index = index.WithDirectCapture(directCapture);
        }

        return new GraphHostMutationPlan(rental, index, [], [], [], execution);
    }

    /// <summary>Reads actual public adapter facts once and charges finite selected snapshots as they grow.</summary>
    internal void CaptureEntries()
    {
        Validate();

        if (_captured)
        {
            throw GraphHostProofSavePlan.Invalid("A Host save plan cannot be captured twice.");
        }

        var context = Rental.Context;
        var index = Index;
        var execution = Execution;
        var entries = _entries;
        var domains = _domains;
        var outputs = _outputs;

        var adapter = context
            .GetService<IUpdateAdapterFactory>()
            .Create();

        if (context.ChangeTracker.AutoDetectChangesEnabled)
        {
            // WHY: Entries does not detect CLR changes. The explicit adapter prepares after this
            // documented detection step; EF still owns its later detection, cascades and write list.
            adapter.DetectChanges();
        }

        foreach (var entry in adapter.Entries)
        {
            var selection = index.Find(entry.EntityType);

            if (selection is null
                || !WritesSelected(entry, selection))
            {
                continue;
            }

            execution.Checkpoint();
            Retain(2);
            var snapshot = new EntrySnapshot(entry, selection, execution);
            entries.Add(snapshot);

            // WHY: Keep ordered index access to capture selected Host values and outputs in admission order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var position = 0; position < selection.GeneratedOutputs.Count; position++)
            {
                var selected = selection.GeneratedOutputs[position];
                var property = selected.Metadata;

                if (entry.HasTemporaryValue(property)
                    || entry.IsStoreGenerated(property)
                    || entry.IsConceptualNull(property))
                {
                    Retain(1);
                    outputs.Add(new GraphHostProofOutputSlot(entry, selected));
                }
            }

            // WHY: Native collation and converters can make sibling labels overlap. The model
            // retains every candidate; actual native observations decide which populations changed.
            var bindings = selection.DomainBindings;

            // WHY: Keep ordered index access to capture selected Host values and outputs in admission order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var position = 0; position < bindings.Count; position++)
            {
                var binding = bindings[position];

                if (entry.EntityState is not EntityState.Added)
                {
                    Retain(1);
                    domains.Add(DomainSnapshot.Capture(snapshot, binding, original: true));
                }

                if (entry.EntityState is not EntityState.Deleted)
                {
                    Retain(1);
                    domains.Add(DomainSnapshot.Capture(snapshot, binding, original: false));
                }
            }

            if (bindings.Count == 0
                && selection.AdjacencyBindings.Count == 0)
            {
                throw GraphHostProofSavePlan.Invalid(
                    "A selected Host write has no declared complete source or dependency domain projection.");
            }
        }

        _captured = true;
    }

    /// <summary>Creates admission over the same frozen actual entries, without inventing native permission.</summary>
    internal GraphHostProofSavePlan CreateSavePlan()
    {
        Validate();

        if (!_captured)
        {
            throw GraphHostProofSavePlan.Invalid("A Host save plan has not completed its finite capture.");
        }

        var admissions = new GraphHostProofEntryAdmission[_entries.Count];

        for (var index = 0; index < admissions.Length; index++)
        {
            var entry = _entries[index];
            admissions[index] = new GraphHostProofEntryAdmission(
                entry.Entry,
                [entry.State],
                entry.Properties,
                entry.ExpectedValues(),
                Index);
        }

        return GraphHostProofSavePlan.Create(Rental, Index, admissions, Outputs);
    }

    /// <summary>Checks the borrowed rental and rejects post-cleanup use.</summary>
    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Rental.Validate();
    }

    private void Retain(
        long count
    )
    {
        Execution.Retain(count);
        _reserved = checked(_reserved + count);
    }

    /// <summary>Checks actual selected write effects, including generated values on a payload-only update.</summary>
    internal static bool WritesSelected(
        IUpdateEntry entry,
        GraphHostProofEntitySelection selection
    )
    {
        if (entry.EntityState is EntityState.Added or EntityState.Deleted)
        {
            return true;
        }

        if (entry.EntityState is EntityState.Modified)
        {
            // WHY: Keep ordered index access to stop at the first written selected property.
            // ReSharper disable once ForCanBeConvertedToForeach
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < selection.Properties.Count; index++)
            {
                var property = selection.Properties[index].Metadata;

                if (entry.IsModified(property)
                    || entry.IsStoreGenerated(property))
                {
                    return true;
                }
            }
        }

        return false;
    }

    /// <summary>Retains pre-Accept mapped values and actual entry identity for one finite save.</summary>
    internal sealed class EntrySnapshot
    {
        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _original;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _proposed;
        private readonly bool[] _unknown;
        private readonly bool[] _written;
        private IUpdateEntry? _entry;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal EntrySnapshot(
            IUpdateEntry entry,
            GraphHostProofEntitySelection selection,
            GraphExecutionScope execution
        )
        {
            _entry = entry;
            EntityType = entry.EntityType;
            AdjacencyBindings = selection.AdjacencyBindings;
            State = entry.EntityState;
            Properties = Array.AsReadOnly(
                selection
                    .Properties
                    .Select(property => property.Metadata)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());

            _original = new object?[Properties.Count];
            _proposed = new object?[Properties.Count];
            _written = new bool[Properties.Count];
            _unknown = new bool[Properties.Count];

            for (var index = 0; index < Properties.Count; index++)
            {
                execution.Checkpoint();
                var comparer = selection.Properties[index].SnapshotComparer;
                _original[index] = GraphHostProofValueSnapshots.Snapshot(
                    comparer,
                    entry.GetOriginalValue(Properties[index]));

                _proposed[index] = GraphHostProofValueSnapshots.Snapshot(
                    comparer,
                    entry.GetCurrentValue(Properties[index]));

                var property = Properties[index];
                _unknown[index] = entry.HasTemporaryValue(property)
                    || entry.IsStoreGenerated(property)
                    || entry.IsConceptualNull(property);

                _written[index] = State switch
                {
                    EntityState.Added => property.GetBeforeSaveBehavior() is PropertySaveBehavior.Save
                        || entry.IsStoreGenerated(property),
                    EntityState.Modified => entry.IsModified(property) || entry.IsStoreGenerated(property),
                    EntityState.Deleted => true,
                    _ => false,
                };
            }

            execution.Checkpoint();
        }

        /// <summary>Gets the actual entry only while this operation still owns its snapshot.</summary>
        internal IUpdateEntry Entry => _entry ?? throw new ObjectDisposedException(nameof(EntrySnapshot));

        /// <summary>Gets the mapped physical entity, including any actual shared-column alias.</summary>
        internal IEntityType EntityType { get; }

        /// <summary>Gets the immutable actual source aliases selected for adjacency maintenance.</summary>
        internal IReadOnlyList<GraphHostAdjacencyBinding> AdjacencyBindings { get; }

        /// <summary>Gets the state before the Host save and possible AcceptAllChanges.</summary>
        internal EntityState State { get; }

        /// <summary>Gets the immutable actual property order for both frozen value arrays.</summary>
        internal IReadOnlyList<IProperty> Properties { get; }

        /// <summary>Gets whether the actual preflight entry writes this selected component.</summary>
        internal bool IsWritten(
            IProperty property
        ) => _written[Position(property)];

        /// <summary>Gets whether this component needs output capture instead of its attempted CLR value.</summary>
        internal bool IsUnknown(
            IProperty property
        ) => _unknown[Position(property)];

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Gets a fresh comparer snapshot of an original or proposed value.</summary>
        internal object? Value(
            IProperty property,
            bool original
        )
        {
            _ = Entry;
            var index = Position(property);
            var comparer = property.GetValueComparer()

                // WHY: IReadOnlyProperty.GetValueComparer documents null when no comparer is set; the non-null
                // IProperty annotation alone does not prove a comparer at runtime.
                // ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract
                ?? property.GetTypeMapping()
                    .Comparer;

            return GraphHostProofValueSnapshots.Snapshot(
                comparer,
                (original
                    ? _original
                    : _proposed)[index]);
        }

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Copies frozen values for the admission owner without recapturing a live tracker entry.</summary>
        internal IReadOnlyDictionary<IProperty, object?> ExpectedValues()
        {
            var values = new Dictionary<IProperty, object?>(Properties.Count, ReferenceEqualityComparer.Instance);

            // WHY: Keep ordered index access to snapshot selected properties in their frozen coordinate order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < Properties.Count; index++)
            {
                values.Add(Properties[index], Value(Properties[index], original: false));
            }

            return values;
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Resolves final evidence from frozen known inputs or the exact pre-Accept output slot.</summary>
        internal object? FinalValue(
            IProperty property,
            GraphHostProofSaveAttempt attempt
        )
        {
            for (var index = 0; index < attempt.Plan.Outputs.Count; index++)
            {
                var slot = attempt.Plan.Outputs[index];

                if (ReferenceEquals(slot.Entry, Entry)
                    && ReferenceEquals(slot.Selection.Metadata, property))
                {
                    return GraphHostProofValueSnapshots.Snapshot(
                        slot.Selection.SnapshotComparer,
                        attempt.CapturedOutputs[index]);
                }
            }

            return Value(property, original: false);
        }

        internal void Release()
        {
            _entry = null;
            Array.Clear(_original);
            Array.Clear(_proposed);
        }

        private int Position(
            IProperty property
        )
        {
            for (var index = 0; index < Properties.Count; index++)
            {
                if (ReferenceEquals(Properties[index], property))
                {
                    return index;
                }
            }

            throw GraphHostProofSavePlan.Invalid("A required mapped slot was not captured by its actual entry.");
        }
    }

    /// <summary>Retains an existing model projection and its frozen complete original/current coordinates.</summary>
    internal sealed class DomainSnapshot
    {
        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        private DomainSnapshot(
            EntrySnapshot entry,
            GraphHostReadDomainBinding binding,
            object?[] components,
            bool original
        )
        {
            Entry = entry;
            Binding = binding;
            Components = Array.AsReadOnly(components);
            IsOriginal = original;
        }

        internal EntrySnapshot Entry { get; }

        internal GraphHostReadDomainBinding Binding { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyList<object?> Components { get; }
        internal bool IsOriginal { get; }

        internal static DomainSnapshot Capture(
            EntrySnapshot entry,
            GraphHostReadDomainBinding binding,
            bool original
        )
        {
            var components = binding.ProjectComponents(
                (Entry: entry, Original: original),
                static (state, actual) =>
                {
                    var captured = state.Entry;

                    if (!state.Original
                        && (captured.Entry.HasTemporaryValue(actual)
                            || captured.Entry.IsStoreGenerated(actual)
                            || captured.Entry.IsConceptualNull(actual)))
                    {
                        throw GraphHostProofSavePlan.Invalid(
                            "An unknown new domain needs qualified parent or allocator protection before saving.");
                    }

                    return captured.Value(actual, state.Original);
                });

            return new DomainSnapshot(entry, binding, components, original);
        }
    }
}
