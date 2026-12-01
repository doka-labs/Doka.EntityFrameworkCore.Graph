namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphLocalEdgeMutationTests
{
    /// <summary>
    /// Consumes an actual SQL default or an unmapped computed destination without Host initialization.
    /// </summary>
    [Theory]
    [MemberData(nameof(ServerCreationCases))]
    public async Task AddEdgeAsync_PublicCreation_ConsumesActualSqlDefaultOrUnmappedComputedData(
        string target,
        bool computed,
        bool typed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        Action<ModelBuilder> configure = computed
            ? ConfigureComputed
            : ConfigureSqlDefault;

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken:
            cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<LocalGraph>()
            .InGraph(7L)
            .Mutations();

        var input = new OptionalValues(0);
        using var observation = database.Probe.Observe();

        // Act
        var receipt = typed
            ? await writer
                .WithData(OptionalData)
                .AddEdgeAsync(
                    new EdgeInput<long>(1L, 2L),
                    input,
                    cancellationToken)
            : await writer.AddEdgeAsync(1L, 2L, cancellationToken);

        var payload = await host
            .Set<NativeEdge>()
            .Select(row => row.Payload)
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(
            computed
                ? "1:2"
                : "sql-fallback",
            payload);

        Assert.Equal(
            typed && !computed
                ? 1
                : 0,
            input.PayloadReads);

        Assert.Equal(
            typed
                ? 1
                : 0,
            input.TenantReads);

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        var insert = Assert.Single(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));

        Assert.DoesNotContain("`Payload`", insert.Sql, StringComparison.Ordinal);
    }

    /// <summary>Writes the actual principal foreign keys without substituting public Guid identities.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicReferenceEndpoint_AddUsesTheProtectedPhysicalPrincipals(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            NativeGraphDefinitions.ConfigureJoined,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var source = new NativeJoinedNode
        {
            GraphId = 7L,
            PublicId = Guid.NewGuid(),
        };

        var destination = new NativeJoinedNode
        {
            GraphId = 7L,
            PublicId = Guid.NewGuid(),
        };

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7L });
            setup.AddRange(source, destination);
            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<NativeJoinedGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(source.PublicId, destination.PublicId, cancellationToken);
        var stored = await host
            .Set<NativeJoinedEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.StorageId,
                row.FromStorageId,
                row.ToStorageId,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(source.PublicId, receipt.Edge.Source);
        Assert.Equal(destination.PublicId, receipt.Edge.Target);
        Assert.True(stored.StorageId > 0L);
        Assert.Equal(source.StorageId, stored.FromStorageId);
        Assert.Equal(destination.StorageId, stored.ToStorageId);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Returns stored converted key representatives after native case and accent equality.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicConvertedEndpoint_AddReturnsNativeCanonicalRepresentatives(
        string target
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

        await using (var setup = database.CreateContext())
        {
            setup.Add(new NativeGraphInstance { Id = 7L });
            setup.AddRange(
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Caf\u00e9"),
                },
                new NativeConvertedNode
                {
                    GraphId = 7L,
                    Id = new NativeCode("Fin"),
                });

            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<NativeConvertedGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(new NativeCode("CAFE"), new NativeCode("FIN"), cancellationToken);
        var stored = await host
            .Set<NativeConvertedEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.From,
                row.To,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(new NativeCode("Caf\u00e9"), receipt.Edge.Source);
        Assert.Equal(new NativeCode("Fin"), receipt.Edge.Target);
        Assert.Equal(new NativeCode("Caf\u00e9"), stored.From);
        Assert.Equal(new NativeCode("Fin"), stored.To);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Writes every graph and endpoint component through its actual mapped property.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicComposite_AddKeepsCompleteScopeAndEndpointComponents(
        string target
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

        await using (var setup = database.CreateContext())
        {
            setup.Add(
                new NativeCompositeInstance
                {
                    Tenant = 1L,
                    Graph = 7L,
                });

            setup.AddRange(
                new NativeCompositeNode
                {
                    Tenant = 1L,
                    Graph = 7L,
                    Kind = 2,
                    Local = "a",
                },
                new NativeCompositeNode
                {
                    Tenant = 1L,
                    Graph = 7L,
                    Kind = 9,
                    Local = "b",
                });

            await setup.SaveChangesAsync(cancellationToken);
        }

        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var graphKey = new NativeScopeKey(1L, 7L);
        var from = new NativeNodeKey(2, "a");
        var to = new NativeNodeKey(9, "b");
        var writer = host
            .Graph<NativeCompositeGraph>()
            .InGraph(graphKey)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var receipt = await writer.AddEdgeAsync(from, to, cancellationToken);
        var stored = await host
            .Set<NativeCompositeEdge>()
            .AsNoTracking()
            .Select(row => new
            {
                row.Tenant,
                row.Graph,
                row.FromKind,
                row.FromLocal,
                row.ToKind,
                row.ToLocal,
            })
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphAddOutcome.Added, receipt.Outcome);
        Assert.Equal(graphKey, receipt.Edge.Graph.Key);
        Assert.Equal(from, receipt.Edge.Source);
        Assert.Equal(to, receipt.Edge.Target);
        Assert.Equal(1L, stored.Tenant);
        Assert.Equal(7L, stored.Graph);
        Assert.Equal(2, stored.FromKind);
        Assert.Equal("a", stored.FromLocal);
        Assert.Equal(9, stored.ToKind);
        Assert.Equal("b", stored.ToLocal);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// Rejects a stale Rule baseline rather than treating old ordinary membership as current authority.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task AddEdgeAsync_PublicSelectedProof_RejectsChangedOldRuleBaselineBeforeOriginalDml(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureProof,
            accessRuleFilter: true,
            hostFilters: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedProofAsync(host, advance: true, cancellationToken);

        // WHY: OFF reaches Graph's baseline comparison; the separate ON case preserves the
        // native conflict that can abort the Host before that comparison is possible.
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var baseline = await host
            .Set<LocalProofOwner>()
            .Select(row => row.Revision)
            .SingleAsync(cancellationToken);

        await using var writer = database.CreateContext();
        await writer.Database.ExecuteSqlRawAsync(
            "DELETE FROM `NativeAccessRules` WHERE `GraphId` = 7 AND `NodeId` = 2",
            cancellationToken);

        var graph = host
            .Graph<LocalProofGraph>()
            .InGraph(7L)
            .Mutations();

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(() => graph.AddEdgeAsync(1L, 2L, cancellationToken));

        // Assert
        // WHY: The message must remain null-safe when the type predicate fails before Assert.True returns.
        // ReSharper disable once ConditionalAccessQualifierIsNonNullableAccordingToAPIContract
        Assert.True(failure is GraphMutationRejectedException, failure?.ToString());
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal("state-1001", baseline);
        Assert.DoesNotContain(
            database.Probe.Commands,
            command => command.Sql
                .StartsWith("INSERT INTO `NativeEdges`", StringComparison.Ordinal));
    }
}
