using System.Collections;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reserves the complete raw/prepared upper bound before each group record is buffered.</summary>
internal sealed class GraphRetainedValueBuffer<T> : IDisposable, IReadOnlyList<T>
{
    private readonly GraphExecutionScope _execution;
    private readonly List<T> _values = [];
    private readonly int _weight;
    private bool _disposed;

    internal GraphRetainedValueBuffer(
        GraphExecutionScope execution,
        int weight
    )
    {
        execution.Retain(1);
        _execution = execution;
        _weight = weight;
    }

    internal ReadOnlySpan<T> Span => CollectionsMarshal.AsSpan(_values);

    /// <inheritdoc />
    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _execution.Release(checked(1L + (long)_weight * _values.Count));
        _values.Clear();
    }

    /// <inheritdoc />
    public int Count => _values.Count;

    /// <inheritdoc />
    public T this[
        int index
    ] => _values[index];

    /// <inheritdoc />
    public IEnumerator<T> GetEnumerator() => _values.GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    internal void Add(
        T value
    )
    {
        _execution.Retain(_weight);

        try
        {
            _values.Add(value);
        }
        catch
        {
            _execution.Release(_weight);

            throw;
        }
    }
}
