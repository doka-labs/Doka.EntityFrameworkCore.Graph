namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves an explicit unknown, estimated or exact nonnegative maintenance count.</summary>
[PublicAPI]
public sealed class GraphCount
{
    private GraphCount(
        GraphCountAccuracy accuracy,
        long? value
    )
    {
        Accuracy = accuracy;
        Value = value;
    }

    /// <summary>Gets the count's stated accuracy.</summary>
    public GraphCountAccuracy Accuracy { get; }

    /// <summary>Gets the nonnegative count, or null when no count was determined.</summary>
    public long? Value { get; }

    internal static GraphCount Unknown { get; } = new(GraphCountAccuracy.Unknown, null);

    internal static GraphCount Exact(
        long value
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(value);

        return new GraphCount(GraphCountAccuracy.Exact, value);
    }
}
