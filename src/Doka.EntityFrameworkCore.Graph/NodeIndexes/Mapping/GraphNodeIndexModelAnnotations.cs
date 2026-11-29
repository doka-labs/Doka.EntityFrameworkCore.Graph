namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Publishes actual configured sort-key types without resolving manifest-controlled CLR names.</summary>
internal static class GraphNodeIndexModelAnnotations
{
    internal const string InventoryPrefix = "Doka:Graph:NodeIndexInventory:";
    internal const string TypePrefix = "Doka:Graph:NodeIndexTypes:";

    internal static string InventoryName(
        int accessOrdinal
    ) => InventoryPrefix + accessOrdinal.ToString(CultureInfo.InvariantCulture);

    internal static string TypeName(
        int accessOrdinal,
        int indexOrdinal
    ) => TypePrefix
        + accessOrdinal.ToString(CultureInfo.InvariantCulture)
        + ":"
        + indexOrdinal.ToString(CultureInfo.InvariantCulture);

    internal static void Stage(
        IMutableModel model,
        IReadOnlyList<GraphModelDescriptor> descriptors
    )
    {
        foreach (var name in model
            .GetAnnotations()
            .Where(annotation => annotation.Name.StartsWith(InventoryPrefix, StringComparison.Ordinal)
                || annotation.Name.StartsWith(TypePrefix, StringComparison.Ordinal))
            .Select(annotation => annotation.Name)
            .ToArray())
        {
            model.RemoveAnnotation(name);
        }

        // WHY: Scalar Type annotations let EF generate typeof expressions and namespaces from actual types.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var accessOrdinal = 0; accessOrdinal < descriptors.Count; accessOrdinal++)
        {
            var indexes = descriptors[accessOrdinal].NodeIndexes;

            if (indexes.Count == 0)
            {
                continue;
            }

            model.SetAnnotation(
                InventoryName(accessOrdinal),
                JsonSerializer.Serialize(
                    indexes
                        .Select(index => index.Name)
                        .ToArray()));

            // WHY: Match each actual key type to its stable index ordinal within the access inventory.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var indexOrdinal = 0; indexOrdinal < indexes.Count; indexOrdinal++)
            {
                if (indexes[indexOrdinal].SortKeyType is { } keyType)
                {
                    model.SetAnnotation(TypeName(accessOrdinal, indexOrdinal), keyType);
                }
            }
        }
    }
}
