namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphSessionCleanupTests
{
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ContainsNodeAsync_DuplicateCountFallback_RevalidatesTheHostTransactionBeforeClassifyingTheAnswer(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureFiltered,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                    Enabled = true,
                },
                new NativeNode
                {
                    GraphId = 7,
                    Id = 11,
                    Enabled = true,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        NativeContext? current = null;
        IDbContextTransaction? replacement = null;
        var interceptor = new NativeReadBoundaryInterceptor(
            sql => sql.Contains("COUNT(*)", StringComparison.Ordinal)
                && sql.Contains("`NativeNodes`", StringComparison.Ordinal),
            () =>
            {
                // WHY: The interceptor deliberately uses the current context assigned before dispatch and replaces
                // its transaction.
                // ReSharper disable once AccessToModifiedClosure
                var previous = current!.Database.CurrentTransaction!;
                previous.Rollback();
                previous.Dispose();

                // WHY: The interceptor deliberately uses the current context assigned before dispatch and replaces
                // its transaction.
                // ReSharper disable once AccessToModifiedClosure
                replacement = current.Database.BeginTransaction(IsolationLevel.RepeatableRead);
            });

        await using var context = database.CreateContext(interceptor: interceptor);
        current = context;
        await using var original = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural()

            // WHY: The native row helper reserves its one container in addition to the one retained result.
            .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 2 });

        // Act
        var error = await Record.ExceptionAsync(() => scope.ContainsNodeAsync(11, cancellationToken));
        await using var replacementCleanup = replacement;

        // Assert
        Assert.True(interceptor.Triggered);
        Assert.Equal(
            GraphQueryFailureReason.SessionChanged,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.NotNull(replacement);
        Assert.NotSame(original, replacement);
        Assert.Same(replacement, context.Database.CurrentTransaction);
        Assert.Equal(
            ConnectionState.Open,
            context.Database.GetDbConnection()
                .State);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task
        ContainsNodeAsync_MissingParticipatingPrincipal_IsIntegrityFailureBeforeAnyInvalidCanonicalConstructor(
            string target
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            ConfigureStrict,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using (var seed = database.CreateContext())
        {
            seed.Add(new NativeGraphInstance { Id = 7 });
            seed.AddRange(
                new StrictNode
                {
                    GraphId = 7,
                    Value = 11,
                    Enabled = true,
                },
                new StrictNode
                {
                    GraphId = 7,
                    Value = 22,
                    Enabled = false,
                },
                new StrictNode
                {
                    GraphId = 7,
                    Value = 33,
                    Enabled = true,
                });

            seed.Add(
                new StrictEdge
                {
                    GraphId = 7,
                    From = 11,
                    To = 22,
                });

            await seed.SaveChangesAsync(cancellationToken);
        }

        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var scope = context
            .Graph<StrictGraph>()
            .InGraph(7)
            .Structural();

        var source = new StrictKey(11);
        var targetKey = new StrictKey(33);
        Volatile.Write(ref s_invalidConstructorCalls, 0);
        using var observation = database.Probe.Observe();

        // Act
        var sourcePresent = await scope.ContainsNodeAsync(source, cancellationToken);
        var targetPresent = await scope.ContainsNodeAsync(targetKey, cancellationToken);
        var error = await Record.ExceptionAsync(() => scope
            .PathsBetween(source, targetKey)
            .FindAsync(cancellationToken));

        var invalidCalls = Volatile.Read(ref s_invalidConstructorCalls);

        // Assert
        Assert.True(sourcePresent);
        Assert.True(targetPresent);
        Assert.Equal(
            GraphQueryFailureReason.EndpointIntegrityViolation,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Equal(0, invalidCalls);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }
}
