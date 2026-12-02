namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Reads selected physical witnesses without requiring canonical-key extraction.</summary>
internal interface IGraphAdjacencyWitnessValues
{
    /// <summary>Resolves a selected witness to this target role without inventing absent columns.</summary>
    IProperty? WitnessColumn(
        IProperty selected
    );

    /// <summary>Reads a physical principal through its already qualified native representation.</summary>
    object? PrincipalValue(
        IProperty property,
        StoreObjectIdentifier table
    );
}
