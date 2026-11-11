namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Shares repeated fixed SQL shapes without changing runtime-culture probes.</summary>
internal static partial class GraphNativeSqlPatterns
{
    /// <summary>Recognizes a delimited derived-source alias.</summary>
    [GeneratedRegex(@"\bAS `D[0-9]+`")]
    internal static partial Regex DerivedAlias();

    /// <summary>Captures the exact delimited temporary-table address.</summary>
    [GeneratedRegex(@"^CREATE TEMPORARY TABLE (?<table>`[^`]+`)")]
    internal static partial Regex TemporaryTable();

    /// <summary>Recognizes the exact native edge source after a join or from keyword.</summary>
    [GeneratedRegex(@"\b(?:FROM|JOIN)\s+`NativeEdges`(?:\s|$)", RegexOptions.CultureInvariant)]
    internal static partial Regex NativeEdgeSource();
}
