namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns the single version-sensitive bridge to the native provider's final index-budget convention.</summary>
internal static class MySqlGraphConventionOrder
{
    /// <summary>Locates the provider boundary before Graph copies final physical key facets.</summary>
    internal static int IndexBudgetBoundary(
        ConventionSet conventions
    )
    {
        // WHY: Doka exposes no public convention type or ordering marker for this stage.
        // Keep its pinned identity in one integration owner, without replacing its native work.
        return conventions.ModelFinalizingConventions.FindIndex(convention => StringComparer.Ordinal.Equals(
            convention.GetType()
                .FullName,
            "Doka.EntityFrameworkCore.MySql.MySqlIndexLengthConvention"));
    }
}
