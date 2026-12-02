namespace Doka.Graph;

/// <summary>Lends an explicitly enabled logical operation's numeric collector across asynchronous calls.</summary>
/// <remarks>The collector contains no graph values and refuses new scopes after its owner completes.</remarks>
internal static class GraphExecutionObservationContext
{
    // WHY: The algorithms take no collector parameter; the collector of an explicitly enabled operation follows only
    // that operation's asynchronous flow, so unrelated concurrent operations see none.
    private static readonly AsyncLocal<GraphExecutionObservations?> s_collector = new();

    internal static GraphExecutionObservations? Current
    {
        get => s_collector.Value is { IsOpen: true } observations
            ? observations
            : null;
        set => s_collector.Value = value;
    }
}
