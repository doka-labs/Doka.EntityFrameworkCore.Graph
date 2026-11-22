namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed class GraphNativeIdentityTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphNativeIdentityTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, long, long, bool> CompositeScopes
    {
        get
        {
            var cases = new TheoryData<string, long, long, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, 1, 7, true);
                cases.Add(target.Alias, 2, 7, false);
                cases.Add(target.Alias, 1, 8, false);
            }

            return cases;
        }
    }

    public static TheoryData<string, string> ConvertedRepresentations
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "Caf\u00e9");
                cases.Add(target.Alias, "CAFE");
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> NamedPropertyCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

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

    [Theory]
    [MemberData(nameof(ConvertedRepresentations))]
    public async Task ContainsNodeAsync_ConvertedKeys_UseNativeCaseAndAccentEqualityAndReturnStoredRepresentatives(
        string target,
        string requestedSource
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureConverted,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7,
                    Id = new NativeCode("Fin"),
                });

            seed.Add(
                new NativeConvertedEdge
                {
                    GraphId = 7,
                    From = new NativeCode("Caf\u00e9"),
                    To = new NativeCode("Fin"),
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeConvertedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var exists = await scope.ContainsNodeAsync(new NativeCode(requestedSource), cancellationToken);
        var result = await scope
            .PathsBetween(new NativeCode(requestedSource), new NativeCode("FIN"))
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.True(exists);
        Assert.Equal(GraphPathOutcome.Found, result.Outcome);
        var path = Assert.IsType<GraphPath<long, NativeCode, SimpleEdgeKey<NativeCode>>>(result.Path);
        var step = Assert.Single(path);
        Assert.Equal(new NativeCode("Caf\u00e9"), path.Start.Key);
        Assert.Equal(new NativeCode("Fin"), path.End.Key);
        Assert.Equal(
            new SimpleEdgeKey<NativeCode>(
                new NativeCode("Caf\u00e9"),
                new NativeCode("Fin"),
                EdgeKind.Directed),
            step.Edge.Key);

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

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
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_NamedSharedRoot_SelectsOnlyTheDeclaredPopulationForExistenceAndEdges(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureShared,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed
                .Set<NativeNode>("SelectedNodes")
                .AddRange(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    },
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 22,
                    });

            seed
                .Set<NativeNode>("UnselectedNodes")
                .AddRange(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    },
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 33,
                    });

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

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var excluded = await scope.ContainsNodeAsync(33, cancellationToken);
        var route = await scope
            .PathsBetween(11, 22)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.False(excluded);
        Assert.Equal(GraphPathOutcome.Found, route.Outcome);
        var path = Assert.IsType<GraphPath<long, long, SimpleEdgeKey<long>>>(route.Path);
        Assert.Single(path);
        Assert.Equal(11, path.Start.Key);
        Assert.Equal(22, path.End.Key);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command =>
                command.Sql.Contains("`UnselectedNodes`", StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`SelectedNodes`",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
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

        var fieldValues = new List<long>();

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
            command => command.Sql.Contains(
                "`Canonical`",
                StringComparison.Ordinal));

        Assert.Equal(
            field
                ? new long[] { 11, 22 }
                : [],
            fieldValues);

        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_DistinctSharedOriginalsClaimingOneIdentity_FailInsteadOfReturningABoolean(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureSharedBoth,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed
                .Set<NativeNode>("SelectedNodes")
                .Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    });

            seed
                .Set<NativeNode>("UnselectedNodes")
                .Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = 11,
                    });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()
            .ContainsNodeAsync(11, cancellationToken));

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.SourceIdentityConflict,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`SelectedNodes`",
                StringComparison.Ordinal));

        Assert.Contains(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "`UnselectedNodes`",
                StringComparison.Ordinal));

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    internal static async Task SeedCompositeAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();

        foreach (var scope in new[] { new NativeScopeKey(1, 7), new NativeScopeKey(2, 7), new NativeScopeKey(1, 8) })
        {
            seed.Add(
                new NativeCompositeInstance
                {
                    Tenant = scope.Tenant,
                    Graph = scope.Graph,
                });

            seed.AddRange(
                new NativeCompositeNode
                {
                    Tenant = scope.Tenant,
                    Graph = scope.Graph,
                    Kind = 2,
                    Local = "a",
                },
                new NativeCompositeNode
                {
                    Tenant = scope.Tenant,
                    Graph = scope.Graph,
                    Kind = 9,
                    Local = "b",
                });
        }

        seed.Add(
            new NativeCompositeEdge
            {
                Tenant = 1,
                Graph = 7,
                FromKind = 2,
                FromLocal = "a",
                ToKind = 9,
                ToLocal = "b",
            });

        await seed.SaveChangesAsync(cancellationToken);
    }
}
