namespace Doka.Graph;

/// <summary>Lends an explicitly enabled logical operation's numeric collector across asynchronous calls.</summary>
/// <remarks>The collector contains no graph values and refuses new scopes after its owner completes.</remarks>
internal static class GraphExecutionObservationContext
{
    private static readonly AsyncLocal<GraphExecutionObservations?> s_collector = new();

    internal static GraphExecutionObservations? Current
    {
        get => s_collector.Value is { IsOpen: true } observations
            ? observations
            : null;
        set => s_collector.Value = value;
    }
}
