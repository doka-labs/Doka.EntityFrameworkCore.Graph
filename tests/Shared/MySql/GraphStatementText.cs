namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Reads a dispatched Graph statement without the setting that frees its sort key length.</summary>
internal static class GraphStatementText
{
    private const string Setting = "max_sort_length=65535";

    /// <summary>Returns the statement itself; another setting of the same statement stays in front of it.</summary>
    internal static string WithoutSortSetting(
        string statement
    ) => statement

        // WHY: Assertions and plans concern the statement. The setting changes neither its access path nor its rows,
        // and the sort length tests observe its effect on real results.
        .Replace("-- doka-graph-exact-sort\n\n", string.Empty, StringComparison.Ordinal)
        .Replace($"SET STATEMENT {Setting} FOR ", string.Empty, StringComparison.Ordinal)
        .Replace($", {Setting} FOR ", " FOR ", StringComparison.Ordinal)
        .Replace($" /*+ SET_VAR({Setting}) */", string.Empty, StringComparison.Ordinal);
}
