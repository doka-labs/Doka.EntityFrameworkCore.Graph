namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPagingIntegrationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ImportPosition_Position_RoundtripSurvivesAnchorDeletionAndIndependentModelBinding(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        byte[] exported;
        IModel originalModel;

        await using (var context = database.CreateContext())
        await using (var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            originalModel = context.Model;
            var first = await context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural()
                .Nodes
                .OrderByDescending(node => node.Key)
                .Select(node => node.Key)
                .ToPageAsync(new GraphPageRequest.Offset(0, 1), cancellationToken);

            exported = first.After!.Export();
            await transaction.CommitAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, false, true);
        options.EnableServiceProviderCaching(false);
        await using var reader = new NativeContext(options.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(reader);
        await reader
            .Set<NativeNode>()
            .Where(node => node.GraphId == 7 && node.Id == 6)
            .ExecuteDeleteAsync(cancellationToken);

        await using var current = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = reader
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .Nodes
            .OrderByDescending(node => node.Key)
            .Select(node => node.Key);

        // Act
        var imported = query.ImportPosition(exported);
        var page = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(new long[] { 5, 4 }, page.Items);
        Assert.Equal(5, page.TotalCount);
        Assert.NotSame(originalModel, reader.Model);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task ImportPosition_LogicalDirectnessOrderPositions_IgnorePrivateWorkspaceIdentityAcrossContexts(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        byte[] exported;
        IReadOnlyList<long> firstItems;

        await using (var context = database.CreateContext())
        await using (var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken))
        {
            var first = await context
                .Graph<NativeDirectedGraph>()
                .InGraph(7)
                .Structural()
                .ReachableFrom(1)
                .SelectConnections()
                .OrderBy(connection => connection.IsDirect)
                .Select(connection => connection.Node.Key)
                .ToPageAsync(new GraphPageRequest.Offset(0, 2), cancellationToken);

            firstItems = first.Items;
            exported = first.After!.Export();
            await transaction.CommitAsync(cancellationToken);
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        database.ConfigureAutomaticOptions(options, false, true);
        options.EnableServiceProviderCaching(false);
        await using var reader = new NativeContext(options.Options) { EngineVersion = database.Target.ServerVersion };
        database.TrackContext(reader);
        await using var current = await reader.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var query = reader
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ReachableFrom(1)
            .SelectConnections()
            .OrderBy(connection => connection.IsDirect)
            .Select(connection => connection.Node.Key);

        // Act
        var imported = query.ImportPosition(exported);
        var page = await query.ToPageAsync(
            new GraphPageRequest.Seek(imported, SeekDirection.Forward, 2, true),
            cancellationToken);

        // Assert
        Assert.Equal(new long[] { 4, 5 }, firstItems);
        Assert.Equal(new long[] { 2, 3 }, page.Items);
        Assert.Equal(4, page.TotalCount);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
