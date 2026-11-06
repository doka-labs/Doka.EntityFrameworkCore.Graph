namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Compares declared private lookups against independently read complete native index rows.</summary>
internal static class GraphRelationalLookupInventory
{
    /// <summary>Requires exactly the declared nonunique lookup keys; native primary ownership is separate.</summary>
    internal static void Require(
        IEntityType row,
        IReadOnlyList<(string Name, int Ordinal, string Column, bool Qualified)> observed
    )
    {
        var table = StoreObjectIdentifier.Table(row.GetTableName()!, row.GetSchema());
        var expected = row
            .GetIndexes()
            .ToDictionary(
                index => index.GetDatabaseName()!,
                index => index
                    .Properties
                    .Select(property => property.GetColumnName(table)!)
                    .ToArray(),
                StringComparer.Ordinal);

        var actual = observed
            .GroupBy(part => part.Name, StringComparer.Ordinal)
            .ToArray();

        if (actual.Length != expected.Count)
        {
            throw Invalid();
        }

        foreach (var index in actual)
        {
            var parts = index
                .OrderBy(part => part.Ordinal)
                .ToArray();

            if (!expected.TryGetValue(index.Key, out var columns)
                || parts.Length != columns.Length
                || parts
                    .Where((part, ordinal) => !part.Qualified
                        || part.Ordinal != ordinal
                        || part.Column != columns[ordinal])
                    .Any())
            {
                throw Invalid();
            }
        }
    }

    internal static GraphQueryException Invalid() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "The actual installed private lookup index inventory is not complete, full-value and qualified.");
}
