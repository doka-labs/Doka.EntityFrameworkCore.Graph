namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks ordinary EF persistence against a nonempty actual selected-footprint index.</summary>
public sealed class GraphHostProofUnrelatedSaveTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphHostProofUnrelatedSaveTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    public static TheoryData<string, string, bool> OrdinaryOperations
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();
            var targets = MariaDbTarget.Selected();
            string[] operations = ["add", "update", "delete"];

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                foreach (var operationValue in operations)
                {
                    cases.Add(targets[index].Alias, operationValue, false);
                    cases.Add(targets[index].Alias, operationValue, true);
                }
            }

            return cases;
        }
    }

    public static TheoryData<string, bool> SaveModes
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the selected native target list order when generating the fixture cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(OrdinaryOperations))]
    public async Task SaveChangesAsync_UnindexedHost_AddUpdateAndDeleteKeepNativeSyncAndAsyncSaves(
        string target,
        string operation,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        if (operation is not "add")
        {
            await using var seed = database.CreateContext();
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `RpOrdinaryRows` (`Id`, `Payload`) VALUES (11, 'before')",
                cancellationToken);
        }

        await using var context = database.CreateContext();
        var row = new OrdinaryRow
        {
            Id = 11,
            Payload = "after",
        };

        switch (operation)
        {
            case "add":
                context.Add(row);
                break;
            case "update":
                context.Attach(row);
                context
                    .Entry(row)
                    .Property(item => item.Payload)
                    .IsModified = true;

                break;
            case "delete":
                context.Remove(row);
                break;
            default:
                throw new InvalidOperationException("Unknown actual ordinary-save operation.");
        }

        var state = context.GetService<GraphHostProofScopeState>();
        using var observation = database.Probe.Observe();

        // Act
        var written = asynchronous
            ? await context.SaveChangesAsync(cancellationToken)

            // WHY: The theory must exercise the synchronous Host SaveChanges interception path separately.
            // ReSharper disable once MethodHasAsyncOverloadWithCancellation
            : context.SaveChanges();

        var saveCommands = database.Probe.Commands;
        await using var verify = database.CreateContext();
        var persisted = await verify
            .Set<OrdinaryRow>()
            .AsNoTracking()
            .SingleOrDefaultAsync(cancellationToken);

        // Assert
        Assert.Equal(1, written);
        Assert.False(state.Index.IsEmpty);
        Assert.Null(state.Index.Find(context.Model.FindEntityType(typeof(OrdinaryRow))!));
        Assert.Null(state.CurrentAttempt);
        Assert.NotEmpty(saveCommands);

        if (operation is "delete")
        {
            Assert.Null(persisted);
        }
        else
        {
            Assert.Equal(
                "after",
                Assert.IsType<OrdinaryRow>(persisted)
                    .Payload);
        }

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection()));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SaveChangesAsync_SelectedEntityPayloadOnly_UpdatePreservesManualSelectedFacts(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedNode(database, cancellationToken);
        await using var context = database.CreateContext();
        var node = await context
            .Set<NativeNode>()
            .SingleAsync(cancellationToken);

        node.Payload = "after";
        var state = context.GetService<GraphHostProofScopeState>();

        // Act
        var written = await context.SaveChangesAsync(cancellationToken);
        await using var verify = database.CreateContext();
        var persisted = await verify
            .Set<NativeNode>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(1, written);
        Assert.NotNull(state.Index.Find(context.Model.FindEntityType(typeof(NativeNode))!));
        Assert.Null(state.CurrentAttempt);
        Assert.Equal("after", persisted.Payload);
        Assert.Equal(1L, persisted.TenantId);
        Assert.Equal(11L, persisted.Id);
        Assert.Null(MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection()));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SaveChangesAsync_InitialSelectedInsertWithoutPreparedOwner_IsRejectedBeforeNativeSql(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (101)", cancellationToken);
        }

        await using var context = database.CreateContext();
        context.Add(
            new NativeNode
            {
                GraphId = 101,
                Id = 11,
                TenantId = 1,
                Enabled = true,
            });

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => context.SaveChangesAsync(cancellationToken));
        var commands = database.Probe.Commands;
        await using var verify = database.CreateContext();
        var count = await verify
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(commands);
        Assert.Equal(0, count);
        Assert.Null(
            context.GetService<GraphHostProofScopeState>()
                .CurrentAttempt);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SaveChangesAsync_Payload_UpdateWithStoreGeneratedSelectedVersionCannotTakeTheOrdinaryRoute(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureGenerated,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (101)", cancellationToken);
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `NativeNodes` (`GraphId`, `Id`, `Enabled`, `Payload`) VALUES (101, 11, TRUE, 'before')",
                cancellationToken);
        }

        await using var context = database.CreateContext();
        var node = await context
            .Set<NativeNode>()
            .SingleAsync(cancellationToken);

        node.Payload = "after";
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => context.SaveChangesAsync(cancellationToken));
        var commands = database.Probe.Commands;
        await using var verify = database.CreateContext();
        var persisted = await verify
            .Set<NativeNode>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(commands);
        Assert.Equal("before", persisted.Payload);
        Assert.Equal(6L, persisted.TenantId);
        Assert.Null(
            context.GetService<GraphHostProofScopeState>()
                .CurrentAttempt);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SaveChangesAsync_DeferredActualClientCascade_CannotAddSelectedDeletionToAnUnrelatedSave(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureCascade,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (101)", cancellationToken);
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `RpOrdinaryRows` (`Id`, `Payload`) VALUES (22, 'parent')",
                cancellationToken);

            await seed.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `NativeNodes` (`GraphId`, `Id`, `TenantId`, `Enabled`, `OrdinaryParentId`)
                VALUES (101, 11, 1, TRUE, 22)
                """,
                cancellationToken);
        }

        await using var context = database.CreateContext();
        context.ChangeTracker.CascadeDeleteTiming =
            CascadeTiming.OnSaveChanges;

        var parent = await context
            .Set<OrdinaryRow>()
            .SingleAsync(cancellationToken);

        var node = await context
            .Set<NativeNode>()
            .SingleAsync(cancellationToken);

        context.Remove(parent);
        var before = context.Entry(node)
            .State;

        var parentSelection = context
            .GetService<GraphHostProofScopeState>()
            .Index
            .Find(
                context.Entry(parent)
                    .Metadata);

        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(() => context.SaveChangesAsync(cancellationToken));
        var commands = database.Probe.Commands;
        var expanded = context.Entry(node)
            .State;

        await using var verify = database.CreateContext();
        var parentCount = await verify
            .Set<OrdinaryRow>()
            .CountAsync(cancellationToken);

        var nodeCount = await verify
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Null(parentSelection);
        Assert.Equal(EntityState.Unchanged, before);
        Assert.Equal(EntityState.Deleted, expanded);
        Assert.Equal(
            GraphQueryFailureReason.MissingExecutor,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(commands);
        Assert.Equal(1, parentCount);
        Assert.Equal(1, nodeCount);
        Assert.Null(
            context.GetService<GraphHostProofScopeState>()
                .CurrentAttempt);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SaveModes))]
    public async Task SaveChangesAsync_OrdinaryNativeFailure_KeepsHostExceptionWithoutInventingAGraphDisposition(
        string target,
        bool asynchronous
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureSelected,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            await seed.Database.ExecuteSqlRawAsync(
                "INSERT INTO `RpOrdinaryRows` (`Id`, `Payload`) VALUES (11, 'original')",
                cancellationToken);
        }

        await using var context = database.CreateContext();
        var row = new OrdinaryRow
        {
            Id = 11,
            Payload = "duplicate",
        };

        context.Add(row);
        using var observation = database.Probe.Observe();

        // Act
        var error = asynchronous
            ? await Record.ExceptionAsync(() => context.SaveChangesAsync(cancellationToken))

            // WHY: Record.Exception invokes this check synchronously before the captured resource is disposed.
            // ReSharper disable once AccessToDisposedClosure
            : Record.Exception(() => context.SaveChanges());

        var commands = database.Probe.Commands;
        await using var verify = database.CreateContext();
        var persisted = await verify
            .Set<OrdinaryRow>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        var native = Assert.IsType<DbUpdateException>(error);
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(native.InnerException)
                .Number);

        Assert.Equal("original", persisted.Payload);
        Assert.Equal(
            EntityState.Added,
            context.Entry(row)
                .State);

        Assert.NotEmpty(commands);
        Assert.Null(
            context.GetService<GraphHostProofScopeState>()
                .CurrentAttempt);

        Assert.Null(MySqlGraphSessionLease.PeekAuthority(context.Database.GetDbConnection()));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    private static async Task SeedNode(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.ExecuteSqlRawAsync("INSERT INTO `NativeGraphs` (`Id`) VALUES (101)", cancellationToken);
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `NativeNodes` (`GraphId`, `Id`, `TenantId`, `Enabled`, `Payload`)
            VALUES (101, 11, 1, TRUE, 'before')
            """,
            cancellationToken);
    }

    private static void ConfigureSelected(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node =>
            node.HasVersion(row => row.TenantId)));

        model
            .Entity<OrdinaryRow>()
            .ToTable("RpOrdinaryRows")
            .HasKey(row => row.Id);

        model
            .Entity<OrdinaryRow>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<OrdinaryRow>()
            .Property(row => row.Payload)
            .HasMaxLength(128);
    }

    private static void ConfigureGenerated(
        ModelBuilder model
    )
    {
        ConfigureSelected(model);
        model
            .Entity<NativeNode>()
            .Property(row => row.TenantId)
            .HasComputedColumnSql("CHAR_LENGTH(`Payload`)", stored: true);
    }

    private static void ConfigureCascade(
        ModelBuilder model
    )
    {
        ConfigureSelected(model);
        model
            .Entity<NativeNode>()
            .Property<long?>("OrdinaryParentId");

        model
            .Entity<NativeNode>()
            .HasOne<OrdinaryRow>()
            .WithMany()
            .HasForeignKey("OrdinaryParentId")
            .OnDelete(DeleteBehavior.ClientCascade);
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class OrdinaryRow
    {
        public long Id { get; set; }
        public string? Payload { get; set; }
    }
}
