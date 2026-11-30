namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes one finite admitted write envelope without granting native protection.</summary>
internal sealed class GraphHostProofSavePlan
{
    private readonly Dictionary<IUpdateEntry, GraphHostProofEntryAdmission> _entries;

    private GraphHostProofSavePlan(
        GraphContextRental rental,
        GraphHostProofModelIndex index,
        IReadOnlyList<GraphHostProofEntryAdmission> admissions,
        IReadOnlyList<GraphHostProofOutputSlot> outputs
    )
    {
        Rental = rental;
        Index = index;
        _entries = new Dictionary<IUpdateEntry, GraphHostProofEntryAdmission>(ReferenceEqualityComparer.Instance);

        // WHY: Admit entries by index and reject the first foreign-context or duplicate identity immediately.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var position = 0; position < admissions.Count; position++)
        {
            var admission = admissions[position];

            if (!ReferenceEquals(admission.Entry.Context, rental.Context)
                || !_entries.TryAdd(admission.Entry, admission))
            {
                throw Invalid("An admitted entry must belong exactly once to this actual context rental.");
            }
        }

        var slots = new GraphHostProofOutputSlot[outputs.Count];
        var distinct = new Dictionary<IUpdateEntry, HashSet<IProperty>>(ReferenceEqualityComparer.Instance);

        for (var position = 0; position < slots.Length; position++)
        {
            var slot = outputs[position];
            var selection = index.Find(slot.Entry.EntityType);

            if (!_entries.ContainsKey(slot.Entry)
                || selection is null
                || selection.GeneratedOutputs.All(item => !ReferenceEquals(item, slot.Selection))
                || (slot.Principal is { } principal && !_entries.ContainsKey(principal)))
            {
                throw Invalid("A generated output must select one admitted entry and its actual required property.");
            }

            if (!distinct.TryGetValue(slot.Entry, out var properties))
            {
                properties = new HashSet<IProperty>(ReferenceEqualityComparer.Instance);
                distinct.Add(slot.Entry, properties);
            }

            if (!properties.Add(slot.Selection.Metadata))
            {
                throw Invalid("A required generated slot cannot occur twice in one admitted plan.");
            }

            slots[position] = slot;
        }

        foreach (var admission in _entries.Values)
        {
            var selected = index.Find(admission.Entry.EntityType);

            if (selected is null)
            {
                continue;
            }

            // WHY: Keep ordered index access to validate and capture the supplied coordinate lists in their existing
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var position = 0; position < selected.GeneratedOutputs.Count; position++)
            {
                var property = selected.GeneratedOutputs[position].Metadata;
                var entry = admission.Entry;
                var unknown = entry.HasTemporaryValue(property)
                    || entry.IsStoreGenerated(property)
                    || entry.IsConceptualNull(property);

                if (unknown && (!distinct.TryGetValue(entry, out var properties) || !properties.Contains(property)))
                {
                    throw Invalid("The closed plan omits an indispensable unknown generated output.");
                }
            }
        }

        Outputs = Array.AsReadOnly(slots);
    }

    /// <summary>Gets the actual context rental whose entry identities the plan admits.</summary>
    internal GraphContextRental Rental { get; }

    /// <summary>Gets the exact model-wide selected-footprint authority.</summary>
    internal GraphHostProofModelIndex Index { get; }

    /// <summary>Gets the copied indispensable output slots in capture order.</summary>
    internal IReadOnlyList<GraphHostProofOutputSlot> Outputs { get; }

    /// <summary>Copies a closed preflight description; only a real native owner can execute it.</summary>
    internal static GraphHostProofSavePlan Create(
        GraphContextRental rental,
        GraphHostProofModelIndex index,
        IReadOnlyList<GraphHostProofEntryAdmission> admissions,
        IReadOnlyList<GraphHostProofOutputSlot> outputs
    )
    {
        rental.Validate();

        if (!index.BelongsTo(GraphModelMapping.GetHostProofIndex(rental.Context.Model), rental.Context.Model))
        {
            throw Invalid("The save plan must use the current rental's actual model-wide proof index.");
        }

        return new GraphHostProofSavePlan(rental, index, admissions, outputs);
    }

    /// <summary>Checks one actual relevant EF entry against the closed preflight envelope.</summary>
    internal void CheckEntry(
        IUpdateEntry entry
    )
    {
        Rental.Validate();

        if (!ReferenceEquals(entry.Context, Rental.Context))
        {
            throw Invalid("A prepared save cannot consume another actual context's entry.");
        }

        var selection = Index.Find(entry.EntityType);

        if (selection is null)
        {
            return;
        }

        if (!_entries.TryGetValue(entry, out var admission))
        {
            if (GraphHostMutationPlan.WritesSelected(entry, selection))
            {
                throw Invalid("A relevant actual entry is outside the closed prepared Host-save envelope.");
            }

            return;
        }

        admission.Check(selection, Outputs);
    }

    /// <summary>Creates the common admission-contract failure without claiming a native effect.</summary>
    internal static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.InvalidRequest, message);
}

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Retains exact preflight entry, sharing, state and selected write-property identities.</summary>
internal sealed class GraphHostProofEntryAdmission
{
    private readonly IEntityType _entityType;
    private readonly Dictionary<IProperty, object?> _expected = new(ReferenceEqualityComparer.Instance);
    private readonly IUpdateEntry? _shared;
    private readonly EntityState[] _states;
    private readonly HashSet<IProperty> _writes;

    /// <summary>Snapshots permitted selected writes using metadata and actual update-entry values.</summary>
    internal GraphHostProofEntryAdmission(
        IUpdateEntry entry,
        IReadOnlyList<EntityState> allowedStates,
        IReadOnlyList<IProperty> writableProperties
    )
        : this(entry, allowedStates, writableProperties, null, false) { }

    /// <summary>Copies frozen preflight values without rereading tracking values after native preparation.</summary>
    internal GraphHostProofEntryAdmission(
        IUpdateEntry entry,
        IReadOnlyList<EntityState> allowedStates,
        IReadOnlyList<IProperty> writableProperties,
        IReadOnlyDictionary<IProperty, object?> expectedValues
    )
        : this(
            entry,
            allowedStates,
            writableProperties,
            expectedValues ?? throw new ArgumentNullException(nameof(expectedValues)),
            true) { }

    /// <summary>Freezes values from the certified source selection of this actual model's capture index.</summary>
    internal GraphHostProofEntryAdmission(
        IUpdateEntry entry,
        IReadOnlyList<EntityState> allowedStates,
        IReadOnlyList<IProperty> writableProperties,
        IReadOnlyDictionary<IProperty, object?> expectedValues,
        GraphHostProofModelIndex index
    )
        : this(
            entry,
            allowedStates,
            writableProperties,
            expectedValues ?? throw new ArgumentNullException(nameof(expectedValues)),
            true,
            index) { }

    private GraphHostProofEntryAdmission(
        IUpdateEntry entry,
        IReadOnlyList<EntityState> allowedStates,
        IReadOnlyList<IProperty> writableProperties,
        IReadOnlyDictionary<IProperty, object?>? expectedValues,
        bool frozen,
        GraphHostProofModelIndex? index = null
    )
    {
        Entry = entry;
        _entityType = entry.EntityType;
        _shared = entry.SharedIdentityEntry;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _states = allowedStates.ToArray();
        _writes = new HashSet<IProperty>(writableProperties, ReferenceEqualityComparer.Instance);

        if (frozen)
        {
            var model = entry.Context.Model;
            var modelIndex = GraphModelMapping.GetHostProofIndex(model);

            if (index is not null
                && !index.BelongsTo(modelIndex, model))
            {
                throw GraphHostProofSavePlan.Invalid("Frozen source admission requires this actual model's index.");
            }

            var selection = (index ?? modelIndex).Find(entry.EntityType);

            if (!ReferenceEquals(entry.EntityType.Model, model)
                || selection is null
                || expectedValues is null)
            {
                throw GraphHostProofSavePlan.Invalid("Frozen admission requires this actual selected entry mapping.");
            }

            foreach (var pair in expectedValues)
            {
                if (!_writes.Contains(pair.Key)
                    || _expected.ContainsKey(pair.Key))
                {
                    throw GraphHostProofSavePlan.Invalid("Frozen admission has a foreign or duplicate selected slot.");
                }

                var comparer = SelectedComparer(selection, pair.Key);
                _expected.Add(pair.Key, GraphHostProofValueSnapshots.Snapshot(comparer, pair.Value));
            }

            if (_expected.Count != _writes.Count)
            {
                throw GraphHostProofSavePlan.Invalid("Frozen admission omits a selected writable slot.");
            }
        }
        else
        {
            foreach (var property in _writes)
            {
                _expected.Add(
                    property,
                    GraphHostProofValueSnapshots.Snapshot(
                        property,
                        entry.GetCurrentValue(property)));
            }
        }

        if (_states.Length == 0
            || _states.Any(state => !Enum.IsDefined(state)))
        {
            throw GraphHostProofSavePlan.Invalid("A prepared entry needs explicit valid allowed states.");
        }
    }

    /// <summary>Gets the actual entry reference; another entry with equal CLR keys is not interchangeable.</summary>
    internal IUpdateEntry Entry { get; }

    private static ValueComparer SelectedComparer(
        GraphHostProofEntitySelection selection,
        IProperty property
    )
    {
        // WHY: Keep ordered index access to resolve the first exact selected property identity.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < selection.Properties.Count; index++)
        {
            if (ReferenceEquals(selection.Properties[index].Metadata, property))
            {
                return selection.Properties[index].SnapshotComparer;
            }
        }

        throw GraphHostProofSavePlan.Invalid("Frozen admission must use an exact selected property reference.");
    }

    /// <summary>Checks state, sharing, write footprint and unchanged known selected values.</summary>
    internal void Check(
        GraphHostProofEntitySelection selection,
        IReadOnlyList<GraphHostProofOutputSlot> outputs
    )
    {
        if (!ReferenceEquals(Entry.EntityType, _entityType)
            || !ReferenceEquals(Entry.SharedIdentityEntry, _shared)
            || !AllowsState(Entry.EntityState))
        {
            throw GraphHostProofSavePlan.Invalid("An admitted entry's identity, sharing or state changed.");
        }

        // WHY: Keep ordered index access to validate actual EF commands and entries in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < selection.Properties.Count; index++)
        {
            var property = selection.Properties[index].Metadata;
            var writes = Entry.EntityState switch
            {
                EntityState.Added => property.GetBeforeSaveBehavior() is PropertySaveBehavior.Save
                    && !Entry.IsStoreGenerated(property),
                EntityState.Modified => Entry.IsModified(property),
                EntityState.Deleted => true,
                _ => false,
            };

            if (writes && !_writes.Contains(property))
            {
                throw GraphHostProofSavePlan.Invalid("An entry writes a selected property outside its admission.");
            }

            if (_expected.TryGetValue(property, out var expected)
                && !HasUnknownOutput(outputs, property))
            {
                var comparer = selection.Properties[index].SnapshotComparer;

                if (!comparer.Equals(expected, Entry.GetCurrentValue(property)))
                {
                    throw GraphHostProofSavePlan.Invalid(
                        "A selected preflight value changed outside its declared output.");
                }
            }
        }
    }

    private bool AllowsState(
        EntityState state
    )
    {
        // WHY: Check the frozen allowed states directly and stop at the first match.
        // ReSharper disable once LoopCanBeConvertedToQuery
        foreach (var allowedState in _states)
        {
            if (allowedState == state)
            {
                return true;
            }
        }

        return false;
    }

    private bool HasUnknownOutput(
        IReadOnlyList<GraphHostProofOutputSlot> outputs,
        IProperty property
    )
    {
        // WHY: Keep ordered index access to stop at the first matching unknown generated output.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < outputs.Count; index++)
        {
            var slot = outputs[index];

            if (ReferenceEquals(slot.Entry, Entry)
                && ReferenceEquals(slot.Selection.Metadata, property)
                && !slot.InitialValue.IsSpecified)
            {
                return true;
            }
        }

        return false;
    }
}

/// <summary>Identifies one required generated/propagated value without a CLR default-value heuristic.</summary>
internal sealed class GraphHostProofOutputSlot
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Copies known availability and validates any actual EF principal/dependent correlation.</summary>
    internal GraphHostProofOutputSlot(
        IUpdateEntry entry,
        GraphHostProofPropertySelection selection,
        GraphValue<object?> initialValue = default,
        IUpdateEntry? principal = null,
        IProperty? principalProperty = null
    )
    {
        if (principal is null != principalProperty is null)
        {
            throw GraphHostProofSavePlan.Invalid("A propagated output requires its complete principal correlation.");
        }

        if (principal is not null
            && !HasCorrelation(entry, selection.Metadata, principal, principalProperty))
        {
            throw GraphHostProofSavePlan.Invalid("Output propagation must use an actual declared EF foreign key.");
        }

        Entry = entry;
        Selection = selection;
        InitialValue = initialValue.IsSpecified
            ? GraphValue.Specified(
                GraphHostProofValueSnapshots.Snapshot(
                    selection.SnapshotComparer,
                    initialValue.Value))
            : default;

        Principal = principal;
        PrincipalProperty = principalProperty;
    }

    /// <summary>Gets the exact admitted entry receiving this value.</summary>
    internal IUpdateEntry Entry { get; }

    /// <summary>Gets the actual immutable output selection and snapshot comparer.</summary>
    internal GraphHostProofPropertySelection Selection { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Gets preflight availability, distinguishing explicit null and zero from unknown.</summary>
    internal GraphValue<object?> InitialValue { get; }

    /// <summary>Gets the actual correlated principal entry when this is a propagated value.</summary>
    internal IUpdateEntry? Principal { get; }

    /// <summary>Gets the exact declared principal property paired with the dependent slot.</summary>
    internal IProperty? PrincipalProperty { get; }

    private static bool HasCorrelation(
        IUpdateEntry entry,
        IProperty property,
        IUpdateEntry principal,
        IProperty? principalProperty
    )
    {
        foreach (var foreignKey in entry.EntityType.GetForeignKeys())
        {
            if (!foreignKey.PrincipalEntityType.IsAssignableFrom(principal.EntityType))
            {
                continue;
            }

            // WHY: Match dependent and principal property identities at the same foreign-key position.
            // ReSharper disable once LoopCanBeConvertedToQuery
            for (var index = 0; index < foreignKey.Properties.Count; index++)
            {
                if (ReferenceEquals(foreignKey.Properties[index], property)
                    && ReferenceEquals(foreignKey.PrincipalKey.Properties[index], principalProperty))
                {
                    return true;
                }
            }
        }

        return false;
    }
}

/// <summary>Requires an actual native producer; no default owner or declaration grants save permission.</summary>
internal abstract class GraphHostProofSaveOwner
{
    /// <summary>Validates the real protected frame, rental, execution, native epoch and connection.</summary>
    internal abstract void ValidateFrame(
        GraphContextRental rental,
        GraphExecutionScope execution,
        IRelationalConnection connection
    );

    /// <summary>Lends an EF child from the same already held native authority.</summary>
    internal abstract void BeginEfChild();

    /// <summary>Revokes the current child without committing or rolling back the Host transaction.</summary>
    internal abstract void EndEfChild();

    /// <summary>Forwards the first originating failure into the existing outer mutation failure owner.</summary>
    internal abstract void RecordPrimary(
        Exception primary
    );

    /// <summary>Forwards independent cleanup in observation order to that same outer failure owner.</summary>
    internal abstract void RecordCleanup(
        Exception cleanup
    );
}

/// <summary>Owns one save pass's exact binding, child borrow and provisional output storage.</summary>
internal sealed class GraphHostProofSaveAttempt : IDisposable
{
    private readonly GraphHostProofSaveOwner _owner;
    private IUpdateAdapter? _adapter;
    private bool _borrowed;
    private bool _disposed;
    private IList<IUpdateEntry>? _entries;
    private bool _executed;

    private bool _observedBatch;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private object?[]? _outputs;
    private ExceptionDispatchInfo? _primary;
    private long _reserved;

    /// <summary>Binds a real native producer to one immutable plan and the existing execution budgets.</summary>
    internal GraphHostProofSaveAttempt(
        GraphHostProofSavePlan plan,
        GraphHostProofSaveOwner owner,
        GraphExecutionScope execution
    )
    {
        ArgumentNullException.ThrowIfNull(owner);
        Plan = plan;
        _owner = owner;
        Execution = execution;
        plan.Rental.Validate();
    }

    /// <summary>Gets the closed admitted preflight envelope.</summary>
    internal GraphHostProofSavePlan Plan { get; }

    /// <summary>Gets the same execution that accounts for provisional output storage.</summary>
    internal GraphExecutionScope Execution { get; }

    /// <summary>Gets the first originating failure without replacing its object, type, stack or token.</summary>
    internal Exception? PrimaryFailure => _primary?.SourceException;

    /// <summary>Gets whether the actual capture stage completed, including a successful empty output set.</summary>
    /// <remarks>This execution fact grants no permission and does not prove persisted effects.</remarks>
    internal bool HasCapturedOutputs => _outputs is not null;

    /// <summary>Gets whether actual EF preparation exposed a batch or entered the original executor.</summary>
    /// <remarks>This observation does not prove that any command or persisted effect completed.</remarks>
    internal bool HasObservedBatch => _observedBatch || _executed;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Gets provisional outputs only after the complete capture succeeds and before disposal.</summary>
    internal IReadOnlyList<object?> CapturedOutputs => _outputs
        ?? throw new InvalidOperationException("Outputs have not been captured successfully.");

    /// <summary>Releases only this attempt's references/storage and child, never the Host transaction.</summary>
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _entries = null;
        _adapter = null;
        ReleaseOutputs();
        EndExecution();
    }

    /// <summary>Binds EF's actual write list and adapter once; no discovery substitute may replace either.</summary>
    internal void BindWriteSet(
        IList<IUpdateEntry> entries,
        IUpdateAdapter adapter
    )
    {
        Validate();

        if (_entries is not null
            && (!ReferenceEquals(_entries, entries) || !ReferenceEquals(_adapter, adapter)))
        {
            throw GraphHostProofSavePlan.Invalid("A save attempt cannot bind a different actual EF list or adapter.");
        }

        _entries = entries;
        _adapter = adapter;
        CheckEntries(entries);
    }

    /// <summary>Rechecks the same actual list after lazy native preparation may have expanded it.</summary>
    internal void CheckEntries(
        IList<IUpdateEntry> entries
    )
    {
        Validate();

        if (!ReferenceEquals(_entries, entries))
        {
            throw GraphHostProofSavePlan.Invalid("Preparation changed the actual bound write list.");
        }

        // WHY: Keep ordered index access to validate actual EF entries in their existing command order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < entries.Count; index++)
        {
            Plan.CheckEntry(entries[index]);
        }
    }

    /// <summary>Checks real batch entry identities without forcing lazy column-modification construction.</summary>
    internal void CheckBatch(
        ModificationCommandBatch batch
    )
    {
        Validate();
        RequireBound();
        _observedBatch = true;

        // WHY: Entries are public preparation facts. ColumnModifications can build lazy SQL state.
        // WHY: Keep ordered index access to validate actual EF commands and entries in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var command = 0; command < batch.ModificationCommands.Count; command++)
        {
            var entries = batch.ModificationCommands[command].Entries;

            // WHY: Keep ordered index access to validate actual EF commands and entries in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < entries.Count; index++)
            {
                Plan.CheckEntry(entries[index]);
            }
        }
    }

    /// <summary>Rejects alternate preparation or execution before EF has bound its actual list and adapter.</summary>
    internal void RequireBound()
    {
        if (_entries is null
            || _adapter is null)
        {
            throw GraphHostProofSavePlan.Invalid("An actual EF write list and adapter must be bound first.");
        }
    }

    /// <summary>Validates and lends one real native child immediately before the original executor is called.</summary>
    internal void BeforeExecute(
        IRelationalConnection connection
    )
    {
        Validate();
        RequireBound();

        if (_executed)
        {
            throw GraphHostProofSavePlan.Invalid("A prepared save pass cannot execute or replay twice.");
        }

        _owner.ValidateFrame(Plan.Rental, Execution, connection);
        _owner.BeginEfChild();
        _borrowed = true;
        _executed = true;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Reserves, resolves and snapshots all declared outputs atomically before relational reset.</summary>
    internal void CaptureOutputs()
    {
        Validate();

        if (!_executed
            || _outputs is not null)
        {
            throw GraphHostProofSavePlan.Invalid("Output capture requires one successful admitted execution.");
        }

        var count = Plan.Outputs.Count;
        Execution.Retain((long)count + 1);
        _reserved = (long)count + 1;
        object?[]? values = null;

        try
        {
            values = new object?[count];

            for (var index = 0; index < count; index++)
            {
                Execution.Checkpoint();
                var slot = Plan.Outputs[index];
                var property = slot.Selection.Metadata;
                var value = slot.Entry.GetCurrentValue(property);

                if (slot.Entry.HasTemporaryValue(property)
                    || slot.Entry.IsConceptualNull(property)
                    || (value is null && !property.IsNullable)
                    || (slot.Entry.IsStoreGenerated(property)
                        && !slot.Entry.HasStoreGeneratedValue(property)
                        && !slot.Entry.HasExplicitValue(property)
                        && !slot.InitialValue.IsSpecified))
                {
                    throw GraphHostProofSavePlan.Invalid("A required generated output is still unresolved.");
                }

                if (slot is { Principal: { } principal, PrincipalProperty: { } principalProperty }
                    && (principal.HasTemporaryValue(principalProperty)
                        || principal.IsConceptualNull(principalProperty)
                        || !property
                            .GetKeyValueComparer()
                            .Equals(value, principal.GetCurrentValue(principalProperty))))
                {
                    throw GraphHostProofSavePlan.Invalid("An output differs from its actual resolved EF principal.");
                }

                values[index] = GraphHostProofValueSnapshots.Snapshot(slot.Selection.SnapshotComparer, value);
            }

            Execution.Checkpoint();
            _outputs = values;
        }
        catch
        {
            if (values is not null)
            {
                Array.Clear(values);
            }

            ReleaseOutputs();

            throw;
        }
    }

    /// <summary>Retains and forwards only the first originating exception.</summary>
    internal void RecordPrimary(
        Exception primary
    )
    {
        if (_primary is null)
        {
            _primary = ExceptionDispatchInfo.Capture(primary);
            _owner.RecordPrimary(primary);
        }
    }

    /// <summary>Forwards independent cleanup without creating another failure ledger.</summary>
    internal void RecordCleanup(
        Exception cleanup
    ) => _owner.RecordCleanup(cleanup);

    /// <summary>Rethrows the retained original exception with its original dispatch information.</summary>
    internal void RethrowPrimary() => _primary?.Throw();

    /// <summary>Revokes a borrowed child once, clearing ownership before invoking native cleanup.</summary>
    internal void EndExecution()
    {
        if (_borrowed)
        {
            _borrowed = false;
            _owner.EndEfChild();
        }
    }

    /// <summary>Checks disposal, actual rental and the same execution's cancellation/time limits.</summary>
    internal void Validate()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        Plan.Rental.Validate();
        Execution.Checkpoint();
    }

    private void ReleaseOutputs()
    {
        if (_outputs is { } values)
        {
            Array.Clear(values);
            _outputs = null;
        }

        if (_reserved != 0)
        {
            Execution.Release(_reserved);
            _reserved = 0;
        }
    }
}
