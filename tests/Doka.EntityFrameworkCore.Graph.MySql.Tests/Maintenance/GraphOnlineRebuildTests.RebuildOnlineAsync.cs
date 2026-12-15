namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOnlineRebuildTests
{
    /// <summary>Explicit online invocation never falls back to an ordinary write-paused rebuild.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RebuildOnlineAsync_UnconfiguredOnlineStorage_RejectsWithoutInvokingAHostPhase(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await MaintenanceFixture.CreateAsync(
            _servers,
            target,
            "native",
            false,
            cancellationToken);

        await using var caller = database.CreateContext();
        var invoked = false;

        // Act
        var failure = await Record.ExceptionAsync(() => SimpleScope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                (_, _) =>
                {
                    invoked = true;
                    return Task.CompletedTask;
                },
                cancellationToken));

        // Assert
        Assert.IsType<GraphQueryException>(failure);
        Assert.False(invoked);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
