namespace Doka.Graph;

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
