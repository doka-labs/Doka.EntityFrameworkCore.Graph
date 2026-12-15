namespace Doka.Graph.Consumer.Tests;

/// <summary>Consumes structural result families and relational composition without Graph internals.</summary>
public sealed class PublicQueryContractTests
{
    private static readonly string[] s_expectedPublicQueryContract1 = ["A", "B", "C", "D"];
    private static readonly string[] s_expectedPublicQueryContract2 = ["D", "C", "B", "A"];
    private static readonly string[] s_expectedPublicQueryContract3 = ["A", "B"];
    private static readonly string[] s_expectedPublicQueryContract4 = ["C", "D"];
    private readonly ConsumerDatabaseFixture _fixture;

    public PublicQueryContractTests(
        ConsumerDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Preserves population, orientation, reverse reachability and origin-bearing pair semantics.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task LongCountAsync_PublicSetFamilies_KeepFullIdentityAndDirection(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var graph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(ScimMembershipConsumerTests.DirectoryId)
            .Structural();

        var c = new ScimResourceKey(ScimResourceKinds.Group, "C");
        var user = ScimMembershipConsumerTests.UserKey;

        // Act
        var nodes = await graph.Nodes.LongCountAsync(cancellationToken);
        var edges = await graph.Edges.ToListAsync(cancellationToken);
        var predecessors = await graph
            .ReachableTo(c)
            .ToListAsync(cancellationToken);

        var union = await graph
            .ReachableFrom(new[] { user, new ScimResourceKey(ScimResourceKinds.Device, "device:opaque") })
            .ToListAsync(cancellationToken);

        var pairs = await graph
            .ConnectionsFrom(node => node.Key.Kind == ScimResourceKinds.User)
            .ToListAsync(cancellationToken);

        var reversePairs = await graph
            .ConnectionsTo(node => node.Key.Kind == ScimResourceKinds.Group && node.Key.Id == "C")
            .ToListAsync(cancellationToken);

        var incoming = await graph
            .IncomingNeighborsOf(c)
            .ToListAsync(cancellationToken);

        var oriented = await graph
            .IncomingOrientedEdgesOf(c)
            .ToListAsync(cancellationToken);

        var original = await graph
            .IncomingEdgesOf(c)
            .ToListAsync(cancellationToken);

        var anchors = await graph
            .ReachableFrom(user)
            .Where(node => node.Key.Kind == ScimResourceKinds.User)
            .IncludingAnchor()
            .ToListAsync(cancellationToken);

        var selfPairs = await graph
            .ConnectionsFrom(node => node.Key.Kind == ScimResourceKinds.Group && node.Key.Id == "C")
            .IncludingSelfPairs()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(7L, nodes);
        Assert.Equal(8, edges.Count);
        Assert.Equal(6, predecessors.Count);
        Assert.Equal(
            s_expectedPublicQueryContract1,
            union
                .Select(node => node.Key.Id)
                .Order());

        Assert.Equal(4, pairs.Count);
        Assert.All(pairs, pair => Assert.Equal(user, pair.Source.Key));
        Assert.Equal(6, reversePairs.Count);
        Assert.All(reversePairs, pair => Assert.Equal(c, pair.Target.Key));
        Assert.Equal(4, incoming.Count);
        Assert.Equal(4, oriented.Count);
        AssertReversedInto(oriented, c);
        Assert.True(
            original
                .Select(edge => edge.Key)
                .ToHashSet()
                .SetEquals(oriented.Select(step => step.Edge.Key)));

        Assert.Equal(
            user,
            Assert.Single(anchors)
                .Key);

        Assert.Contains(selfPairs, pair => pair.Source.Key == c && pair.Target.Key == c);
    }

    private static void AssertReversedInto<TEdgeKey>(
        IEnumerable<GraphStep<Guid, ScimResourceKey, TEdgeKey>> oriented,
        ScimResourceKey target
    )
        where TEdgeKey : notnull
    {
        Assert.All(
            oriented,
            step =>
            {
                Assert.True(step.IsReversed);
                Assert.Equal(target, step.From.Key);
                Assert.Equal(target, step.Edge.Target);
                Assert.Equal(step.Edge.Source, step.To.Key);
            });
    }

    /// <summary>Composes graph and Host existence, typed projection and explicit no-tracking output natively.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task LongCountAsync_GraphAndHostComposition_PreserveNativeResultOwnership(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var directory = ScimMembershipConsumerTests.DirectoryId;
        var graph = context
            .Graph<ScimMembershipGraph>()
            .InGraph(directory)
            .Structural();

        var resources = context
            .Resources
            .AsNoTracking()
            .Where(row => row.DirectoryId == directory);

        // Act
        var graphExists = await graph
            .Nodes
            .WhereExists(
                graph.Edges,
                (node, edge) => node.Key.Kind == edge.Source.Kind && node.Key.Id == edge.Source.Id)
            .LongCountAsync(cancellationToken);

        var hostExists = await graph
            .Nodes
            .WhereExists(resources, (node, resource) => node.Key.Kind == resource.Kind && node.Key.Id == resource.Id)
            .AnyAsync(cancellationToken);

        var reached = graph.ReachableFrom(ScimMembershipConsumerTests.UserKey);
        var hostOutput = await graph
            .Host(resources)
            .GraphWhereExists(reached, (resource, node) => resource.Kind == node.Key.Kind && resource.Id == node.Key.Id)
            .OrderByDescending(resource => resource.DisplayName)
            .ThenBy(resource => resource.Id)
            .Select(resource => resource.Id)
            .ToListAsync(cancellationToken);

        var entities = await graph
            .Nodes
            .Where(node => node.Key.Kind == ScimResourceKinds.Group)
            .SelectEntities<ScimResource>()
            .ToListAsync(cancellationToken);

        List<string> streamed = [];

        await foreach (var id in graph
            .Nodes
            .OrderBy(node => node.Key.Id)
            .Select(node => node.Key.Id)
            .AsAsyncEnumerable(cancellationToken)

            // WHY: AsAsyncEnumerable already receives the same token;
            // keep the enumeration cancellation contract explicit.
            // ReSharper disable once RedundantWithCancellation
            .WithCancellation(cancellationToken))
        {
            streamed.Add(id);
        }

        // Assert
        Assert.Equal(7L, graphExists);
        Assert.True(hostExists);
        Assert.Equal(s_expectedPublicQueryContract2, hostOutput);
        Assert.Equal(4, entities.Count);
        Assert.All(entities, entity => Assert.Equal(ScimResourceKinds.Group, entity.Kind));
        Assert.Equal(7, streamed.Count);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Preserves owned row positions, backward navigation and exact totals across calls.</summary>
    [Theory]
    [MemberData(nameof(ScimMembershipConsumerTests.Targets), MemberType = typeof(ScimMembershipConsumerTests))]
    public async Task ToPageAsync_Public_SeekPositionsAreOwnedAndBoundToTheQuery(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken);
        await ScimMembershipConsumerTests.SeedAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var service = new ScimMembershipService(context);
        var query = service
            .TransitiveGroups(ScimMembershipConsumerTests.DirectoryId, ScimMembershipConsumerTests.UserKey)
            .OrderBy(row => row.Value);

        // Act
        var first = await query.ToPageAsync(
            new GraphPageRequest.Seek(null, SeekDirection.Forward, 2, true),
            cancellationToken);

        var bytes = first.After!.Export();
        var position = query.ImportPosition(bytes);
        Array.Clear(bytes);
        var second = await query.ToPageAsync(
            new GraphPageRequest.Seek(position, SeekDirection.Forward, 2),
            cancellationToken);

        var backward = await query.ToPageAsync(
            new GraphPageRequest.Seek(second.Before, SeekDirection.Backward, 2),
            cancellationToken);

        var countOnly = await query.ToPageAsync(new GraphPageRequest.Offset(long.MaxValue, 0, true), cancellationToken);
        var invalid = Record.Exception(() => query.ImportPosition(new byte[] { 0xff }));

        // Assert
        Assert.Equal(s_expectedPublicQueryContract3, first.Items.Select(row => row.Value));
        Assert.Equal(4L, first.TotalCount);
        Assert.Equal(s_expectedPublicQueryContract4, second.Items.Select(row => row.Value));
        Assert.Null(second.TotalCount);
        Assert.Equal(s_expectedPublicQueryContract3, backward.Items.Select(row => row.Value));
        Assert.Empty(countOnly.Items);
        Assert.Equal(4L, countOnly.TotalCount);
        var failure = Assert.IsType<GraphQueryException>(invalid);
        Assert.Equal(GraphQueryFailureReason.InvalidPosition, failure.Reason);
        Assert.Equal(GraphErrorCode.InvalidPosition, failure.Code);
    }
}
