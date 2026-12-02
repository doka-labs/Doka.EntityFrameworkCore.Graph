namespace Doka.EntityFrameworkCore.Graph;

// WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
// exchange them as object.
/// <summary>Reads captured row coordinates while retaining backend codec and mapping authority.</summary>
internal interface IGraphAdjacencyRowValues : IGraphAdjacencyColumnValues, IGraphAdjacencyWitnessValues
{
    /// <summary>Finds an optional coordinate in the actual target role.</summary>
    IProperty? FindProperty(
        string name
    );

    /// <summary>Extracts canonical components only when logical or missing witness coordinates require them.</summary>
    object?[] CanonicalValues();
}
