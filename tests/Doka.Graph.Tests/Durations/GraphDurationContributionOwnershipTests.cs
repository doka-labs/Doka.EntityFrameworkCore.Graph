namespace Doka.Graph.Tests;

public sealed partial class GraphDurationContributionOwnershipTests
{
    private static GraphRecurringDurationSource Source(
        IGraphJourneyAvailabilitySource? cuts
    ) => new(
        GraphDurationContributionTests.Template(
            new GraphDurationSection.Constant(
                new GraphTimeWindow(GraphDurationContributionTests.Utc(0), GraphDurationContributionTests.Utc(2)),
                TimeSpan.FromTicks(1))),
        GraphDurationContributionTests.Rule(0, 2, 4, 2),
        cuts);
}
