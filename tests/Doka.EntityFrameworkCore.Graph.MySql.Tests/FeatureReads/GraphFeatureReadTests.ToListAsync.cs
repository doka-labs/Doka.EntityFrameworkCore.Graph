namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphFeatureReadTests
{
    /// <summary>Composes actual temporal receipts while rejecting an unrelated same-context SQL root.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task ToListAsync_TemporalResultReceipts_PreserveNativeCompositionWithoutAcceptingUnknownHostSql(
        string target,
        bool scoped
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, scoped, cancellationToken);
        await using var context = database.CreateContext();
        var epoch = new DateTime(
            2026,
            1,
            1,
            0,
            0,
            0,
            DateTimeKind.Utc);

        context.Add(
            new FeatureWindow
            {
                Tenant = 1,
                Graph = 7,
                Owner = "ALPHA",
                FromUtc = epoch,
                UntilUtc = epoch.AddHours(1),
            });

        await context.SaveChangesAsync(cancellationToken);
        context.ChangeTracker.Clear();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var view = context
            .Graph<FeatureGraph>()
            .InGraph(new FeatureScope(1, 7))
            .AsOf(epoch.AddMinutes(5));

        var unknownHost = context
            .Set<FeatureNode>()
            .FromSqlRaw("SELECT * FROM `FeatureNodes`")
            .AsNoTracking();

        var joined = view.Nodes.Join(
            unknownHost,
            node => node.Key,
            row => row.Id,
            (node, row) => new
            {
                node.Key,
                row.StorageId,
            });

        // Act
        var reached = await view
            .ReachableFrom("alpha")
            .ToListAsync(cancellationToken);

        var failure = await Record.ExceptionAsync(async () => await joined.ToListAsync(cancellationToken));

        // Assert
        Assert.Equal(
            "Beta",
            Assert.Single(reached)
                .Key);

        Assert.Equal(
            GraphQueryFailureReason.QualificationUndetermined,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
