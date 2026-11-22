namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Pairs captured index data with explicitly resolved current Host data.</summary>
/// <typeparam name="TIndexValue">The captured index result type.</typeparam>
/// <typeparam name="TCurrent">The requested current projection or Host entity type.</typeparam>
/// <remarks>Omission means no visible current node; a specified null is a successful projection.</remarks>
[PublicAPI]
public readonly struct GraphNodeIndexResolution<TIndexValue, TCurrent>
{
    internal GraphNodeIndexResolution(
        TIndexValue indexValue,
        GraphValue<TCurrent> current
    )
    {
        IndexValue = indexValue;
        Current = current;
    }

    /// <summary>Gets the captured index value, including its original reference and indexed values.</summary>
    public TIndexValue IndexValue { get; }

    /// <summary>Gets the explicit current result; omission remains distinct from a projected null.</summary>
    public GraphValue<TCurrent> Current { get; }
}
