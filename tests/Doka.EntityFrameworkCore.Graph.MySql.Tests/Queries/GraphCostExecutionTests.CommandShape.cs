namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCostExecutionTests
{
    /// <summary>Gets hop counts and physical candidate plus admission reads for the public structural path.</summary>
    public static TheoryData<string, string, int, int> StructuralCases
    {
        get
        {
            var cases = new TheoryData<string, string, int, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: The selected target list supports direct ordered index access.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index].Alias;
                cases.Add(target, "chain", 3, 6);
                cases.Add(target, "direct", 1, 2);
                cases.Add(target, "dead-ends", 2, 4);
                cases.Add(target, "isolated", -1, 3);
                cases.Add(target, "wide-direct", 1, 2);
                cases.Add(target, "wide-isolated", -1, 7);
            }

            return cases;
        }
    }

    [Theory]
    [MemberData(nameof(StructuralCases))]
    public async Task ShortestAsync_StaticPair_ExpandsTheSmallerFrontierWithoutEmptyContinuationReads(
        string target,
        string shape,
        int hops,
        int reads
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

        if (shape is "wide-direct" or "wide-isolated")
        {
            // WHY: Four base-four digits yield 256 leaves without a server-specific number generator.
            await host.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO CostNodes (Id)
                SELECT 5 + (a.Id-1)*64 + (b.Id-1)*16 + (c.Id-1)*4 + d.Id-1
                FROM CostNodes a CROSS JOIN CostNodes b CROSS JOIN CostNodes c CROSS JOIN CostNodes d
                """,
                cancellationToken);
        }

        var seed = shape switch
        {
            "chain" => "INSERT INTO CostEdges (Id,FromId,ToId) VALUES (1,1,2),(2,2,3),(3,3,4)",
            "direct" => "INSERT INTO CostEdges (Id,FromId,ToId) VALUES (1,1,4),(2,1,2),(3,1,3)",
            "dead-ends" => "INSERT INTO CostEdges (Id,FromId,ToId) VALUES (1,1,2),(2,1,3),(3,3,4)",
            "isolated" => "INSERT INTO CostEdges (Id,FromId,ToId) VALUES (1,1,2),(2,1,3)",
            "wide-direct" => "INSERT INTO CostEdges (Id,FromId,ToId) SELECT Id,1,Id FROM CostNodes WHERE Id>=4",
            "wide-isolated" => """
                INSERT INTO CostEdges (Id,FromId,ToId)
                SELECT Id,1,Id FROM CostNodes WHERE Id<>1 AND Id<>4
                """,
            _ => throw new ArgumentOutOfRangeException(nameof(shape)),
        };

        await host.Database.ExecuteSqlRawAsync(seed, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural()
            .PathsBetween(1, 4)
            .ShortestAsync(cancellationToken);

        // Assert
        Assert.Equal(hops, result.Path?.Count ?? -1);
        Assert.Equal(
            reads,
            database.Probe.Commands.Count(command => command.Sql.Contains(
                "FROM `CostEdges`",
                StringComparison.Ordinal)));

        AssertOwnership(database, host, transaction);
    }

    /// <summary>A zero-hop optimum still needs one complete same-view proof of all unrelated edge costs.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_UnrelatedValidCosts_UsesOneExistenceProofWithoutMaterializingLocators(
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
            INSERT INTO `CostEdges` (`Id`,`FromId`,`ToId`,`LongCost`)
            VALUES (1,2,3,7),(2,3,4,0)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural()
            .WithCosts(s_longCosts)
            .PathsBetween(1, 1)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(0L, result.Path!.Cost);
        var proof = Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains("FROM `CostEdges`", StringComparison.Ordinal));

        Assert.Contains("EXISTS", proof.Sql, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("LongCost", proof.Sql, StringComparison.Ordinal);
        AssertOwnership(database, host, transaction);
    }

    /// <summary>Each improving label on a signed linear path needs just one forward cost projection.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MinimumAsync_SignedChain_ProjectsEachImprovingPrefixOnlyOnce(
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
            VALUES (1,1,2,7),(2,2,3,-5),(3,3,4,1)
            """,
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var result = await host
            .Graph<CostGraph>()
            .InGraph(7L)
            .Structural()
            .WithCosts(s_signedLongCosts)
            .PathsBetween(1, 4)
            .MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(3L, result.Path!.Cost);
        Assert.Equal(
            3,
            database.Probe.Commands.Count(command => command.Sql.Contains("SignedLong", StringComparison.Ordinal)));

        AssertOwnership(database, host, transaction);
    }
}
