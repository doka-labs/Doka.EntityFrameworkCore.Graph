namespace Doka.Graph;

/// <summary>Owns bounded finite recurrence ranges under the common projection ownership protocol.</summary>
internal sealed class GraphWindowBatch : GraphProjectionBatch<GraphTickRange>
{
    /// <summary>Reserves batch administration before allocating its bounded empty backing capacity.</summary>
    internal GraphWindowBatch(
        GraphExecutionScope execution,
        int capacity
    ) : base(execution, capacity) { }

    /// <summary>Reserves before finite-range construction and compensates failed validation.</summary>
    internal void Append(
        long startInclusive,
        long endExclusive
    )
    {
        ReserveRow();

        try
        {
            if (startInclusive == endExclusive)
            {
                throw new ArgumentException("A projected recurrence range must be positive.");
            }

            CommitRow(new GraphTickRange(startInclusive, endExclusive));
        }
        catch (Exception primary)
        {
            CancelRow(primary);

            throw;
        }
    }
}
