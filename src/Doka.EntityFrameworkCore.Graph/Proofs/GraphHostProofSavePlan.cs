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
