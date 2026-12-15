namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphExtendedEdgeMutationTests
{
    private static readonly NamedEdgeInput<long, long>[] s_auditedInputs =
        [new(11, new EdgeInput<long>(1, 2)), new(12, new EdgeInput<long>(1, 2))];

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_MissingStoredEndpoint_ReportsNodeBeforeIdentityConflict(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            SET FOREIGN_KEY_CHECKS = 0;
            INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`) VALUES (11,7,1,99);
            SET FOREIGN_KEY_CHECKS = 1;
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations();

        NamedEdgeInput<long, long>[] inputs = [new(11, new EdgeInput<long>(1, 2))];

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .AddNamedEdges(inputs)
            .ExecuteAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphReferenceRole.Node,
            Assert.IsType<GraphReferenceException>(failure)
                .Role);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_UndeclaredTriggers_UsesIndividualOriginalWrites(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAuditedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer
            .AddNamedEdges(s_auditedInputs)
            .ExecuteAsync(cancellationToken);

        // Assert
        Assert.Equal(2, receipt.Added);
        Assert.Equal(
            2,
            database.Probe.Commands.Count(command => command.Sql.StartsWith(
                "INSERT INTO `ExtendedEdges`",
                StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_UndeclaredTriggers_UsesIndividualOriginalDeletes(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAuditedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<ExtendedGraph>()
            .InGraph(7L)
            .Mutations();

        await writer
            .AddNamedEdges(s_auditedInputs)
            .ExecuteAsync(cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var removed = await writer
            .EdgesWhere(edge => edge.Source == 1)
            .RemoveAsync(cancellationToken);

        // Assert
        Assert.Equal(2, removed.Removed);
        Assert.Equal(
            2,
            database.Probe.Commands.Count(command => command.Sql.StartsWith(
                "DELETE FROM `ExtendedEdges`",
                StringComparison.Ordinal)));
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_ForbiddenStoredLoop_ReportsInvalidDataBeforeIdentityConflict(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureStrict,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `ExtendedEdges` (`Id`,`GraphId`,`FromId`,`ToId`) VALUES (11,7,1,1)",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<StrictGraph>()
            .InGraph(7L)
            .Mutations();

        NamedEdgeInput<long, long>[] inputs = [new(11, new EdgeInput<long>(1, 2))];

        // Act
        var failure = await Record.ExceptionAsync(() => writer
            .AddNamedEdges(inputs)
            .ExecuteAsync(cancellationToken));

        // Assert
        Assert.Equal(
            GraphErrorCode.InvalidData,
            Assert.IsType<GraphException>(failure)
                .Code);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    /// <summary>Seeds the graph and audits every edge write with triggers Graph has not declared.</summary>
    private static async Task SeedAuditedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await GraphLocalEdgeMutationTests.SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            CREATE TABLE `BatchAudit` (`Id` BIGINT NOT NULL);
            CREATE TRIGGER `AfterAdd` AFTER INSERT ON `ExtendedEdges` FOR EACH ROW
                INSERT INTO `BatchAudit` VALUES (NEW.`Id`);
            CREATE TRIGGER `AfterRemove` AFTER DELETE ON `ExtendedEdges` FOR EACH ROW
                INSERT INTO `BatchAudit` VALUES (OLD.`Id`);
            """,
            cancellationToken);
    }

    private static void ConfigureStrict(
        ModelBuilder model
    )
    {
        Configure(model);
        model.HasGraph<StrictGraph>(graph =>
        {
            graph
                .HasIdentity("extended.strict.originals")
                .IsDirected()
                .IsMultigraph();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<NativeNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<ExtendedEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class StrictGraph : GraphAccess<long, long, long>;
}
