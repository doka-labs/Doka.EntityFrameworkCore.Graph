namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphPublicVersionTests
{
    /// <summary>Requires lossless actual ASCII comparison for imported canonical identity scalars.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ImportNodeVersion_NativeAsciiIdentity_RoundtripNeverAliasesAnUnrepresentableTokenScalar(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                Configure(model);
                model
                    .Entity<VersionNode>()
                    .Property(row => row.Id)
                    .UseCollation("ascii_bin");

                model
                    .Entity<VersionEdge>()
                    .Property(row => row.From)
                    .UseCollation("ascii_bin");

                model
                    .Entity<VersionEdge>()
                    .Property(row => row.To)
                    .UseCollation("ascii_bin");
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await host.Database.ExecuteSqlRawAsync("INSERT INTO `VersionNodes` (`Id`) VALUES ('?')", cancellationToken);
        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var graph = host
            .Graph<VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = graph.Mutations();
        var before = await writer
            .Node("?")
            .ReadVersionAsync(cancellationToken);

        var state = before.State;
        var identity = state.LogicalIdentity[0];
        var foreign = new GraphVersionState(
            state.Role,
            state.Domain,
            state.Graph,
            state.Source,
            state.Address,
            state.Version,
            state.Incarnation,
            state.InstanceIncarnation,
            [
                identity with { Values = [new GraphVersionField(identity.Values[0].Property, "\u03A9")] },
            ],
            state.Kind);

        var transported = new GraphNodeVersion<long, string>(foreign, before.Graph, "\u03A9").Export();
        using var observation = database.Probe.Observe();

        // Act
        var imported = writer.ImportNodeVersion(transported);
        var valid = await writer
            .Node("?")
            .IfVersion(before)
            .EnsureAsync(cancellationToken);

        var rejected = await Record.ExceptionAsync(() => writer
            .Node("?")
            .IfVersion(imported)
            .EnsureAsync(cancellationToken));

        var catalogReads = database.Probe.Commands.Count(command => command.Sql.Contains(
            "FROM information_schema.COLLATIONS",
            StringComparison.Ordinal));

        // Assert
        Assert.Equal(GraphAddOutcome.AlreadyPresent, valid.Outcome);
        Assert.Equal("\u03A9", imported.NodeKey);
        Assert.Equal(
            GraphMutationRejectionReason.VersionConflict,
            Assert.IsType<GraphMutationRejectedException>(rejected)
                .Reason);

        Assert.Equal(2, catalogReads);
        Assert.Equal(
            1,
            await host
                .Set<VersionNode>()
                .CountAsync(cancellationToken));

        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
