using System.Collections;

namespace Doka.Graph;

/// <summary>Owns already produced set values and distinguishes a complete set from an exploratory subset.</summary>
/// <typeparam name="T">The requested owned output value type.</typeparam>
public sealed class GraphSetExploration<T> : IReadOnlyList<T>
{
    private readonly List<T> _values;

    /// <summary>Takes sole ownership of the existing output buffer without copying it after a budget stop.</summary>
    internal GraphSetExploration(
        List<T> values,
        GraphStopReason stopReason
    )
    {
        _values = values;
        StopReason = stopReason;
    }

    /// <summary>Gets whether all requested values were proved or which budget stopped enumeration.</summary>
    public GraphStopReason StopReason { get; }

    /// <summary>Gets whether the requested set is complete.</summary>
    public bool IsComplete => StopReason is GraphStopReason.Completed;

    /// <summary>Gets the number of owned values already produced.</summary>
    public int Count => _values.Count;

    /// <summary>Gets a stable value produced before completion or the explicit stop.</summary>
    public T this[
        int index
    ] => _values[index];

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => _values.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => _values.GetEnumerator();
}
