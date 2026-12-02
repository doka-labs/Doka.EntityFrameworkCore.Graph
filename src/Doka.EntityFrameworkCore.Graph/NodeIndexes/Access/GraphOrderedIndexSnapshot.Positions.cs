namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphOrderedIndexSnapshot<TGraphKey, TNodeKey, TSortKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
{
    private string PositionBinding(
        Selection selection
    ) => GraphQueryFingerprint.CreateKeyBinding(
    [
        _binding.PositionBinding(Generation),
        selection.Reverse,
        selection.Lower is not null,
        selection.LowerInclusive,
        BoundBinding(selection.Lower),
        selection.Upper is not null,
        selection.UpperInclusive,
        BoundBinding(selection.Upper),
        selection.AnchorOrdinal,
    ]);

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    private string? BoundBinding(
        object?[]? values
    )
    {
        if (values is null)
        {
            return null;
        }

        var components = SortKey.Components;
        var providerValues = new object?[values.Length];

        // WHY: Serialize only qualified provider scalars; custom CLR sort-key objects never enter page positions.
        for (var index = 0; index < values.Length; index++)
        {
            var value = values[index];
            providerValues[index] = value is not null && components[index].Converter is { } converter
                ? converter.ConvertToProvider(value)
                : value;
        }

        return GraphQueryFingerprint.CreateKeyBinding(providerValues);
    }
}
