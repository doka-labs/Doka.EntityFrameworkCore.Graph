namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Detaches known mutable proof scalars after applying their actual mapped comparer.</summary>
internal static class GraphHostProofValueSnapshots
{
    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Captures a mapped value without changing the Host's comparison or conversion semantics.</summary>
    internal static object? Snapshot(
        IProperty property,
        object? value
    ) => Snapshot(
        property.GetValueComparer()

        // WHY: IReadOnlyProperty.GetValueComparer documents null when no comparer is set; the non-null
        // IProperty annotation alone does not prove a comparer at runtime.
        // ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract
        ?? property.GetTypeMapping()
            .Comparer,
        value);

    // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
    // object.
    /// <summary>Captures a comparer value and independently owns a same-reference binary result.</summary>
    internal static object? Snapshot(
        ValueComparer comparer,
        object? value
    )
    {
        var snapshot = comparer.Snapshot(value);

        // WHY: A Host comparer may deliberately use reference snapshots. A retained proof must still
        // own its binary bytes independently of mutable tracker values and command parameters.
        if (snapshot is byte[] binary
            && ReferenceEquals(snapshot, value))
        {
            return binary.Clone();
        }

        return snapshot;
    }
}
