namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyMaintenanceTests
{
    /// <summary>Verifies publication orders principals owner and orientations.</summary>
    [Theory]
    [InlineData(false, 1, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(false, 2, (int)GraphAdjacencyGenerationParticipation.Partial)]
    [InlineData(true, 1, (int)GraphAdjacencyGenerationParticipation.Complete)]
    [InlineData(true, 2, (int)GraphAdjacencyGenerationParticipation.Partial)]
    public async Task PublishOriginalAsync_Publication_OrdersPrincipalsOwnerAndOrientations(
        bool named,
        int orientations,
        int participationValue
    )
    {
        // Arrange
        var participation = (GraphAdjacencyGenerationParticipation)participationValue;
        var probe = new Probe();
        var adapter = new OriginalAdapter(probe, named, orientations);
        string[] expected = named switch
        {
            true when orientations == 2 => ["references", "owner", "arc0", "arc1", "verify"],
            true => ["references", "owner", "arc0", "verify"],
            false when orientations == 2 => ["references", "arc0", "arc1", "verify"],
            false => ["references", "arc0", "verify"],
        };

        // Act
        var inserted = await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
            adapter,
            participation,
            CancellationToken.None);

        // Assert
        Assert.Equal(
            orientations
            + (named
                ? 1
                : 0),
            inserted);

        Assert.Equal(expected, probe.Calls);
        Assert.True(probe.ReferencesPreserved);
    }

    /// <summary>Verifies retiring generation cannot be repopulated.</summary>
    [Fact]
    public async Task PublishOriginalAsync_RetiringGeneration_CannotBeRepopulated()
    {
        // Arrange
        var probe = new Probe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Retiring,
                CancellationToken.None));

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Empty(probe.Calls);
    }

    /// <summary>Verifies publication stops at the original failure.</summary>
    [Theory]
    [InlineData("references", 1)]
    [InlineData("owner", 2)]
    [InlineData("arc0", 3)]
    [InlineData("arc1", 4)]
    [InlineData("verify", 5)]
    public async Task PublishOriginalAsync_Publication_StopsAtTheOriginalFailure(
        string stage,
        int entered
    )
    {
        // Arrange
        var failure = new InvalidOperationException(stage);
        var probe = new Probe
        {
            FailureAt = stage,
            Failure = failure,
        };

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                CancellationToken.None));

        // Assert
        Assert.Same(failure, error);
        Assert.Equal(entered, probe.Calls.Count);
        Assert.Equal(stage, probe.Calls[^1]);
    }

    /// <summary>Verifies publication passes cancellation before any dependent write.</summary>
    [Fact]
    public async Task PublishOriginalAsync_Publication_PassesCancellationBeforeAnyDependentWrite()
    {
        // Arrange
        var probe = new Probe();
        using var cancellation = new CancellationTokenSource();
        await cancellation.CancelAsync();

        // Act
        var error = await Record.ExceptionAsync(async () =>
            await GraphAdjacencyMaintenance.PublishOriginalAsync<OriginalAdapter, int>(
                new OriginalAdapter(probe),
                GraphAdjacencyGenerationParticipation.Complete,
                cancellation.Token));

        // Assert
        Assert.IsType<OperationCanceledException>(error);
        Assert.Empty(probe.Calls);
    }
}
