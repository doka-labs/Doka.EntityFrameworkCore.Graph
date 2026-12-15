namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCostExecutionTests
{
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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
}
