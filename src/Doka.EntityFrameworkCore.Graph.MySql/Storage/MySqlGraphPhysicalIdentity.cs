namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns complete mapped physical locator correspondence for native identity comparisons.</summary>
internal static class MySqlGraphPhysicalIdentity
{
    /// <summary>Returns native equality over every actual primary coordinate, or false for different tables.</summary>
    internal static Expression Same(
        GraphSourceDescriptor first,
        Expression left,
        GraphSourceDescriptor second,
        Expression right
    )
    {
        var correspondence = Correspondence(first, second);

        if (correspondence is null)
        {
            return Expression.Constant(false);
        }

        Expression same = Expression.Constant(true);

        // WHY: Same folds correspondence operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < correspondence.Count; index++)
        {
            var pair = correspondence[index];
            same = Expression.AndAlso(
                same,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(left, pair.First),
                    MySqlGraphProjection.Property(right, pair.Second)));
        }

        return same;
    }

    /// <summary>Resolves actual mapped counterpart columns once, never by canonical key or CLR member name.</summary>
    internal static IReadOnlyList<(IProperty First, IProperty Second)>? Correspondence(
        GraphSourceDescriptor first,
        GraphSourceDescriptor second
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

        var firstTables = MySqlGraphIdentityFacts
            .PhysicalTables(first.Metadata)
            .ToArray();

        var secondTables = MySqlGraphIdentityFacts
            .PhysicalTables(second.Metadata)
            .ToArray();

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

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);
}
