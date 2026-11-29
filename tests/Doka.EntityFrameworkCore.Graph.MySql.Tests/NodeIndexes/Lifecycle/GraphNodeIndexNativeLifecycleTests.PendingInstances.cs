namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNodeIndexNativeLifecycleTests
{
    /// <summary>Preserves every selected native engine and both synchronous storage forms.</summary>
    public static TheoryData<string, GraphNodeIndexStorage> PendingInstanceCases
    {
        get
        {
            var result = new TheoryData<string, GraphNodeIndexStorage>();
            var targets = MariaDbTarget.Selected();

            // WHY: Reuse one shared engine while isolating each actual Host-save database.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Process);
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Database);
            }

            return result;
        }
    }

    /// <summary>Crosses all three adversarial controls with every configured synchronous native profile.</summary>
    public static TheoryData<string, GraphNodeIndexStorage, string> PendingInstanceRejections
    {
        get
        {
            var result = new TheoryData<string, GraphNodeIndexStorage, string>();
            var targets = MariaDbTarget.Selected();

            // WHY: Every negative control runs with both metadata-only and persisted index storage.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Process, "wrong-domain");
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Process, "fake-save");
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Process, "failed-save");
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Database, "wrong-domain");
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Database, "fake-save");
                result.Add(targets[index].Alias, GraphNodeIndexStorage.Database, "failed-save");
            }

            return result;
        }
    }

    /// <summary>A genuine single Host save can establish the instance and its nodes before index activation.</summary>
    [Theory]
    [MemberData(nameof(PendingInstanceCases))]
    public async Task SaveGraphHostChangesAsync_NewInstanceAndNodes_ShareOneGenuineControlledSave(
        string target,
        GraphNodeIndexStorage storage
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureIndexes(model, storage, GraphNodeIndexVisibility.Synchronous),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(new NativeGraphInstance { Id = 7 });
        context.Add(
            new NativeNode
            {
                StorageId = 1,
                GraphId = 7,
                Id = 1,
                Enabled = true,
            });

        // Act
        var saved = await context.SaveGraphHostChangesAsync(
            context.SaveChangesAsync,
            cancellationToken);

        context.ChangeTracker.Clear();
        var graph = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7);

        using var kd = await graph
            .KdIndex("spatial")
            .RefreshAsync(cancellationToken);

        using var ordered = await graph
            .OrderedIndex<long>("ordered")
            .RefreshAsync(cancellationToken);

        var minimum = await ordered.MinimumAsync(cancellationToken);

        // Assert
        Assert.Equal(2, saved);
        Assert.Equal(1, kd.Count);
        Assert.Equal(1, ordered.Count);
        Assert.Equal(1L, minimum?.Reference.Key);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Future-owner admission cannot authorize another domain or a nonpersistent Host callback.</summary>
    [Theory]
    [MemberData(nameof(PendingInstanceRejections))]
    public async Task SaveGraphHostChangesAsync_PendingOwner_CannotBypassDomainOrGenuineSaveProof(
        string target,
        GraphNodeIndexStorage storage,
        string failureMode
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => ConfigureIndexes(model, storage, GraphNodeIndexVisibility.Synchronous),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        context.Add(new NativeGraphInstance { Id = 7 });
        context.Add(
            new NativeNode
            {
                StorageId = 1,
                GraphId = failureMode is "wrong-domain"
                    ? 8
                    : 7,
                Id = 1,
                Enabled = true,
            });

        var sentinel = new InvalidOperationException("The genuine Host save failed before coordinated completion.");

        async Task<int> SaveAsync(
            CancellationToken innerCancellationToken
        )
        {
            if (failureMode is "fake-save")
            {
                return 0;
            }

            var saved = await context.SaveChangesAsync(innerCancellationToken);

            if (failureMode is "failed-save")
            {
                throw sentinel;
            }

            return saved;
        }

        // Act
        var failure = await Record.ExceptionAsync(() =>
            context.SaveGraphHostChangesAsync(SaveAsync, cancellationToken));

        context.ChangeTracker.Clear();
        var instances = await context
            .Set<NativeGraphInstance>()
            .CountAsync(cancellationToken);

        var nodes = await context
            .Set<NativeNode>()
            .CountAsync(cancellationToken);

        // Assert
        if (failureMode is "wrong-domain")
        {
            Assert.IsType<GraphReferenceException>(failure);
        }
        else if (failureMode is "fake-save")
        {
            Assert.Equal(
                GraphMutationRejectionReason.StateInvariantViolation,
                Assert.IsType<GraphMutationRejectedException>(failure)
                    .Reason);
        }
        else
        {
            Assert.Same(sentinel, failure);
        }

        Assert.Equal(0, instances);
        Assert.Equal(0, nodes);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
