namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCostExecutionTests
{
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

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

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
}
