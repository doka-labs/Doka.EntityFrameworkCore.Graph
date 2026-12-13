namespace Doka.Graph.Providers.Tests;

/// <summary>Checks scoped integer batches, including duplicates and failure after an earlier physical page.</summary>
public sealed class ProviderNamedEdgeBatchTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderNamedEdgeBatchTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_DuplicatesAcrossPages_PreservesInputMultiplicity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var operation = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .Mutations()
            .AddNamedEdges(Inputs(false));

        // Act
        var receipt = await operation.ExecuteAsync(cancellationToken);
        var count = await host
            .Set<BatchEdge>()
            .LongCountAsync(edge => edge.Scope == 1, cancellationToken);

        // Assert
        Assert.Equal(128, receipt.Added);
        Assert.Equal(2, receipt.AlreadyPresent);
        Assert.Equal(128, count);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task ExecuteAsync_ConflictingSecondPage_RollsBackFirstPage(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var operation = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .Mutations()
            .AddNamedEdges(Inputs(true));

        // Act
        var failure = await Record.ExceptionAsync(() => operation.ExecuteAsync(cancellationToken));
        var stored = await host
            .Set<BatchEdge>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.IdentityConflict,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            2,
            Assert.Single(stored)
                .Scope);

        Assert.Same(transaction, host.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(ProviderSchemaTests.Targets), MemberType = typeof(ProviderSchemaTests))]
    public async Task RemoveAsync_SelectionOverlapsAnotherGraph_PreservesItsOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .Mutations();

        await writer
            .AddNamedEdges(Inputs(false))
            .ExecuteAsync(cancellationToken);

        var selection = writer.EdgesWhere(edge => edge.Source == 1);

        // Act
        var receipt = await selection.RemoveAsync(cancellationToken);
        var stored = await host
            .Set<BatchEdge>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(128, receipt.Removed);
        Assert.Equal(
            2,
            Assert.Single(stored)
                .Scope);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(
        nameof(ProviderSuppliedIdentityTests.SuppliedKeyTargets),
        MemberType = typeof(ProviderSuppliedIdentityTests))]
    public async Task ExecuteAsync_UnmappedTriggerCreatesNextOwner_ReportsAlreadyPresent(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var trigger = database.Target.IsSqlite
            ? """
            CREATE TEMP TRIGGER extra_edge AFTER INSERT ON main."BatchEdge" WHEN NEW."Id" = 11
            BEGIN
                INSERT INTO "BatchEdge" ("Scope","Id","From","To") VALUES (1,12,1,2);
            END
            """
            : """
            CREATE FUNCTION extra_edge() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                INSERT INTO "BatchEdge" ("Scope","Id","From","To") VALUES (1,12,1,2);
                RETURN NEW;
            END $$;
            CREATE TRIGGER extra_edge AFTER INSERT ON "BatchEdge" FOR EACH ROW
                WHEN (NEW."Id" = 11) EXECUTE FUNCTION extra_edge()
            """;

        await host.Database.ExecuteSqlRawAsync(trigger, cancellationToken);
        var writer = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .Mutations();

        NamedEdgeInput<long, long>[] inputs = [new(11, new EdgeInput<long>(1, 2)), new(12, new EdgeInput<long>(1, 2))];

        // Act
        var receipt = await writer
            .AddNamedEdges(inputs)
            .ExecuteAsync(cancellationToken);

        var count = await host
            .Set<BatchEdge>()
            .LongCountAsync(edge => edge.Scope == 1, cancellationToken);

        // Assert
        Assert.Equal(1, receipt.Added);
        Assert.Equal(1, receipt.AlreadyPresent);
        Assert.Equal(2, count);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(
        nameof(ProviderSuppliedIdentityTests.SuppliedKeyTargets),
        MemberType = typeof(ProviderSuppliedIdentityTests))]
    public async Task RemoveAsync_UnmappedTriggerDeletesNextOwner_CountsOnlyDirectRemoval(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        await using var host = database.CreateContext<BatchContext>(options => new BatchContext(options));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        var writer = host
            .Graph<BatchGraph>()
            .InGraph(1L)
            .Mutations();

        NamedEdgeInput<long, long>[] inputs = [new(11, new EdgeInput<long>(1, 2)), new(12, new EdgeInput<long>(1, 2))];
        await writer
            .AddNamedEdges(inputs)
            .ExecuteAsync(cancellationToken);

        var trigger = database.Target.IsSqlite
            ? """
            CREATE TRIGGER remove_peer AFTER DELETE ON "BatchEdge" WHEN OLD."Scope" = 1
            BEGIN
                DELETE FROM "BatchEdge" WHERE "Scope" = 1 AND "Id" <> OLD."Id";
            END
            """
            : """
            CREATE FUNCTION remove_peer() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN
                DELETE FROM "BatchEdge" WHERE "Scope" = 1 AND "Id" <> OLD."Id";
                RETURN OLD;
            END $$;
            CREATE TRIGGER remove_peer AFTER DELETE ON "BatchEdge" FOR EACH ROW
                WHEN (OLD."Scope" = 1) EXECUTE FUNCTION remove_peer()
            """;

        await host.Database.ExecuteSqlRawAsync(trigger, cancellationToken);

        // Act
        var receipt = await writer
            .EdgesWhere(edge => edge.Source == 1)
            .RemoveAsync(cancellationToken);

        var stored = await host
            .Set<BatchEdge>()
            .AsNoTracking()
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(1, receipt.Removed);
        Assert.Equal(
            2,
            Assert.Single(stored)
                .Scope);
    }

    private static IEnumerable<NamedEdgeInput<long, long>> Inputs(
        bool conflict
    )
    {
        var edge = new EdgeInput<long>(1, 2);

        yield return new NamedEdgeInput<long, long>(1, edge);

        for (var index = 1; index <= 128; index++)
        {
            yield return new NamedEdgeInput<long, long>(index, edge);
        }

        yield return new NamedEdgeInput<long, long>(
            1,
            conflict
                ? new EdgeInput<long>(2, 1)
                : edge);
    }

    private static async Task SeedAsync(
        BatchContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.EnsureCreatedAsync(cancellationToken);
        for (var scope = 1; scope <= 2; scope++)
        {
            host.Add(new PairInstance { Id = scope });
            host.Add(
                new BatchNode
                {
                    Scope = scope,
                    Id = 1,
                });

            host.Add(
                new BatchNode
                {
                    Scope = scope,
                    Id = 2,
                });
        }

        host.Add(
            new BatchEdge
            {
                Scope = 2,
                Id = 1,
                From = 2,
                To = 1,
            });

        await host.SaveChangesAsync(cancellationToken);
        host.ChangeTracker.Clear();
    }

    private sealed class BatchContext : DbContext
    {
        internal BatchContext(
            DbContextOptions<BatchContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model
                .Entity<PairInstance>()
                .Property(row => row.Id)
                .ValueGeneratedNever();

            model
                .Entity<BatchNode>()
                .HasKey(row => new
                {
                    row.Scope,
                    row.Id,
                });

            model
                .Entity<BatchEdge>()
                .HasKey(row => new
                {
                    row.Scope,
                    row.Id,
                });

            model.HasGraph<BatchGraph>(graph =>
            {
                graph
                    .HasIdentity("providers.named-batch")
                    .IsDirected()
                    .IsMultigraph();

                graph.Instances<PairInstance>(instance => instance.HasGraphKey(row => row.Id));
                graph.Nodes<BatchNode>(node => node
                    .HasGraphKey(row => row.Scope)
                    .HasNodeKey(row => row.Id));

                graph.Edges<BatchEdge>(edge => edge
                    .HasGraphKey(row => row.Scope)
                    .HasEdgeKey(row => row.Id)
                    .HasSource(row => row.From)
                    .HasTarget(row => row.To));
            });
        }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class BatchGraph : GraphAccess<long, long, long>;

    private sealed class BatchNode
    {
        public long Scope { get; init; }
        public long Id { get; init; }
    }

    private sealed class BatchEdge
    {
        public long Scope { get; init; }
        public long Id { get; init; }
        public long From { get; init; }
        public long To { get; init; }
    }
}
