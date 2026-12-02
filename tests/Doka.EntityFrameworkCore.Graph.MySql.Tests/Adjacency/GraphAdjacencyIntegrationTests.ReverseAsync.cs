namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyIntegrationTests
{
    /// <summary>Consumes the incoming arc index through the existing native reverse request contract.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task ReverseAsync_Native_ReverseRequestsConsumeTheIncomingAdjacencyEndpoint(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            layout,
            named,
            cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        if (named)
        {
            await context
                .Graph<MaintenanceFixture.NamedGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }
        else
        {
            await context
                .Graph<MaintenanceFixture.SimpleGraph>()
                .InGraph(7L)
                .RebuildAsync(cancellationToken);
        }

        using var observation = database.Probe.Observe();

        // Act
        var answer = named
            ? await ReverseAsync(
                context
                    .Graph<MaintenanceFixture.NamedGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken)
            : await ReverseAsync(
                context
                    .Graph<MaintenanceFixture.SimpleGraph>()
                    .InGraph(7L)
                    .Structural(),
                cancellationToken);

        // Assert
        Assert.True(answer);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                named
                    ? "Maint_MultiArc"
                    : "Maint_SimpleArc",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
    }
}
