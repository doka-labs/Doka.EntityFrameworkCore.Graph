namespace Doka.Graph.Consumer.Tests;

/// <summary>Consumes persisted temporal views and atomic owner changes through public contracts.</summary>
public sealed partial class RoutingTemporalConsumerTests
{
    private readonly ConsumerDatabaseFixture _fixture;

    public RoutingTemporalConsumerTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }
}
