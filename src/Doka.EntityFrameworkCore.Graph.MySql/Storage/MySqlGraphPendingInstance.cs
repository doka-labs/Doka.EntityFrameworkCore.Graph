namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Proves that the same frozen genuine Host save inserts an exactly addressed instance owner.</summary>
internal sealed class MySqlGraphPendingInstance
{
    private readonly GraphHostMutationPlan.EntrySnapshot _entry;
    private readonly GraphInstanceKey _graphKey;
    private readonly GraphHostMutationPlan _plan;
    private readonly GraphHostAdjacencyBinding _selected;

    private MySqlGraphPendingInstance(
        GraphHostMutationPlan plan,
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected,
        GraphInstanceKey graphKey
    )
    {
        _plan = plan;
        _entry = entry;
        _selected = selected;
        _graphKey = graphKey;
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static MySqlGraphPendingInstance? Capture(
        GraphHostMutationPlan plan,
        GraphBinding binding,
        GraphInstanceKey graphKey
    )
    {
        plan.Validate();

        // WHY: Only an actual Added instance entry in this already frozen plan can prove future existence.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < plan.Entries.Count; index++)
        {
            var entry = plan.Entries[index];

            if (entry.State is not EntityState.Added)
            {
                continue;
            }

            // WHY: Read the captured actual aliases, not the live tracker values or a caller-supplied key claim.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var bindingIndex = 0; bindingIndex < entry.AdjacencyBindings.Count; bindingIndex++)
            {
                var selected = entry.AdjacencyBindings[bindingIndex];

                var key = selected.Source.GraphKey ?? selected.Source.Key;

                if (!ReferenceEquals(selected.Definition, binding.Descriptor)
                    || selected.Source.Kind is not GraphSourceKind.Instance
                    || key is null)
                {
                    continue;
                }

                var components = new object?[key.Components.Count];
                var known = true;

                // WHY: Unknown generated owner keys cannot authorize an arbitrary before-save graph domain.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var componentIndex = 0; componentIndex < components.Length; componentIndex++)
                {
                    var component = key.Components[componentIndex];

                    if (component.Property is not { } property)
                    {
                        components[componentIndex] = component.Literal!.Value;

                        continue;
                    }

                    if (!selected.Properties.TryGetValue(property.Metadata, out var actual)
                        || entry.IsUnknown(actual))
                    {
                        known = false;

                        break;
                    }

                    components[componentIndex] = entry.Value(actual, original: false);
                }

                if (!known)
                {
                    continue;
                }

                var canonical = GraphInstanceKey.FromTracked(
                    binding.Descriptor.GraphKeyType,
                    MySqlGraphHostProofStore.ComposeDomain(key, components));

                if (binding.ReferenceProvider.HasExactGraphKeyMatch(binding.Descriptor, canonical, graphKey))
                {
                    return new MySqlGraphPendingInstance(plan, entry, selected, canonical);
                }
            }
        }

        return null;
    }

    internal void Validate(
        GraphBinding binding,
        GraphInstanceKey graphKey
    )
    {
        _plan.Validate();

        if (!ReferenceEquals(_plan.Rental.Context, binding.Context)
            || !_plan.Entries.Contains(_entry)
            || !_entry.AdjacencyBindings.Contains(_selected)
            || _entry.State is not EntityState.Added
            || _selected.Source.Kind is not GraphSourceKind.Instance
            || !ReferenceEquals(_selected.Definition, binding.Descriptor)
            || !binding.ReferenceProvider.HasExactGraphKeyMatch(binding.Descriptor, _graphKey, graphKey))
        {
            throw new InvalidOperationException(
                "Pending instance authority requires its exact frozen Host entry/domain.");
        }
    }
}
