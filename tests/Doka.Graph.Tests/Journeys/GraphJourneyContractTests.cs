namespace Doka.Graph.Tests;

/// <summary>Checks the actual optional journey protocols, immutable outputs and shared ownership boundaries.</summary>
public sealed partial class GraphJourneyContractTests
{
    private static GraphJourneyNodeFacts<string> Node(
        string key,
        IGraphJourneyAvailabilitySource? availability = null,
        TimeSpan? minimumTransfer = null,
        TimeSpan? maximumStay = null
    ) => GraphJourneyReadSourceFixture<string>.Node(key, availability, minimumTransfer, maximumStay);

    private static GraphExecutionScope Scope() => new(
        new GraphQueryOptions
        {
            MaxExaminedTransitions = 100,
            MaxRetainedSearchStates = 100,
        },
        TestContext.Current.CancellationToken);

    private static DateTime Utc(
        long ticks
    ) => new(ticks, DateTimeKind.Utc);

    private static GraphJourney<string, string, int> Witness()
    {
        var graph = new GraphReference<string>("g");

        return new GraphJourney<string, string, int>(
            new NodeReference<string, string>(graph, "S"),
            Utc(0),
            [
                new GraphJourneyStep<string, string, int>(
                    new GraphStep<string, string, int>(graph, "S", "T", 11, EdgeKind.Directed, false),
                    Utc(10),
                    Utc(10),
                    Utc(11)),
            ]);
    }
}
