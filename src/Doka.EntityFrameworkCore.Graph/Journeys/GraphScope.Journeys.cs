namespace Doka.EntityFrameworkCore.Graph;

public sealed partial class GraphScope<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    /// <summary>Describes journeys between two required members using one explicitly named duration role.</summary>
    /// <param name="source">The complete source key.</param>
    /// <param name="target">The complete target key.</param>
    /// <param name="durations">The selected mapped duration role.</param>
    /// <param name="availability">The explicit default edge availability rule.</param>
    /// <param name="waiting">The explicit intermediate waiting policy.</param>
    /// <returns>An immutable description requiring an explicit departure selection before execution.</returns>
    public GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey> JourneysBetween(
        TNodeKey source,
        TNodeKey target,
        GraphDurations durations,
        GraphEdgeAvailabilityRule availability,
        JourneyWaiting waiting
    )
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(durations);
        ArgumentNullException.ThrowIfNull(waiting);
        _ = new GraphJourneyRequest(
            DateTime.SpecifyKind(DateTime.MinValue, DateTimeKind.Utc),
            GraphJourneyStartMode.Exact,
            waiting.Mode,
            GraphJourneyObjective.Existence,
            waiting.MaximumPerStop,
            waiting.MaximumTotal,
            edgeAvailabilityRule: availability);

        Binding.Validate();

        return new GraphJourneyQuery<TGraphKey, TNodeKey, TEdgeKey>(
            this,
            source,
            target,
            durations,
            availability,
            waiting);
    }
}
