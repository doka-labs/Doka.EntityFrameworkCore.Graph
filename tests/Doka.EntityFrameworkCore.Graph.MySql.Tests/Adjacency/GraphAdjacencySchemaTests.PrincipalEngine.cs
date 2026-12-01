namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: The longest closed role name in the compact nodes and originals layout decides the longest table name.
    private const string LongestAdjacencyRole = "CompactOriginal";

    /// <summary>
    /// Native adjacency witnesses rely on transactional row locks of their principal tables, so a principal on a
    /// non-transactional engine is rejected while the model is qualified.
    /// </summary>
    [Theory]
    [MemberData(nameof(PrincipalEngineCases))]
    public async Task CreateDatabaseAsync_PrincipalOnNonTransactionalEngine_IsRejected(
        string target,
        string principal,
        string message
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var entity = principal == nameof(OriginalA)
            ? typeof(OriginalA)
            : typeof(NodeRow);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _servers.CreateDatabaseAsync(
                target,
                model =>
                {
                    Configure(model, "both", named: false);
                    model
                        .Entity(entity)
                        .UseStorageEngine("MyISAM");
                },
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
        Assert.Equal(message, mapping.Message);
    }

    /// <summary>The same model with every principal on InnoDB qualifies.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateDatabaseAsync_PrincipalsOnInnoDb_Qualify(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _servers.CreateDatabaseAsync(
                target,
                model => Configure(model, "both", named: false),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        Assert.Null(failure);
    }

    /// <summary>
    /// An adjacency table prefix that makes a role table name longer than the native 64-character identifier limit is
    /// rejected while the model is qualified; the longest legal prefix qualifies.
    /// </summary>
    [Theory]
    [MemberData(nameof(TablePrefixCases))]
    public async Task CreateDatabaseAsync_AdjacencyTablePrefixLength_QualifiesOnlyNativeIdentifiers(
        string target,
        int length,
        bool accepted
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var prefix = new string('p', length);

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _servers.CreateDatabaseAsync(
                target,
                model => Configure(model, "both", named: false, tablePrefix: prefix),
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        if (accepted)
        {
            Assert.Null(failure);
        }
        else
        {
            var mapping = Assert.IsType<GraphMappingException>(failure);
            Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
            Assert.Equal(
                "An adjacency table requires a native identifier of at most 64 characters.",
                mapping.Message);
        }
    }

    /// <summary>
    /// A copied adjacency coordinate whose source property is stored in two tables of a split entity has no single
    /// native column to copy facets from, so the model is rejected.
    /// </summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task CreateDatabaseAsync_CopiedCoordinateOfSplitEntity_IsRejected(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await using var database = await _servers.CreateDatabaseAsync(
                target,
                model =>
                {
                    Configure(model, "both", named: false);
                    model
                        .Entity<OriginalA>()
                        .SplitToTable("StoreOriginalASplit", table => table.Property("Name"));
                },
                hostFilters: false,
                accessRuleFilter: false,
                cancellationToken: cancellationToken);
        });

        // Assert
        var mapping = Assert.IsType<GraphMappingException>(failure);
        Assert.Equal(GraphMappingFailureReason.NativeFacetUnsupported, mapping.Reason);
        Assert.Equal("An adjacency component requires one actual physical source column.", mapping.Message);
    }

    public static TheoryData<string, string, string> PrincipalEngineCases()
    {
        var cases = new TheoryData<string, string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(
                target,
                nameof(OriginalA),
                "A native original witness requires a qualified InnoDB principal table.");

            cases.Add(
                target,
                nameof(NodeRow),
                "A native endpoint witness requires a qualified InnoDB principal table.");
        }

        return cases;
    }

    public static TheoryData<string, int, bool> TablePrefixCases()
    {
        var cases = new TheoryData<string, int, bool>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            cases.Add(target, 64 - LongestAdjacencyRole.Length, true);
            cases.Add(target, 65 - LongestAdjacencyRole.Length, false);
        }

        return cases;
    }
}
