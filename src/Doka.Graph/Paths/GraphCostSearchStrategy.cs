namespace Doka.Graph;

/// <summary>
/// Selects qualified operation-local comparison mechanisms without changing the public cost contract.
/// </summary>
[Flags]
internal enum GraphCostSearchStrategy
{
    Reference = 0,
    IntegratedRelevance = 1,
    Worklist = 2,
    CompactArithmetic = 4,
    IndexedFrontier = 8,
    Bidirectional = 16,
}

/// <summary>Preserves an explicit cost comparison selection on the actual native operation.</summary>
internal sealed partial record GraphAlgorithmOptions
{
    /// <summary>Gets independently composable exact weighted comparison mechanisms.</summary>
    internal GraphCostSearchStrategy CostStrategy { get; init; }

    /// <summary>Binds an optional operation-local comparison collector to real native weighted execution.</summary>
    internal GraphCostDiagnostics? CostDiagnostics { get; init; }
}

/// <summary>Opts into existing owner observations without allocating a collector for ordinary costs.</summary>
internal sealed class GraphCostDiagnostics
{
    /// <summary>Gets the explicitly supplied per-operation ownership and capacity collector.</summary>
    internal GraphExecutionObservations? Observations { get; init; }

    /// <summary>Gets the actual inline exact-value width, excluding BigInteger coefficient backing arrays.</summary>
    internal int ExactValueBytes { get; private set; }

    /// <summary>Gets the immutable label's inline width, excluding arena administration and referenced keys.</summary>
    internal int LabelPayloadBytes { get; private set; }

    /// <summary>Gets the priority's inline width, excluding its containing queue record.</summary>
    internal int PriorityBytes { get; private set; }

    /// <summary>Records real generic state widths without interpreting them as total heap usage.</summary>
    internal void BindRepresentation(
        int exactValueBytes,
        int labelPayloadBytes,
        int priorityBytes
    )
    {
        ExactValueBytes = exactValueBytes;
        LabelPayloadBytes = labelPayloadBytes;
        PriorityBytes = priorityBytes;
    }
}
