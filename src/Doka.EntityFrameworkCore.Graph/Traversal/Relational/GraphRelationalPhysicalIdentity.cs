namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Resolves overlapping source aliases using complete mapped physical correspondence.</summary>
internal static class GraphRelationalPhysicalIdentity
{
    // WHY: Cache one noncapturing selector; provider-specific table discovery stays outside shared identity policy.
    private static readonly Func<IEntityType, StoreObjectIdentifier[]> s_physicalTables = MappedTables;

    /// <summary>Gets the cached qualified table selector used by the shared correspondence policies.</summary>
    internal static Func<IEntityType, StoreObjectIdentifier[]> TableSelector => s_physicalTables;

    /// <summary>Returns native equality over every actual primary coordinate, or false for different tables.</summary>
    internal static Expression Same(
        GraphSourceDescriptor first,
        Expression left,
        GraphSourceDescriptor second,
        Expression right
    ) => Same(first, left, second, right, s_physicalTables);

    /// <summary>Compares complete physical locators using the caller's qualified native table discovery.</summary>
    /// <param name="first">The first actual source.</param>
    /// <param name="left">Its qualified row expression.</param>
    /// <param name="second">The second actual source.</param>
    /// <param name="right">Its qualified row expression.</param>
    /// <param name="physicalTables">Qualified table discovery, invoked only when source metadata differs.</param>
    /// <returns>Native primary-coordinate equality, or false when the selected physical tables differ.</returns>
    internal static Expression Same(
        GraphSourceDescriptor first,
        Expression left,
        GraphSourceDescriptor second,
        Expression right,
        Func<IEntityType, StoreObjectIdentifier[]> physicalTables
    )
    {
        var correspondence = Correspondence(first, second, physicalTables);

        if (correspondence is null)
        {
            return Expression.Constant(false);
        }

        Expression same = Expression.Constant(true);

        // WHY: Compose native equality by correspondence index while preserving the left-associated expression shape.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            same = Expression.AndAlso(
                same,
                GraphRelationalProjection.Equal(
                    GraphRelationalProjection.Property(left, pair.First),
                    GraphRelationalProjection.Property(right, pair.Second)));
        }

        return same;
    }

    /// <summary>Resolves actual mapped counterpart columns once, never by canonical key or CLR member name.</summary>
    internal static IReadOnlyList<(IProperty First, IProperty Second)>? Correspondence(
        GraphSourceDescriptor first,
        GraphSourceDescriptor second
    ) => Correspondence(first, second, s_physicalTables);

    /// <summary>Resolves complete primary correspondence from the caller's qualified physical table facts.</summary>
    /// <param name="first">The first actual source.</param>
    /// <param name="second">The second actual source.</param>
    /// <param name="physicalTables">Qualified table discovery, invoked only when source metadata differs.</param>
    /// <returns>Actual property pairs, or null when the selected physical tables differ.</returns>
    internal static IReadOnlyList<(IProperty First, IProperty Second)>? Correspondence(
        GraphSourceDescriptor first,
        GraphSourceDescriptor second,
        Func<IEntityType, StoreObjectIdentifier[]> physicalTables
    )
    {
        var firstKey = first.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Unqualified("A native physical principal has no complete primary locator.");

        var secondKey = second.Metadata.FindPrimaryKey()
                ?.Properties
            ?? throw Unqualified("A native physical principal has no complete primary locator.");

        if (ReferenceEquals(first.Metadata, second.Metadata))
        {
            return firstKey
                .Select(property => (First: property, Second: property))
                .ToArray();
        }

        // WHY: Equal metadata already returned above; never enumerate provider tables for that common fast path.
        var firstTables = physicalTables(first.Metadata);
        var secondTables = physicalTables(second.Metadata);

        if (firstTables.Length != 1
            || secondTables.Length != 1)
        {
            throw Unqualified("Cross-source physical aliases need one qualified complete native table correspondence.");
        }

        var store = firstTables[0];

        if (store != secondTables[0])
        {
            return null;
        }

        if (firstKey.Count != secondKey.Count)
        {
            throw Unqualified("Physical aliases have incompatible complete primary-coordinate counts.");
        }

        var result = new (IProperty First, IProperty Second)[firstKey.Count];

        for (var index = 0; index < result.Length; index++)
        {
            var property = firstKey[index];
            var column = property.GetColumnName(store)
                ?? throw Unqualified("A physical primary coordinate has no native column.");

            var candidates = secondKey
                .Where(candidate => candidate.GetColumnName(store) == column)
                .ToArray();

            if (candidates.Length != 1
                || candidates[0].ClrType != property.ClrType
                || property.IsNullable
                || candidates[0].IsNullable)
            {
                throw Unqualified("A physical alias has no complete compatible native primary counterpart.");
            }

            result[index] = (property, candidates[0]);
        }

        return result;
    }

    private static StoreObjectIdentifier[] MappedTables(
        IEntityType metadata
    ) => metadata
        .GetTableMappings()
        .Select(mapping => StoreObjectIdentifier.Table(mapping.Table.Name, mapping.Table.Schema))
        .Distinct()

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
