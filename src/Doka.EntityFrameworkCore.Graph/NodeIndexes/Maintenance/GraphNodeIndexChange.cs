namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one finite impact and resolves domain values from frozen inputs or captured Host outputs.</summary>
internal sealed record GraphNodeIndexChange(
    GraphNodeIndexDescriptor Index,
    GraphHostAdjacencyBinding Binding,
    GraphHostMutationPlan.EntrySnapshot Entry
)
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal object?[] ReadDomain(
        bool original,
        GraphHostProofSaveAttempt? attempt = null
    )
    {
        var key = Binding.Source.GraphKey
            ?? (Binding.Source.Kind is GraphSourceKind.Instance
                ? Binding.Source.Key
                : null);

        if (key is null)
        {
            return Binding.Definition.FixedInstanceKey is { } fixedKey
                ? [fixedKey.UntypedValue]
                : throw GraphHostProofSavePlan.Invalid(
                    "An inherited live index domain requires its existing native owner resolution.");
        }

        var values = new object?[key.Components.Count];

        // WHY: Canonical domain components must retain their declared order and actual writer aliases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];

            if (component.Property is not { } property)
            {
                values[index] = component.Literal!.Value;

                continue;
            }

            var actual = Binding.Properties[property.Metadata];

            if (!original
                && Entry.IsUnknown(actual)
                && attempt is null)
            {
                throw GraphHostProofSavePlan.Invalid("A live index domain requires captured generated Host outputs.");
            }

            values[index] = !original && attempt is not null
                ? Entry.FinalValue(actual, attempt)
                : Entry.Value(actual, original);
        }

        return values;
    }
}
