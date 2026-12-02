namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostProofSaveTests
{
    /// <summary>Allows two controlled saves while the original ordinary RR baseline stays unchanged.</summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task Remove_TwoControlled_SavesPreserveActualOwnProgressInTheSameHostTransaction(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await GraphHostSaveTestModel.CreateAsync(_fixture, target, false, cancellationToken);
        await using var context = database.CreateContext(tenant: 7);
        var owner = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .SingleAsync(cancellationToken);

        var rule = await context
            .Set<NativeAccessRule>()
            .SingleAsync(cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        _ = await context
            .Set<GraphHostSaveTestModel.Owner>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Act
        context.Remove(rule);
        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var first = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        context.Add(
            new NativeAccessRule
            {
                GraphId = 7,
                NodeId = 11,
                TenantId = 7,
            });

        await GraphHostSaveTestModel.AdvanceAsync(context, owner, cancellationToken);
        var second = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        var participates = await context
            .Graph<GraphHostSaveTestModel.Graph>()
            .InGraph(7L)
            .Structural()
            .ContainsNodeAsync(11L, cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(2, first);
        Assert.Equal(2, second);
        Assert.True(participates);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
