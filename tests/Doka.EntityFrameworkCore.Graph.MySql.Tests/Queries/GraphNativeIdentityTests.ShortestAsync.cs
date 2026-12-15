namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeIdentityTests
{
    [Theory]
    [MemberData(nameof(CompositeScopes))]
    public async Task ShortestAsync_CompositeScopeAndNodeComponents_DoNotCrossTenantGraphOrKindBoundaries(
        string target,
        long tenant,
        long graphId,
        bool expected
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureComposite,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedCompositeAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeCompositeGraph>()
            .InGraph(new NativeScopeKey(tenant, graphId))
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var route = await scope
            .PathsBetween(new NativeNodeKey(2, "a"), new NativeNodeKey(9, "b"))
            .ShortestAsync(cancellationToken);

        var wrongKind = await scope.ContainsNodeAsync(new NativeNodeKey(9, "a"), cancellationToken);

        // Assert
        Assert.Equal(
            expected
                ? GraphPathOutcome.Found
                : GraphPathOutcome.NoRoute,
            route.Outcome);

        Assert.False(wrongKind);

        if (expected)
        {
            var path = Assert.IsType<GraphPath<NativeScopeKey, NativeNodeKey, SimpleEdgeKey<NativeNodeKey>>>(
                route.Path);

            var step = Assert.Single(path);
            Assert.Equal(new NativeNodeKey(2, "a"), step.From.Key);
            Assert.Equal(new NativeNodeKey(9, "b"), step.To.Key);
            Assert.Equal(new NativeScopeKey(tenant, graphId), step.Edge.Graph.Key);
        }

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ShortestAsync_CanonicalGuidWitnesses_FollowExistingLongForeignKeysWithoutGuidLongRelationships(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var first = Guid.Parse("11111111-1111-1111-1111-111111111111");
        var middle = Guid.Parse("22222222-2222-2222-2222-222222222222");
        var last = Guid.Parse("33333333-3333-3333-3333-333333333333");
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureJoined,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.AddRange(new NativeGraphInstance { Id = 7 }, new NativeGraphInstance { Id = 8 });
            seed.AddRange(
                new NativeJoinedNode
                {
                    StorageId = 101,
                    GraphId = 7,
                    PublicId = first,
                },
                new NativeJoinedNode
                {
                    StorageId = 202,
                    GraphId = 7,
                    PublicId = middle,
                },
                new NativeJoinedNode
                {
                    StorageId = 303,
                    GraphId = 7,
                    PublicId = last,
                },
                new NativeJoinedNode
                {
                    StorageId = 404,
                    GraphId = 8,
                    PublicId = first,
                });

            seed.AddRange(
                new NativeJoinedEdge
                {
                    GraphId = 7,
                    FromStorageId = 101,
                    ToStorageId = 202,
                },
                new NativeJoinedEdge
                {
                    GraphId = 7,
                    FromStorageId = 202,
                    ToStorageId = 303,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await context
            .Graph<NativeJoinedGraph>()
            .InGraph(7)
            .Structural()
            .PathsBetween(first, last)
            .ShortestAsync(cancellationToken);

        var relationships = context.Model.FindEntityType(typeof(NativeJoinedEdge))!
            .GetForeignKeys()
            .ToArray();

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<long, Guid, SimpleEdgeKey<Guid>>>(result.Path);
        Assert.Equal(2, path.Count);
        Assert.Equal(first, path[0].From.Key);
        Assert.Equal(middle, path[0].To.Key);
        Assert.Equal(middle, path[1].From.Key);
        Assert.Equal(last, path[1].To.Key);
        Assert.All(
            relationships,
            relationship => Assert.Equal(
                relationship.Properties.Select(property => property.ClrType),
                relationship.PrincipalKey.Properties.Select(property => property.ClrType)));

        Assert.Contains(
            relationships,
            relationship => relationship
                .Properties
                .Select(property => property.Name)
                .SequenceEqual([nameof(NativeJoinedEdge.GraphId), nameof(NativeJoinedEdge.FromStorageId)]));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("`PublicId`", StringComparison.Ordinal)
                && command.Sql.Contains("`FromStorageId`", StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(NamedPropertyCases))]
    public async Task ShortestAsync_ExistingShadowAndPrivateFieldProperties_SupplyActualNativeEndpointIdentity(
        string target,
        bool field
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            field
                ? NativeGraphDefinitions.ConfigureField
                : NativeGraphDefinitions.ConfigureShadow,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        List<long> fieldValues = [];

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            foreach (var id in new long[] { 11, 22 })
            {
                if (field)
                {
                    var row = new NativeFieldNode { GraphId = 7 };
                    row.AssignIdentity(id);
                    fieldValues.Add(row.ReadIdentity());
                    seed.Add(row);
                }
                else
                {
                    var row = new NativeNode { GraphId = 7 };
                    seed.Add(row);
                    seed
                        .Entry(row)
                        .Property<long>("Canonical")
                        .CurrentValue = id;
                }
            }

            seed.Add(
                new NativeEdge
                {
                    GraphId = 7,
                    FromId = 11,
                    ToId = 22,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .PathsBetween(11, 22)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(result.Path);
        Assert.Single(path);
        Assert.Equal(11, path.Start.Key);
        Assert.Equal(22, path.End.Key);
        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains("`Canonical`", StringComparison.Ordinal));

        Assert.Equal(
            field
                ? new long[] { 11, 22 }
                : [],
            fieldValues);

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
