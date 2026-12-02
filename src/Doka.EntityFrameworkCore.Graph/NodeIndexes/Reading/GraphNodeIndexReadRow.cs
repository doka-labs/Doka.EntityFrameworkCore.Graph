namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Transfers one detached canonical identity and its exclusively owned index scalar arrays.</summary>
/// <typeparam name="TNodeKey">The complete canonical node key.</typeparam>
[UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
internal sealed class GraphNodeIndexReadRow<TNodeKey>
    where TNodeKey : notnull
{
    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal GraphNodeIndexReadRow(
        TNodeKey key,
        int sourceOrdinal,
        double[] coordinates,
        object?[] sortValues,
        int nativeClaims
    )
    {
        Key = key;
        SourceOrdinal = sourceOrdinal;
        Coordinates = coordinates;
        SortValues = sortValues;
        NativeClaims = nativeClaims;
    }

    internal TNodeKey Key { get; private set; }
    internal int SourceOrdinal { get; }

    internal double[] Coordinates { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal object?[] SortValues { get; }

    /// <summary>Gets native absent, unique or ambiguous physical identity qualification before publication.</summary>
    internal int NativeClaims { get; }

    /// <summary>Replaces the raw shaper key once, before exclusive ownership passes to the consumer.</summary>
    internal void CaptureKey(
        TNodeKey key
    ) => Key = key;
}
