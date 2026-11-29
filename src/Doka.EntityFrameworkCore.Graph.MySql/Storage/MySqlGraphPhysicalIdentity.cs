namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Supplies native physical-table facts to the shared complete correspondence policy.</summary>
internal static class MySqlGraphPhysicalIdentity
{
    // WHY: Native table discovery includes inheritance/fragments; retain that mechanism without copying its policy.
    private static readonly Func<IEntityType, StoreObjectIdentifier[]> s_physicalTables = NativeTables;

    /// <summary>Gets the cached qualified table selector used by the shared correspondence policies.</summary>
    internal static Func<IEntityType, StoreObjectIdentifier[]> TableSelector => s_physicalTables;

    /// <summary>Returns native equality over every actual primary coordinate, or false for different tables.</summary>
    internal static Expression Same(
        GraphSourceDescriptor first,
        Expression left,
        GraphSourceDescriptor second,
        Expression right
    ) => GraphRelationalPhysicalIdentity.Same(first, left, second, right, s_physicalTables);

    /// <summary>Resolves actual mapped counterpart columns once, never by canonical key or CLR member name.</summary>
    internal static IReadOnlyList<(IProperty First, IProperty Second)>? Correspondence(
        GraphSourceDescriptor first,
        GraphSourceDescriptor second
    ) => GraphRelationalPhysicalIdentity.Correspondence(first, second, s_physicalTables);

    private static StoreObjectIdentifier[] NativeTables(
        IEntityType metadata
    ) => MySqlGraphIdentityFacts
        .PhysicalTables(metadata)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();
}
