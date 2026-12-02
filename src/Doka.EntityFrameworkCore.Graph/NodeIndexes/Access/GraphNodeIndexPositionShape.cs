namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares the fixed ordinal position schema independently of the index result type.</summary>
internal static class GraphNodeIndexPositionShape
{
    // WHY: Both codecs consume this array read-only, avoiding one identical allocation per result type.
    /// <summary>Contains the single ordinal component required by import and validation.</summary>
    internal static readonly Type[] Types = [typeof(long)];
}
