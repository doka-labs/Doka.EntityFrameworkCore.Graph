namespace Doka.EntityFrameworkCore.Graph;

// WHY: This type exchanges mapped column values, which carry the CLR types of different EF Core properties; EF Core and
// ADO.NET accept them only as object.
/// <summary>Retains exact preflight entry, sharing, state and selected write-property identities.</summary>
internal sealed class GraphHostProofEntryAdmission
{
    private readonly IEntityType _entityType;
    private readonly Dictionary<IProperty, object?> _expected;
    private readonly IUpdateEntry? _shared;
    private readonly EntityState[] _states;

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

    /// <summary>Adopts an independent copy of the exact selected slots from the frozen entry.</summary>
    internal GraphHostProofEntryAdmission(
        GraphHostMutationPlan.EntrySnapshot snapshot,
        GraphHostProofModelIndex index
    )
    {
        Entry = snapshot.Entry;
        _expected = snapshot.CopyExpectedValues();
        _entityType = Entry.EntityType;
        _shared = Entry.SharedIdentityEntry;
        _states = [snapshot.State];
        var selection = RequireSelection(Entry, index);

        if (!ReferenceEquals(snapshot.Properties, selection.Coordinates)
            || !Enum.IsDefined(snapshot.State))
        {
            throw GraphHostProofSavePlan.Invalid("The entry has no matching frozen selection and state.");
        }

        // WHY: The snapshot created this private map in selection order, rejecting duplicate
        // identities. Preserve the independent comparer snapshot without copying the map again.
        // The indexable selection list follows the loop rule for collections that are not arrays.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var position = 0; position < selection.Properties.Count; position++)
        {
            var selected = selection.Properties[position];
            _expected[selected.Metadata] = GraphHostProofValueSnapshots.Snapshot(
                selected.SnapshotComparer,
                _expected[selected.Metadata]);
        }
    }

    private GraphHostProofEntryAdmission(
        IUpdateEntry entry,
        IReadOnlyList<EntityState> allowedStates,
        IReadOnlyList<IProperty> writableProperties,
        IReadOnlyDictionary<IProperty, object?>? expectedValues,
        bool frozen
    )
    {
        Entry = entry;
        _entityType = entry.EntityType;
        _shared = entry.SharedIdentityEntry;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        _states = allowedStates.ToArray();
        var writes = new HashSet<IProperty>(writableProperties, ReferenceEqualityComparer.Instance);

        _expected = new Dictionary<IProperty, object?>(writes.Count, ReferenceEqualityComparer.Instance);

        if (frozen && expectedValues is not null)
        {
            var selection = RequireSelection(entry, null);

            foreach (var pair in expectedValues)
            {
                if (!writes.Contains(pair.Key)
                    || _expected.ContainsKey(pair.Key))
                {
                    throw GraphHostProofSavePlan.Invalid("Frozen admission has a foreign or duplicate selected slot.");
                }

                var comparer = SelectedComparer(selection, pair.Key);
                _expected.Add(pair.Key, GraphHostProofValueSnapshots.Snapshot(comparer, pair.Value));
            }

            if (_expected.Count != writes.Count)
            {
                throw GraphHostProofSavePlan.Invalid("Frozen admission omits a selected writable slot.");
            }
        }
        else
        {
            foreach (var property in writes)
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

    private static GraphHostProofEntitySelection RequireSelection(
        IUpdateEntry entry,
        GraphHostProofModelIndex? index
    )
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
            || selection is null)
        {
            throw GraphHostProofSavePlan.Invalid("Frozen admission requires this actual selected entry mapping.");
        }

        return selection;
    }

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

            // WHY: Admission requires exact equality of the writable and expected slots.
            // One reference-keyed lookup therefore proves membership and supplies the value.
            var admitted = _expected.TryGetValue(property, out var expected);

            if (writes && !admitted)
            {
                throw GraphHostProofSavePlan.Invalid("An entry writes a selected property outside its admission.");
            }

            if (admitted && !HasUnknownOutput(outputs, property))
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
