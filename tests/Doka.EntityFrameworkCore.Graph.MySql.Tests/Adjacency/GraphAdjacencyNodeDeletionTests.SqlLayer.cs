namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencyNodeDeletionTests
{
    /// <summary>Changes either side of an otherwise valid delete trigger's relationship.</summary>
    public static TheoryData<string, bool> CascadeDriftCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            foreach (var target in SqlLayerForeignKeyTargets)
            {
                cases.Add(target.Data, false);
                cases.Add(target.Data, true);
            }

            return cases;
        }
    }

    /// <summary>Exercises the default MySQL foreign key implementation on the actual server.</summary>
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlLayerForeignKeyTargets))]
    public async Task NodeDelete_GuardedSqlLayerCascades_PreservesReferentialIntegrity(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateSqlLayerDatabaseAsync(target, cancellationToken);
        await using var host = new ProtectedCascadeContext(Configure<ProtectedCascadeContext>(database));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        await DeleteNodeAsync(host, "raw-sql", 2, cancellationToken);
        var remainingNodes = await CountAsync(host, "DeletionNodes", cancellationToken);
        var remainingEdges = await CountAsync(host, "DeletionEdges", cancellationToken);
        var remainingOwners = await CountAsync(host, "CascadeAdjacencyMultiOwner", cancellationToken);
        var remainingArcs = await CountAsync(host, "CascadeAdjacencyMultiArc", cancellationToken);

        // Assert
        Assert.Equal(2L, remainingNodes);
        Assert.Equal(0L, remainingEdges);
        Assert.Equal(0L, remainingOwners);
        Assert.Equal(0L, remainingArcs);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlLayerForeignKeyTargets))]
    public async Task EdgeDelete_GuardedOriginal_RemovesOnlyItsOwnWitness(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateSqlLayerDatabaseAsync(target, cancellationToken);
        await using var host = new ProtectedCascadeContext(Configure<ProtectedCascadeContext>(database));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        await host.Database.ExecuteSqlRawAsync("DELETE FROM DeletionEdges WHERE Id=1", cancellationToken);
        var remainingEdges = await CountAsync(host, "DeletionEdges", cancellationToken);
        var remainingOwners = await CountAsync(host, "CascadeAdjacencyMultiOwner", cancellationToken);
        var remainingArcs = await CountAsync(host, "CascadeAdjacencyMultiArc", cancellationToken);
        var reached = await Scope<CascadeGraph>(host)
            .ReachableFrom(2L)
            .Select(node => node.Key)
            .ToListAsync(cancellationToken);

        // Assert
        Assert.Equal(1L, remainingEdges);
        Assert.Equal(1L, remainingOwners);
        Assert.Equal(1L, remainingArcs);
        Assert.Equal(new long[] { 3 }, reached);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlLayerForeignKeyTargets))]
    public async Task RebuildAsync_MissingCleanupTrigger_RejectsDriftBeforePublication(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateSqlLayerDatabaseAsync(target, cancellationToken);
        await using var host = new ProtectedCascadeContext(Configure<ProtectedCascadeContext>(database));
        await SeedAsync(host, cancellationToken);
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = """
        SELECT TRIGGER_NAME FROM information_schema.TRIGGERS
        WHERE TRIGGER_SCHEMA=DATABASE() AND EVENT_OBJECT_TABLE='DeletionEdges'
        """;

        var trigger = Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
        command.CommandText = $"DROP TRIGGER {host.GetService<ISqlGenerationHelper>().DelimitIdentifier(trigger)}";
        await command.ExecuteNonQueryAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host.RebuildAsync(cancellationToken));
        var retainedOwners = await CountAsync(host, "CascadeAdjacencyMultiOwner", cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejected.Reason);
        Assert.Equal(2L, retainedOwners);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(CascadeDriftCases))]
    public async Task RebuildAsync_ReboundForeignKey_RejectsDriftBeforePublication(
        string target,
        bool original
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateSqlLayerDatabaseAsync(target, cancellationToken);
        await using var host = new ProtectedCascadeContext(Configure<ProtectedCascadeContext>(database));
        await SeedAsync(host, cancellationToken);
        await RebindAsync(host, original, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => host.RebuildAsync(cancellationToken));
        var retainedOwners = await CountAsync(host, "CascadeAdjacencyMultiOwner", cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, rejected.Reason);
        Assert.Equal(2L, retainedOwners);
    }

    private static async Task RebindAsync(
        DeletionContext host,
        bool original,
        CancellationToken cancellationToken
    )
    {
        await host.Database.OpenConnectionAsync(cancellationToken);
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        var table = original
            ? "CascadeAdjacencyMultiOwner"
            : "DeletionEdges";

        var parent = original
            ? "DeletionEdges"
            : "DeletionNodes";

        var column = original
            ? "L0"
            : "FromId";

        command.CommandText = $"""
            SELECT CONSTRAINT_NAME FROM information_schema.KEY_COLUMN_USAGE
            WHERE TABLE_SCHEMA=DATABASE() AND TABLE_NAME='{table}' AND REFERENCED_TABLE_NAME='{parent}'
                AND COLUMN_NAME='{column}'
            """;

        var name = Assert.IsType<string>(await command.ExecuteScalarAsync(cancellationToken));
        var identifier = host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(name);

        command.CommandText = $"ALTER TABLE {table} DROP FOREIGN KEY {identifier}";
        await command.ExecuteNonQueryAsync(cancellationToken);

        // WHY: Both replacement columns happen to contain valid values on this seed. Preserve
        // the names and delete actions so only a comparison of the actual tuple detects drift.
        if (original)
        {
            command.CommandText = "ALTER TABLE DeletionEdges ADD UNIQUE INDEX replacement (FromId)";
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var clause = original
            ? "FOREIGN KEY (L0) REFERENCES DeletionEdges(FromId) ON DELETE RESTRICT"
            : "FOREIGN KEY (Id) REFERENCES DeletionNodes(Id) ON DELETE CASCADE";

        command.CommandText = $"ALTER TABLE {table} ADD CONSTRAINT {identifier} {clause}";
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlLayerForeignKeyTargets))]
    public async Task NodeDelete_OneSqlLayerPath_PreservesTheOtherOriginalWithoutTriggers(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateSqlLayerDatabaseAsync(target, cancellationToken);
        await using var host = new SingleCascadeContext(Configure<SingleCascadeContext>(database));
        await SeedAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // Act
        await DeleteNodeAsync(host, "host-save", 1, cancellationToken);
        var remainingEdges = await CountAsync(host, "DeletionEdges", cancellationToken);
        var remainingOwners = await CountAsync(host, "SingleAdjacencyMultiOwner", cancellationToken);
        var remainingArcs = await CountAsync(host, "SingleAdjacencyMultiArc", cancellationToken);

        // Assert
        Assert.Equal(1L, remainingEdges);
        Assert.Equal(1L, remainingOwners);
        Assert.Equal(1L, remainingArcs);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlLayerForeignKeyTargets))]
    public async Task MigrateAsync_LegacyAdjacency_AdmitsTheGuardedLayout(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateSqlLayerDatabaseAsync(target, cancellationToken);
        await using var legacy = new CascadeContext(Configure<CascadeContext>(database));
        await using var guarded = new ProtectedCascadeContext(Configure<ProtectedCascadeContext>(database));
        await legacy.Database.EnsureCreatedAsync(cancellationToken);

        // Act
        await ApplyMigrationAsync(legacy, guarded, cancellationToken);
        await SeedAsync(guarded, cancellationToken);
        await using var transaction = await guarded.Database.BeginTransactionAsync(cancellationToken);
        var seededOwners = await CountAsync(guarded, "CascadeAdjacencyMultiOwner", cancellationToken);

        // Assert
        Assert.Equal(2L, seededOwners);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(SqlLayerForeignKeyTargets))]
    public async Task MigrateAsync_GuardedRollback_RemovesGuardsAndRejectsLegacyLayout(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateSqlLayerDatabaseAsync(target, cancellationToken);
        await using var legacy = new CascadeContext(Configure<CascadeContext>(database));
        await using var guarded = new ProtectedCascadeContext(Configure<ProtectedCascadeContext>(database));
        await guarded.Database.EnsureCreatedAsync(cancellationToken);

        // Act
        await ApplyMigrationAsync(guarded, legacy, cancellationToken);
        await using var transaction = await legacy.Database.BeginTransactionAsync(cancellationToken);
        await using var command = legacy
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = transaction.GetDbTransaction();
        command.CommandText = "SELECT COUNT(*) FROM information_schema.TRIGGERS WHERE TRIGGER_SCHEMA=DATABASE()";
        var remainingTriggers = await command.ExecuteScalarAsync(cancellationToken);
        var rebuildFailure = await Record.ExceptionAsync(() => legacy.RebuildAsync(cancellationToken));

        // Assert
        Assert.Equal(0L, Convert.ToInt64(remainingTriggers, CultureInfo.InvariantCulture));
        var error = Assert.IsType<GraphQueryException>(rebuildFailure);
        Assert.Equal(GraphQueryFailureReason.UnsupportedCombination, error.Reason);
    }

    private static async Task ApplyMigrationAsync(
        DeletionContext before,
        DeletionContext after,
        CancellationToken cancellationToken
    )
    {
        var source = before.GetService<IDesignTimeModel>()
            .Model;

        var target = after.GetService<IDesignTimeModel>()
            .Model;

        var operations = after
            .GetService<IMigrationsModelDiffer>()
            .GetDifferences(source.GetRelationalModel(), target.GetRelationalModel());

        var commands = after
            .GetService<IMigrationsSqlGenerator>()
            .Generate(operations, target);

        var connection = after.GetService<IRelationalConnection>();

        foreach (var command in commands)
        {
            await command.ExecuteNonQueryAsync(connection, cancellationToken: cancellationToken);
        }
    }

    private static DbContextOptions<TContext> Configure<TContext>(
        NativeDatabase database
    )
        where TContext : DeletionContext
    {
        var builder = new DbContextOptionsBuilder<TContext>();
        database.ConfigureOptions(builder, pooling: false, reset: true);

        return builder.Options;
    }

    private sealed class ProtectedCascadeContext : CascadeContext
    {
        internal ProtectedCascadeContext(
            DbContextOptions<ProtectedCascadeContext> options
        ) : base(options) { }

        protected override void OnModelCreating(
            ModelBuilder model
        )
        {
            model.UseMySqlGraphCascadeGuards();
            base.OnModelCreating(model);
        }
    }
}
