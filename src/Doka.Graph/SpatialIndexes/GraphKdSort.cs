namespace Doka.Graph;

/// <summary>Sorts owned spatial buffers without wrapping graph budget or cancellation failures.</summary>
internal static class GraphKdSort
{
    internal static void Sort<T>(
        Span<T> values,
        Comparison<T> comparison,
        GraphExecutionScope execution
    )
    {
        execution.Checkpoint();

        // WHY: In-place heapsort bounds working storage and lets original comparer/cancellation failures escape.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parent = values.Length / 2 - 1; parent >= 0; parent--)
        {
            Sink(values, parent, values.Length, comparison, execution);
        }

        // WHY: Extracting the maximum fixes one final element without a temporary copy of all records.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var end = values.Length - 1; end > 0; end--)
        {
            (values[0], values[end]) = (values[end], values[0]);
            Sink(values, 0, end, comparison, execution);
        }
    }

    private static void Sink<T>(
        Span<T> values,
        int current,
        int count,
        Comparison<T> comparison,
        GraphExecutionScope execution
    )
    {
        while (current < count / 2)
        {
            execution.AcquireTransition();
            var child = checked(current * 2 + 1);

            if (child + 1 < count
                && comparison(values[child + 1], values[child]) > 0)
            {
                child++;
            }

            if (comparison(values[current], values[child]) >= 0)
            {
                return;
            }

            (values[current], values[child]) = (values[child], values[current]);
            current = child;
        }
    }
}
