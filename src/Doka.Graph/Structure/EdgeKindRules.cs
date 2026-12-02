namespace Doka.Graph;

/// <summary>Owns structural edge-kind validation for rules and reference construction.</summary>
internal static class EdgeKindRules
{
    /// <summary>Reports whether a numeric enum value names a supported structural kind.</summary>
    internal static bool IsDefined(
        EdgeKind kind
    ) => kind is EdgeKind.Directed or EdgeKind.Undirected;

    /// <summary>Rejects unknown structural kinds without conflating them with graph-specific rejection.</summary>
    internal static void Validate(
        EdgeKind kind,
        string parameterName
    )
    {
        if (!IsDefined(kind))
        {
            throw new ArgumentOutOfRangeException(parameterName);
        }
    }
}
