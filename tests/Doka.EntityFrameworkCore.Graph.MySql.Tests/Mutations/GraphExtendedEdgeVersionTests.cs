namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Verifies existing-data mutations against actual initialized private version owners.</summary>
public sealed class GraphExtendedEdgeVersionTests
{
    private static readonly GraphData<string> s_payload = new("version.payload");
    private readonly GraphDatabaseFixture _fixture;

    public GraphExtendedEdgeVersionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves no-op stamps and rejects stale data before invoking its patch callback.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_PrivateDataVersion_PreservesNoopsAndRejectsStaleUpdatesBeforeInput(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphPublicVersionTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphPublicVersionTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<GraphPublicVersionTests.VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(new SimpleEdgeKey<string>("Alpha", "Beta", EdgeKind.Directed));

        var before = await edge.ReadVersionAsync(cancellationToken);
        var callbackCalls = 0;

        // Act
        var unchanged = await edge
            .IfVersion(before)
            .WithData(s_payload)
            .ReplaceAsync("before", cancellationToken);

        var noopVersion = await edge.ReadVersionAsync(cancellationToken);
        var changed = await edge
            .IfVersion(before)
            .WithData(s_payload)
            .UpdateAsync(changes => changes.Set(value => value, "after"), cancellationToken);

        var after = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .WithData(s_payload)
            .UpdateAsync(
                changes =>
                {
                    callbackCalls++;

                    return changes.Set(value => value, "after");
                },
                cancellationToken));

        var actual = await host
            .Set<GraphPublicVersionTests.VersionEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(before.Export(), noopVersion.Export());
        Assert.Equal(GraphChangeOutcome.Changed, changed.Outcome);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(0, callbackCalls);
        Assert.Equal("after", actual);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Retires a withdrawn owner proof and creates a new incarnation on later re-admission.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReplaceAsync_FilteredDataWithdrawal_RetiresPrivateOwnerAndPreventsAba(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => GraphPublicVersionTests.Configure(model, mapped: false, splitInstance: false, filtered: true),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await GraphPublicVersionTests.SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = host
            .Graph<GraphPublicVersionTests.VersionGraph>()
            .InGraph(7L)
            .Structural();

        await graph
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var edge = graph
            .Mutations()
            .Edge(new SimpleEdgeKey<string>("Alpha", "Beta", EdgeKind.Directed));

        var before = await edge.ReadVersionAsync(cancellationToken);

        // Act
        var withdrawn = await edge
            .IfVersion(before)
            .WithData(s_payload)
            .ReplaceAsync("withdrawn", cancellationToken);

        var missing = await Record.ExceptionAsync(() => edge.ReadVersionAsync(cancellationToken));
        var recreated = await edge.EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken);
        var after = await edge.ReadVersionAsync(cancellationToken);
        var stale = await Record.ExceptionAsync(() => edge
            .IfVersion(before)
            .EnsureAsync(new EdgeInput<string>("Alpha", "Beta"), cancellationToken));

        var physical = await host
            .Set<GraphPublicVersionTests.VersionEdge>()
            .Select(row => row.Payload)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Changed, withdrawn.Outcome);
        Assert.IsType<GraphReferenceException>(missing);
        Assert.Equal(GraphAddOutcome.Added, recreated.Outcome);
        Assert.NotEqual(before.Export(), after.Export());
        Assert.IsType<GraphMutationRejectedException>(stale);
        Assert.Equal(2, physical.Count);
        Assert.Contains("withdrawn", physical);
        Assert.Contains("before", physical);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
