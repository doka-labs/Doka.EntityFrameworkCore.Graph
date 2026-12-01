namespace Doka.Graph.Consumer.Tests;

/// <summary>Checks timed public routing results against independently specified paths and UTC instants.</summary>
public sealed partial class RoutingJourneyConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public RoutingJourneyConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
