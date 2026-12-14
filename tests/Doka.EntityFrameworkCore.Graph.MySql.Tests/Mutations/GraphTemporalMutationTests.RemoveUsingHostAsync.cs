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

        // Assert
        Assert.Equal(GraphRemoveOutcome.Removed, removed.Outcome);
        Assert.Equal(1, calls);
        Assert.Equal(0L, await CountAsync(context, "TemporalMutationEdges", cancellationToken));
        Assert.Equal(0L, await CountAsync(context, "TemporalMutationIndependentWindows", cancellationToken));
        Assert.Equal(0L, await CountAsync(context, "TemporalMutationWindows", cancellationToken));
        Assert.Equal(0L, await CountAsync(context, "TemporalMutationSections", cancellationToken));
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
                // WHY: The awaited removal completes this callback before context disposal.
                // ReSharper disable once AccessToDisposedClosure
                await context.Database.ExecuteSqlRawAsync(
                    "DELETE FROM TemporalMutationIndependentWindows WHERE EdgeId = 101",
                    callbackCancellationToken);

                // WHY: The awaited removal completes this callback before context disposal.
                // ReSharper disable once AccessToDisposedClosure
                await context.Database.ExecuteSqlRawAsync(
                    "UPDATE TemporalMutationEdges SET Payload = 'changed' WHERE Id = 101",
                    callbackCancellationToken);
            },
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(before, await CountFeaturesAsync(context, cancellationToken));
        Assert.Equal(
            "retained",
            (await context
                .Set<Edge>()
                .AsNoTracking()
                .SingleAsync(cancellationToken)).Payload);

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

            // WHY: Removal awaits the returned database task before context disposal.
            // ReSharper disable once AccessToDisposedClosure
            callbackCancellationToken => context.Database.ExecuteSqlRawAsync(
                "DELETE FROM TemporalMutationEdges WHERE Id = 102",
                callbackCancellationToken),
            cancellationToken));

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.StateInvariantViolation, rejected.Reason);
        Assert.Equal(before, await CountFeaturesAsync(context, cancellationToken));
        Assert.Equal(2L, await CountAsync(context, "TemporalMutationEdges", cancellationToken));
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

        // Assert
        var rejected = Assert.IsType<GraphMutationRejectedException>(error);
        Assert.Equal(GraphMutationRejectionReason.HostLifecycleRequired, rejected.Reason);
        Assert.Equal(before, await CountFeaturesAsync(context, cancellationToken));
        Assert.Equal(1L, await CountAsync(context, "TemporalMutationEdges", cancellationToken));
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
