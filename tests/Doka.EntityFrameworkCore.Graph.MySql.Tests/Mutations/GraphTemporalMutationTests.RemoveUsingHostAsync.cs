namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphTemporalMutationTests
{
    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task RemoveUsingHostAsync_HostDeletesWindow_RemovesProtectedEdgeAndOwnedFeatures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await AddHostWindowAsync(context, cancellationToken);
        var edge = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(101);

        var calls = 0;

        // Act
        var removed = await edge.RemoveUsingHostAsync(
            async callbackCancellationToken =>
            {
                calls++;
                await context.Database.ExecuteSqlRawAsync(
                    "DELETE FROM TemporalMutationIndependentWindows WHERE EdgeId = 101",
                    callbackCancellationToken);
            },
            cancellationToken);

        var edgeRows = await CountAsync(context, "TemporalMutationEdges", cancellationToken);
        var independentWindowRows = await CountAsync(context, "TemporalMutationIndependentWindows", cancellationToken);
        var windowRows = await CountAsync(context, "TemporalMutationWindows", cancellationToken);
        var sectionRows = await CountAsync(context, "TemporalMutationSections", cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, calls);
        Assert.Equal(0L, edgeRows);
        Assert.Equal(0L, independentWindowRows);
        Assert.Equal(0L, windowRows);
        Assert.Equal(0L, sectionRows);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task RemoveUsingHostAsync_HostMutatesEdge_RollsBackCallbackAndKeepsFeatures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await AddHostWindowAsync(context, cancellationToken);
        var before = await CountFeaturesAsync(context, cancellationToken);
        var edge = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(101);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveUsingHostAsync(
            async callbackCancellationToken =>
            {
                await context.Database.ExecuteSqlRawAsync(
                    "DELETE FROM TemporalMutationIndependentWindows WHERE EdgeId = 101",
                    callbackCancellationToken);

                await context.Database.ExecuteSqlRawAsync(
                    "UPDATE TemporalMutationEdges SET Payload = 'changed' WHERE Id = 101",
                    callbackCancellationToken);
            },
            cancellationToken));

        var featureCount = await CountFeaturesAsync(context, cancellationToken);
        var storedEdge = await context
            .Set<Edge>()
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(before, featureCount);
        Assert.Equal("retained", storedEdge.Payload);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task RemoveUsingHostAsync_HostDeletesEdge_RejectsAndRestoresOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: Use a second original with no dependent features so a foreign key cannot reject
        // the Host delete before Graph gets to verify the protected owner.
        await context.Database.ExecuteSqlRawAsync(
            """
            INSERT INTO TemporalMutationEdges (GraphId,Id,Source,Target,Payload)
            VALUES (7,102,2,1,'withdrawn')
            """,
            cancellationToken);

        var edge = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(102);

        var before = await CountFeaturesAsync(context, cancellationToken);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveUsingHostAsync(
            callbackCancellationToken => context.Database.ExecuteSqlRawAsync(
                "DELETE FROM TemporalMutationEdges WHERE Id = 102",
                callbackCancellationToken),
            cancellationToken));

        var featureCount = await CountFeaturesAsync(context, cancellationToken);
        var edgeRows = await CountAsync(context, "TemporalMutationEdges", cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(before, featureCount);
        Assert.Equal(2L, edgeRows);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task RemoveUsingHostAsync_HostKeepsWindow_RejectsAndRestoresOwnedFeatures(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        await AddHostWindowAsync(context, cancellationToken);
        var before = await CountFeaturesAsync(context, cancellationToken);
        var edge = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(101);

        // Act
        var error = await Record.ExceptionAsync(() => edge.RemoveUsingHostAsync(
            static _ => Task.CompletedTask,
            cancellationToken));

        var featureCount = await CountFeaturesAsync(context, cancellationToken);
        var edgeRows = await CountAsync(context, "TemporalMutationEdges", cancellationToken);

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.HostLifecycleRequired, rejected.Reason);
        Assert.Equal(before, featureCount);
        Assert.Equal(1L, edgeRows);
    }

    [Theory]
    [MemberData(nameof(SelectedTargets))]
    public async Task RemoveUsingHostAsync_AbsentOriginal_SkipsHostCallback(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var edge = context
            .Graph<TemporalGraph>()
            .InGraph(7)
            .Structural()
            .Mutations()
            .Edge(404);

        // Act
        var receipt = await edge.RemoveUsingHostAsync(
            static _ => throw new InvalidOperationException("An absent edge has no Host features to remove."),
            cancellationToken);

        // Assert
        Assert.Equal(GraphRemoveOutcome.AlreadyAbsent, receipt.Outcome);
        Assert.Equal(404L, receipt.Key);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static Task<int> AddHostWindowAsync(
        DbContext context,
        CancellationToken cancellationToken
    ) => context.Database.ExecuteSqlRawAsync(
        """
        INSERT INTO TemporalMutationIndependentWindows (Id,GraphId,EdgeId,`Start`,`End`)
        VALUES (1,7,101,'2026-11-03 10:00:00','2026-11-03 12:00:00')
        """,
        cancellationToken);
}
