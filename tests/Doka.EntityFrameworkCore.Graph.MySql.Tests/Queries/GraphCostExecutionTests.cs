namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks public exact-cost terminals and setters against independent literal native originals.</summary>
public sealed class GraphCostExecutionTests
{
    private static readonly GraphCosts<long> s_longCosts = GraphCosts.Int64("cost.long");
    private static readonly GraphCosts<decimal> s_decimalCosts = GraphCosts.Decimal("cost.decimal");
    private static readonly GraphSignedCosts<long> s_signedLongCosts = GraphCosts.SignedInt64("cost.signed.long");

    private static readonly GraphSignedCosts<decimal> s_signedDecimalCosts =
        GraphCosts.SignedDecimal("cost.signed.decimal");

    private readonly GraphDatabaseFixture _fixture;

    public GraphCostExecutionTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Finds exact integer and decimal winners and minimizes hops beneath equal costs.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_ExactNativeValuesAndCostThenHopWinners_MatchLiteralOracles(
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
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`,`LongCost`,`DecimalCost`)
            VALUES
            (1,1,2,9007199254740993,0.1),(2,2,4,0,0.2),(3,1,4,9007199254740992,0.30000000000000000001),(4,1,
            3,9223372036854775807,5),(5,3,4,9223372036854775807,5)
            """,
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `CostEdges` SET `SignedLong` = 0, `SignedDecimal` = 0 WHERE `Id` = 1",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var integer = await scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var fraction = await scope
            .WithCosts(s_decimalCosts)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var signedInteger = await scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var signedFraction = await scope
            .WithCosts(s_signedDecimalCosts)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        var self = await scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 1)
            .MinimumAsync(cancellationToken);

        var absent = await scope
            .WithCosts(s_longCosts)
            .PathsBetween(4, 1)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.True(integer.TryGetPath(out var integerPath));
        Assert.Equal(9007199254740992L, integerPath.Cost);
        Assert.Equal(3L, integerPath.Path[0].Edge.Key);
        Assert.True(fraction.TryGetPath(out var fractionPath));
        Assert.Equal(0.3m, fractionPath.Cost);
        Assert.Equal(
            new long[] { 1, 2 },
            Enumerable
                .Range(0, fractionPath.Count)
                .Select(index => fractionPath.Path[index].Edge.Key));

        Assert.True(signedInteger.TryGetPath(out var signedIntegerPath));
        Assert.Equal(1L, signedIntegerPath.Cost);
        Assert.Equal(1, signedIntegerPath.Count);
        Assert.True(signedFraction.TryGetPath(out var signedFractionPath));
        Assert.Equal(1m, signedFractionPath.Cost);
        Assert.Equal(1, signedFractionPath.Count);
        Assert.Equal(0L, self.Path!.Cost);
        Assert.Equal(0, self.Path.Count);
        Assert.False(absent.TryGetPath(out var missing));
        Assert.Null(missing);
        AssertOwnership(database, host, transaction);
    }

    /// <summary>Checks hidden invalid values before a cheap direct route can produce early success.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_CompleteContract_RejectsHiddenNegativeAndMissingCostsButHonorsNativeAdmission(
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
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`,`LongCost`) VALUES (1,1,2,0),(2,3,4,-1)""",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var negative = await Assert.ThrowsAsync<GraphCostContractException>(() => scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken));

        await Assert.ThrowsAsync<GraphCostContractException>(() => scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 1)
            .MinimumAsync(cancellationToken));

        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `CostEdges` SET `LongCost` = NULL WHERE `Id` = 2",
            cancellationToken);

        var missing = await Assert.ThrowsAsync<GraphCostContractException>(() => scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken));

        var filtered = await scope
            .WhereTraversalEdges(edge => edge.Key == 1L)
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphCostFailureReason.NegativeValue, negative.CostReason);
        Assert.Equal(GraphCostFailureReason.MissingValue, missing.CostReason);
        Assert.Equal(0L, filtered.Path!.Cost);
        AssertOwnership(database, host, transaction);
    }

    /// <summary>Separates relevant cycles, irrelevant branches and final winning range failures.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_SignedRelevanceAndFinalWinningRange_UseExistingCoreSemantics(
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
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`,`SignedLong`)
            VALUES (1,1,2,5),(2,1,3,0),(3,3,3,-1),(4,2,4,9223372036854775807)
            """,
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var finite = await scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var cycle = await scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 3)
            .MinimumAsync(cancellationToken);

        var range = await Assert.ThrowsAsync<GraphCostRangeException>(() => scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphSignedCostOutcome.Found, finite.Outcome);
        Assert.Equal(5L, finite.Path!.Cost);
        Assert.Equal(GraphSignedCostOutcome.NoFiniteMinimum, cycle.Outcome);
        Assert.False(cycle.TryGetPath(out var cyclePath));
        Assert.Null(cyclePath);
        Assert.NotNull(range);
        AssertOwnership(database, host, transaction);
    }

    /// <summary>Maintains explicit unknown exploration, exact budget faults and original cancellation tokens.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExploreMinimumAsync_BudgetAndCancellation_DoNotBecomeNegativeProofsOrLeakedResources(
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
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`) VALUES (1,1,2)",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural()
            .WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 0 });

        var query = scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2);

        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        using var observation = database.Probe.Observe();

        // Act
        var explored = await query.ExploreMinimumAsync(cancellationToken);
        await Assert.ThrowsAsync<GraphBudgetExceededException>(() => query.MinimumAsync(cancellationToken));
        var cancellation =
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => query.MinimumAsync(canceled.Token));

        // Assert
        Assert.False(explored.IsComplete);
        Assert.Null(explored.ProvenResult);
        Assert.Null(explored.Candidate);
        Assert.Equal(canceled.Token, cancellation.CancellationToken);
        AssertOwnership(database, host, transaction);
    }

    /// <summary>Sets typed values with actual no-op/version/group effects and Host rollback ownership.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task SetAsync_TypedSet_PreservesVersionsNoopsDirectEffectsAndOuterRollback(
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
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`) VALUES (1,1,2)",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        await scope
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = scope.Mutations();
        var before = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        GraphDirectEdgeChangeKind? effect = null;

        // Act
        var unchanged = await writer
            .Edge(1)
            .IfVersion(before)
            .WithCosts(s_longCosts)
            .SetAsync(1L, cancellationToken);

        var same = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        await writer
            .WithDirectChanges()
            .ExecuteAsync(
                async (group, callbackCancellationToken) =>
                {
                    await group
                        .Edge(1)
                        .IfVersion(before)
                        .WithCosts(s_longCosts)
                        .SetAsync(9007199254740993L, callbackCancellationToken);

                    await group
                        .Edge(1)
                        .WithCosts(s_decimalCosts)
                        .SetAsync(0.1234567890123456789m, callbackCancellationToken);
                },
                async (effects, callbackCancellationToken) =>
                {
                    var rows = await effects.DirectEdges!.ToListAsync(callbackCancellationToken);
                    Assert.Equal(2, rows.Count);
                    Assert.All(rows, row => Assert.Equal(GraphDirectEdgeChangeKind.DataChanged, row.Kind));
                    effect = rows[0].Kind;
                },
                cancellationToken);

        var after = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        await Assert.ThrowsAsync<GraphMutationRejectedException>(() => writer
            .Edge(1)
            .IfVersion(before)
            .WithCosts(s_longCosts)
            .SetAsync(9007199254740993L, cancellationToken));

        var integer = await scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var fraction = await scope
            .WithCosts(s_decimalCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        await transaction.RollbackAsync(cancellationToken);

        // Assert
        Assert.Equal(GraphChangeOutcome.Unchanged, unchanged.Outcome);
        Assert.Equal(before.Export(), same.Export());
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(GraphDirectEdgeChangeKind.DataChanged, effect);
        Assert.Equal(9007199254740993L, integer.Path!.Cost);
        Assert.Equal(0.1234567890123456789m, fraction.Path!.Cost);
        Assert.Equal(
            1L,
            await host
                .Set<CostEdge>()
                .Select(row => row.LongCost)
                .SingleAsync(cancellationToken));

        Assert.Equal(
            1m,
            await host
                .Set<CostEdge>()
                .Select(row => row.DecimalCost)
                .SingleAsync(cancellationToken));

        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>Inspects the complete selected type/sign/role request without native IO.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectSupport_SupportInspectionAndExecution_ShareSelectedRoleQualification(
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
        using var observation = database.Probe.Observe();
        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        var wrongSign = scope
            .WithCosts(GraphCosts.Int64("cost.signed.long"))
            .PathsBetween(1, 2);

        var wrongType = scope
            .WithCosts(GraphCosts.Decimal("cost.long"))
            .PathsBetween(1, 2);

        var missing = scope
            .WithCosts(GraphCosts.Int64("absent"))
            .PathsBetween(1, 2);

        // Act
        var supported = scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .InspectSupport();

        var signed = scope
            .WithCosts(s_signedDecimalCosts)
            .PathsBetween(1, 2)
            .InspectSupport(CostQueryOperation.ExploreMinimum);

        var wrongSignSupport = wrongSign.InspectSupport();
        var wrongTypeSupport = wrongType.InspectSupport();
        var missingSupport = missing.InspectSupport();
        var setter = scope
            .Mutations()
            .Edge(1)
            .WithCosts(s_longCosts)
            .InspectSupport();

        var missingSetter = scope
            .Mutations()
            .Edge(1)
            .WithCosts(GraphCosts.Int64("absent"))
            .InspectSupport();

        await Assert.ThrowsAsync<GraphQueryException>(() => wrongSign.MinimumAsync(cancellationToken));
        await Assert.ThrowsAsync<GraphQueryException>(() => wrongType.MinimumAsync(cancellationToken));
        await Assert.ThrowsAsync<GraphQueryException>(() => missing.MinimumAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, supported.Status);
        Assert.Equal(GraphSupportStatus.Conditional, signed.Status);
        Assert.Equal(GraphSupportStatus.Unsupported, wrongSignSupport.Status);
        Assert.Equal(GraphSupportStatus.Unsupported, wrongTypeSupport.Status);
        Assert.Equal(GraphSupportStatus.Unsupported, missingSupport.Status);
        Assert.Equal(GraphSupportStatus.Conditional, setter.Status);
        Assert.Equal(GraphSupportStatus.Unsupported, missingSetter.Status);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(
            ConnectionState.Closed,
            host.Database.GetDbConnection()
                .State);
    }

    /// <summary>Cancels after actual selected-role native execution and releases its real reader.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_CancellationAfterNativeCostProjection_PreservesTokenAndReaderOwnership(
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

        using var canceled = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var interceptor = new CancelCostProjection(canceled);
        await using var host = database.CreateContext(interceptor: interceptor);
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`) VALUES (1,1,2)",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();
        interceptor.Armed = true;

        // Act
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(canceled.Token));

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Equal(canceled.Token, failure.CancellationToken);
        AssertOwnership(database, host, transaction);
    }

    /// <summary>Rejects a removed incarnation even after the same logical edge and cost return.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task RemoveAsync_CostSetRechecksOriginalIncarnationAfter_RemoveAndReinsert(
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
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`) VALUES (1,1,2)",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        await scope
            .Maintenance()
            .InitializePrivateProofsAsync(cancellationToken);

        var writer = scope.Mutations();
        var before = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        // Act
        await writer
            .Edge(1)
            .RemoveAsync(cancellationToken);

        await writer
            .Edge(1)
            .EnsureAsync(new EdgeInput<long>(1, 2), cancellationToken);

        var after = await writer
            .Edge(1)
            .ReadVersionAsync(cancellationToken);

        await Assert.ThrowsAsync<GraphMutationRejectedException>(() => writer
            .Edge(1)
            .IfVersion(before)
            .WithCosts(s_longCosts)
            .SetAsync(1L, cancellationToken));

        var valid = await writer
            .Edge(1)
            .IfVersion(after)
            .WithCosts(s_longCosts)
            .SetAsync(1L, cancellationToken);

        await writer
            .Edge(1)
            .WithCosts(s_signedLongCosts)
            .SetAsync(-3L, cancellationToken);

        await writer
            .Edge(1)
            .WithCosts(s_signedDecimalCosts)
            .SetAsync(-0.1234567890123456789m, cancellationToken);

        var signed = await scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var fraction = await scope
            .WithCosts(s_signedDecimalCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.NotEqual(before.Export(), after.Export());
        Assert.Equal(GraphChangeOutcome.Unchanged, valid.Outcome);
        Assert.Equal(-3L, signed.Path!.Cost);
        Assert.Equal(-0.1234567890123456789m, fraction.Path!.Cost);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
    }

    /// <summary>Retains unmapped-source originals as missing costs and applies the same native admission.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task InspectSupport_PartialRoleSources_PreserveMissingValuesAndSignedTargetRelevance(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigurePartial,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await SeedAsync(host, cancellationToken);
        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`) VALUES (1,1,2)",
            cancellationToken);

        await host.Database.ExecuteSqlRawAsync(
            "INSERT INTO `UnpricedEdges` (`Id`,`FromId`,`ToId`) VALUES (100,3,4)",
            cancellationToken);

        await using var transaction =
            await host.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);

        var scope = host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural();

        using var observation = database.Probe.Observe();

        // Act
        var support = scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .InspectSupport();

        var missing = await Assert.ThrowsAsync<GraphCostContractException>(() => scope
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken));

        var filtered = await scope
            .WhereTraversalEdges(edge => edge.Key < 10)
            .WithCosts(s_longCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var signed = await scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 2)
            .MinimumAsync(cancellationToken);

        var relevant = await Assert.ThrowsAsync<GraphCostContractException>(() => scope
            .WithCosts(s_signedLongCosts)
            .PathsBetween(3, 4)
            .MinimumAsync(cancellationToken));

        // Assert
        Assert.Equal(GraphSupportStatus.Conditional, support.Status);
        Assert.Equal(GraphCostFailureReason.MissingValue, missing.CostReason);
        Assert.Equal(1L, filtered.Path!.Cost);
        Assert.Equal(GraphSignedCostOutcome.Found, signed.Outcome);
        Assert.Equal(GraphCostFailureReason.MissingValue, relevant.CostReason);
        AssertOwnership(database, host, transaction);
    }

    private static async Task SeedAsync(
        NativeContext host,
        CancellationToken cancellationToken
    ) => await host.Database.ExecuteSqlRawAsync(
        "INSERT INTO `CostNodes` (`Id`) VALUES (1),(2),(3),(4)",
        cancellationToken);

    private static void AssertOwnership(
        NativeDatabase database,
        NativeContext host,
        IDbContextTransaction transaction
    )
    {
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(host.ChangeTracker.Entries());
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            host.Database.GetDbConnection()
                .State);
    }

    internal static void Configure(
        ModelBuilder model
    )
    {
        model
            .Entity<CostNode>()
            .ToTable("CostNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CostNode>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CostEdge>()
            .ToTable("CostEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<CostEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<CostEdge>()
            .Property(row => row.LongCost)
            .HasDefaultValue(1L);

        model
            .Entity<CostEdge>()
            .Property(row => row.DecimalCost)
            .HasPrecision(65, 20)
            .HasDefaultValue(1m);

        model
            .Entity<CostEdge>()
            .Property(row => row.SignedLong)
            .HasDefaultValue(1L);

        model
            .Entity<CostEdge>()
            .Property(row => row.SignedDecimal)
            .HasPrecision(65, 20)
            .HasDefaultValue(1m);

        model.HasGraph<CostGraph>(graph =>
        {
            graph
                .HasIdentity("native.cost.exact")
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges()
                .FixedInstance(7L)
                .PrivateInstanceProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("CostInstanceProofs"));

            graph.HostNodes<CostNode>(node => node
                .HasNodeKey(row => row.Id)
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("CostNodeProofs")));

            graph.Edges<CostEdge>(edge => edge
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId)
                .Costs(
                    s_longCosts,
                    cost => cost
                        .Read(row => row.LongCost!.Value)
                        .WriteTo(row => row.LongCost))
                .Costs(
                    s_decimalCosts,
                    cost => cost
                        .Read(row => row.DecimalCost!.Value)
                        .WriteTo(row => row.DecimalCost))
                .Costs(
                    s_signedLongCosts,
                    cost => cost
                        .Read(row => row.SignedLong!.Value)
                        .WriteTo(row => row.SignedLong))
                .Costs(
                    s_signedDecimalCosts,
                    cost => cost
                        .Read(row => row.SignedDecimal!.Value)
                        .WriteTo(row => row.SignedDecimal))
                .PrivateProofs(proof => proof
                    .Version()
                    .Incarnation()
                    .ToTable("CostEdgeProofs")));
        });
    }

    private static void ConfigurePartial(
        ModelBuilder model
    )
    {
        Configure(model);
        model
            .Entity<UnpricedEdge>()
            .ToTable("UnpricedEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<UnpricedEdge>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model.HasGraph<CostGraph>(graph => graph.Edges<UnpricedEdge>(edge => edge
            .HasEdgeKey(row => row.Id)
            .HasSource(row => row.FromId)
            .HasTarget(row => row.ToId)));
    }

    private sealed class CancelCostProjection : DbCommandInterceptor
    {
        private readonly CancellationTokenSource _cancellation;

        public CancelCostProjection(
            CancellationTokenSource cancellation
        )
        {
            _cancellation = cancellation;
        }

        internal bool Armed { get; set; }
        internal bool Triggered { get; private set; }

        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && !Triggered
                && command.CommandText.Contains("CostEdges", StringComparison.Ordinal)
                && command.CommandText.Contains("LongCost", StringComparison.Ordinal))
            {
                Triggered = true;
                _cancellation.Cancel();
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Provides exact mapped costs with independent logical edge identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CostGraph : GraphAccess<long, long, long>;

    /// <summary>Provides the real node population without materializing entities in graph queries.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CostNode : INativeHostEntity
    {
        /// <summary>Records construction during graph execution.</summary>
        public CostNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>Supplies all four exact role variants and nullable persisted missing-value controls.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class CostEdge : INativeHostEntity
    {
        /// <summary>Records construction during graph execution.</summary>
        public CostEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the original edge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long ToId { get; set; }

        /// <summary>Gets or sets the nonnegative long role's native storage.</summary>
        public long? LongCost { get; set; }

        /// <summary>Gets or sets the nonnegative decimal role's native storage.</summary>
        public decimal? DecimalCost { get; set; }

        /// <summary>Gets or sets the signed long role's native storage.</summary>
        public long? SignedLong { get; set; }

        /// <summary>Gets or sets the signed decimal role's native storage.</summary>
        public decimal? SignedDecimal { get; set; }
    }

    /// <summary>Supplies a heterogeneous original source without an effective selected cost role.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class UnpricedEdge
    {
        /// <summary>Gets or sets the original identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the source node.</summary>
        public long FromId { get; set; }

        /// <summary>Gets or sets the target node.</summary>
        public long ToId { get; set; }
    }
}
