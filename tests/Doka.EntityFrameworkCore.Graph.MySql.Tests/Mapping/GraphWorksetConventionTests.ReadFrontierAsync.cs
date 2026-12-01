namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWorksetConventionTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadFrontierAsync_TemporaryFrontier_KeepsNumericSequenceOrderAcrossNineToTenAndReachesEof(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            static _ => { },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = CreateContext(database);
        await SeedAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var frontier = await ReadFrontierAsync(context, cancellationToken);

        // Assert
        Assert.Equal(new long[] { 1 }, frontier.Seed);
        Assert.True(frontier.SeedExhausted);
        Assert.Equal(11, frontier.Added);
        Assert.True(frontier.Advanced);
        Assert.Equal(
            new long[]
            {
                2,
                3,
                4,
                5,
                6,
                7,
                8,
                9,
                10,
                11,
                12,
            },
            frontier.Nodes);

        Assert.Equal(
            new (long, long)[]
            {
                (2, 3),
                (4, 5),
                (6, 7),
                (8, 9),
                (10, 11),
                (12, 12),
            },
            frontier.Sequences);

        Assert.True(frontier.Exhausted);
        Assert.Equal(0, frontier.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
