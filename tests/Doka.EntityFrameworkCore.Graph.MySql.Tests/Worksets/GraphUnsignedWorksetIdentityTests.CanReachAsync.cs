namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphUnsignedWorksetIdentityTests
{
    [Theory]
    [MemberData(nameof(Routes))]
    public async Task CanReachAsync_UnsignedByteIdentity_ReachesTheUpperDomainThroughQualifiedNativeWorksets(
        string target,
        bool installed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, installed),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        var probe = new TemporaryColumnProbe();
        await using var context = database.CreateContext(interceptor: probe);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var source = await ReadColumnAsync(context, "UnsignedNodes", "Id", cancellationToken);
        var workspace = installed
            ? await ReadColumnAsync(context, "UnsignedWorkNext", "K0", cancellationToken)
            : null;

        var graph = context
            .Graph<UnsignedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 });

        using var observation = database.Probe.Observe();

        // Act
        var reachable = await graph.CanReachAsync(1, byte.MaxValue, cancellationToken);

        // Assert
        Assert.True(reachable);
        Assert.Equal("tinyint", source.DataType);
        Assert.Contains("unsigned", source.ColumnType, StringComparison.OrdinalIgnoreCase);

        if (installed)
        {
            Assert.NotNull(workspace);
            Assert.Equal("tinyint", workspace.DataType);
            Assert.Contains("unsigned", workspace.ColumnType, StringComparison.OrdinalIgnoreCase);
            Assert.Empty(probe.ColumnTypes);
            Assert.Contains(
                database.Probe.Commands,
                command =>
                    command.Sql.Contains("UnsignedWork", StringComparison.Ordinal));
        }
        else
        {
            Assert.Equal(3, probe.ColumnTypes.Count);
            Assert.All(
                probe.ColumnTypes,
                type =>
                {
                    Assert.StartsWith("tinyint", type, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("unsigned", type, StringComparison.OrdinalIgnoreCase);
                });
        }

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CanReachAsync_InstalledSignednessDrift_RejectsBeforeClaimingAnUnsignedWorksetOwner(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync(
            "ALTER TABLE `UnsignedWorkNext` MODIFY COLUMN `K0` tinyint NOT NULL",
            cancellationToken);

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var source = await ReadColumnAsync(context, "UnsignedNodes", "Id", cancellationToken);
        var drifted = await ReadColumnAsync(context, "UnsignedWorkNext", "K0", cancellationToken);
        var graph = context
            .Graph<UnsignedGraph>()
            .InGraph(7)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 100 });

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => graph.CanReachAsync(1, byte.MaxValue, cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal("tinyint", source.DataType);
        Assert.Equal("tinyint", drifted.DataType);
        Assert.Contains("unsigned", source.ColumnType, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("unsigned", drifted.ColumnType, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.StartsWith("INSERT INTO `UnsignedWorkOwner`", StringComparison.OrdinalIgnoreCase));

        Assert.Same(transaction, context.Database.CurrentTransaction);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
