namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks independent timed witnesses through public queries over actual native feature rows.</summary>
public sealed partial class GraphJourneyNativeTests
{
    private static readonly DateTime s_epoch = new(
        2030,
        1,
        1,
        0,
        0,
        0,
        DateTimeKind.Utc);

    private static readonly GraphDurations s_direct = new("travel");
    private static readonly GraphDurations s_profile = new("profile");
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    public GraphJourneyNativeTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }
}
