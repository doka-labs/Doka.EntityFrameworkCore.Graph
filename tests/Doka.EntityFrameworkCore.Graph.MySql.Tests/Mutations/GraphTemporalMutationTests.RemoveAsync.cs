namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    private static readonly string[] s_ownerRemovals = ["edge-remove", "node-detach", "clear-edges", "end-using-host"];

    public static TheoryData<string, string> OwnerRemovals()
    {
        var cases = new TheoryData<string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var operation in s_ownerRemovals)
            {
                cases.Add(target, operation);
            }
        }

        return cases;
    }

    public static TheoryData<string, string, string> HostOwnedFeatures()
    {
        var cases = new TheoryData<string, string, string>();

        foreach (var target in GraphDirectReadTests.SelectedTargets)
        {
            foreach (var operation in s_ownerRemovals)
            {
                cases.Add(target, operation, "window");
                cases.Add(target, operation, "rule");
            }
        }

        return cases;
    }

    /// <summary>
    /// Every operation that removes an edge deletes the edge's graph-owned windows and duration sections before the
    /// edge itself.
    /// </summary>
    [Theory]
    [MemberData(nameof(OwnerRemovals))]
    public async Task RemoveOwner_EdgeWithGraphOwnedFeatures_DeletesThemWithTheEdge(
        string target,
        string operation
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var before = (await CountAsync(context, "TemporalMutationWindows", cancellationToken),
            await CountAsync(context, "TemporalMutationSections", cancellationToken));

        // Act
        await RemoveOwnerAsync(context, operation, cancellationToken);

        var rowsAfterRemoval = (await CountAsync(context, "TemporalMutationEdges", cancellationToken),
            await CountAsync(context, "TemporalMutationWindows", cancellationToken),
            await CountAsync(context, "TemporalMutationSections", cancellationToken));

        // Assert
        Assert.True(before is { Item1: > 0, Item2: > 0 });
        Assert.Equal((0L, 0L, 0L), rowsAfterRemoval);
    }

    /// <summary>
    /// A Host-owned window or a Host-owned recurrence rule of the edge requires explicit Host coordination; every
    /// operation that would remove the edge is rejected and the edge and all of its feature rows, including a rule's
    /// graph-owned exception, stay.
    /// </summary>
    [Theory]
    [MemberData(nameof(HostOwnedFeatures))]
    public async Task RemoveOwner_EdgeWithHostOwnedFeature_RequiresHostLifecycle(
        string target,
        string operation,
        string feature
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();

        if (feature is "rule")
        {
            await SeedRuleWithCutAsync(context, cancellationToken);
        }
        else
        {
            await context.Database.ExecuteSqlRawAsync(
                """
                INSERT INTO `TemporalMutationIndependentWindows` (`Id`,`GraphId`,`EdgeId`,`Start`,`End`)
                VALUES (1,7,101,'2026-11-03 10:00:00','2026-11-03 12:00:00')
                """,
                cancellationToken);
        }

        var before = await CountFeaturesAsync(context, cancellationToken);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // Act
        var failure = await Record.ExceptionAsync(() => RemoveOwnerAsync(context, operation, cancellationToken));

        var featureCount = await CountFeaturesAsync(context, cancellationToken);
        var edgeRows = await CountAsync(context, "TemporalMutationEdges", cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(failure);
        Assert.Equal(GraphMutationRejectionReason.HostLifecycleRequired, rejected.Reason);
        Assert.Equal(
            "Removing the owner requires explicit coordination of its Host-owned feature rows.",
            rejected.Message);

        Assert.Equal(before, featureCount);
        Assert.Equal(1L, edgeRows);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static async Task RemoveOwnerAsync(
        DbContext context,
        string operation,
        CancellationToken cancellationToken
    )
    {
        var mutations = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural()
            .Mutations();

        switch (operation)
        {
            case "edge-remove":
                Assert.Equal(
                    GraphRemoveOutcome.Removed,
                    (await mutations
                        .Edge(101)
                        .RemoveAsync(cancellationToken)).Outcome);

                break;
            case "node-detach":
                Assert.Equal(
                    GraphRemoveOutcome.Removed,
                    (await mutations
                        .Node(1)
                        .DetachAsync(cancellationToken)).Outcome);

                break;
            case "clear-edges":
                await mutations.Instance.ClearEdgesAsync(cancellationToken);

                break;
            default:
                await mutations.Instance.EndUsingHostAsync(
                    async callbackCancellationToken => await context.Database.ExecuteSqlRawAsync(
                        "DELETE FROM `TemporalMutationGraphs` WHERE `Id` = 7",
                        callbackCancellationToken),
                    cancellationToken);

                break;
        }
    }

    private static async Task SeedRuleWithCutAsync(
        DbContext context,
        CancellationToken cancellationToken
    )
    {
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `TemporalMutationRules` (`GraphId`,`Id`,`EdgeId`,`Enabled`,`Count`,`Start`,`End`)
            VALUES (7,1,101,1,3,'2026-11-02 14:00:00','2026-11-02 15:00:00')
            """,
            cancellationToken);

        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO `TemporalMutationCuts` (`Id`,`GraphId`,`RuleId`,`Start`,`End`)
            VALUES (1,7,1,'2026-11-03 14:00:00','2026-11-03 15:00:00')
            """,
            cancellationToken);
    }

    private static async Task<long[]> CountFeaturesAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) =>
    [
        await CountAsync(context, "TemporalMutationWindows", cancellationToken),
        await CountAsync(context, "TemporalMutationSections", cancellationToken),
        await CountAsync(context, "TemporalMutationRules", cancellationToken),
        await CountAsync(context, "TemporalMutationCuts", cancellationToken),
        await CountAsync(context, "TemporalMutationIndependentWindows", cancellationToken),
    ];

    private static async Task<long> CountAsync(
        DbContext context,
        string table,
        CancellationToken cancellationToken
    )
    {
        var statement = "SELECT COUNT(*) AS `Value` FROM `" + table + "`";

        return await context
            .Database
            .SqlQueryRaw<long>(statement)
            .SingleAsync(cancellationToken);
    }
}
