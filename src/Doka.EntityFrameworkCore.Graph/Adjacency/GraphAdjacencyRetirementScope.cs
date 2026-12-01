namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names the dependent population retired inside an already acquired write boundary.</summary>
internal enum GraphAdjacencyRetirementScope
{
    /// <summary>Release orientations and original owners/maps before node retirement.</summary>
    OriginalDependencies,

    /// <summary>Clear rows while retaining generations and their scope.</summary>
    DerivedRows,

    /// <summary>Remove derived rows and the addressed nonactive generation.</summary>
    Generation,

    /// <summary>Withdraw lifetime fences and retire the entire derived scope.</summary>
    Instance,
}
