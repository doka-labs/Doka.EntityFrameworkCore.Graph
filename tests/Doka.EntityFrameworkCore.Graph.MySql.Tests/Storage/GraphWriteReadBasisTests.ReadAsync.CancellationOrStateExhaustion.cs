namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphWriteReadBasisTests
{
    [Theory]
    [MemberData(nameof(Interruptions))]
    public async Task ReadAsync_CancellationOrStateExhaustion_ClosesScalarReadersAndReleasesOwnedPositions(
        string target,
        bool cancel
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        using var operation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxRetainedSearchStates = cancel
                    ? 8
                    : 0,
            },
            operation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(1));

        if (cancel)
        {
            await operation.CancelAsync();
        }

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await root.ReadAsync(execution, 4, cancellationToken);
        });

        // WHY: Release root before the following parent proof/frame finalization (await frame.CompensateAsync(error!,
        // cancellationToken);); otherwise retained child ownership changes the tested completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();
        await frame.CompensateAsync(error!, cancellationToken);

        // Assert
        if (cancel)
        {
            Assert.Equal(
                operation.Token,
                Assert.IsType<OperationCanceledException>(error, exactMatch: false)
                    .CancellationToken);
        }
        else
        {
            var budget = Assert.IsType<GraphBudgetExceededException>(error);
            Assert.True(execution.IsOwnedBudgetFailure(budget));
            Assert.Equal(GraphBudgetKind.RetainedSearchStates, budget.Budget);
        }

        Assert.Equal(0, execution.RetainedRecords);
        Assert.False(facts.MarkerCreated);
        Assert.False(facts.MarkerRolledBack);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_An_EmptyFilteredScopeCompletesWithOnlyItsRequiredMetadataSummary(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);

        // WHY: Fresh native index qualification retains one summary before discovering an empty scope.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(3));

        // Act
        using var rows = await root.ReadAsync(execution, 1, cancellationToken);

        // WHY: The Act phase deliberately closes root before Assert.Null(rows); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // Assert
        Assert.Null(rows);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AWriterRoot_CannotChargeAnIndependentExecutionClockOrBudget(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(1));
        var foreign = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await root.ReadAsync(foreign, 1, cancellationToken);
        });

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(error)
                .Reason);

        Assert.Empty(database.Probe.Commands);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_WriterRuntimeFacts_ReuseTheSameConsumedTableBatchCache(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        var source = Source(host);
        using var first = Address(frame, source, IdFor(1));
        using var second = Address(frame, source, IdFor(2));
        int firstCount;
        int secondCount;
        using var observation = database.Probe.Observe();

        // Act
        using (var rows = await first.ReadAsync(execution, 1, cancellationToken))
        {
            firstCount = rows?.Count ?? 0;
        }

        // WHY: The Act phase deliberately closes first before using (var rows = await second.ReadAsync(execution, 1,
        // cancellationToken)) and the subsequent native-state/cleanup assertions; the using declaration remains a
        // failure-path owner if the Act phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        first.Dispose();

        using (var rows = await second.ReadAsync(execution, 1, cancellationToken))
        {
            secondCount = rows?.Count ?? 0;
        }

        // WHY: Release second before the following parent proof/frame finalization (var runtime = await
        // frame.GetRuntimeFactsAsync(cancellationToken);); otherwise retained child ownership changes the tested
        // completion/accounting boundary.
        // ReSharper disable once DisposeOnUsingVariable
        second.Dispose();
        var runtime = await frame.GetRuntimeFactsAsync(cancellationToken);
        var reused = await frame.GetRuntimeFactsAsync(cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before Assert.Equal(1, firstCount); and the subsequent
        // native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act phase
        // throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.Equal(1, firstCount);
        Assert.Equal(1, secondCount);
        Assert.Same(runtime, reused);
        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.Contains(
                "SELECT VERSION(), DATABASE(), @@innodb_page_size",
                StringComparison.Ordinal));

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                "SELECT requested.Ordinal, actual.ENGINE",
                StringComparison.Ordinal));

        Assert.Single(
            database.Probe.Commands,
            command => command.Sql.StartsWith(
                MySqlTestSessionFacts.IsMariaDb(host)
                    ? "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, TEMPORARY, ENGINE"
                    : "SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, NULL AS TEMPORARY, ENGINE",
                StringComparison.Ordinal));

        Assert.Equal(database.Name, runtime.Database);
        Assert.Equal(MySqlTestSessionFacts.IsMariaDb(host), runtime.IsMariaDb);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ReadAsync_AFinishedFrame_RejectsMoreReadsWhileOwnedCursorCleanupRemainsAvailable(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "flat", cancellationToken);
        await using var host = database.CreateContext();
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 8 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            host
                .Graph<CurrentGraph>()
                .InGraph(s_scope)
                .Binding,
            execution,
            facts,
            cancellationToken);

        using var root = Address(frame, Source(host), IdFor(1));

        using (var rows = await root.ReadAsync(execution, 1, cancellationToken))
        {
            _ = rows?.Count;
        }

        await frame.CompleteAsync(cancellationToken);

        // WHY: The Act phase deliberately closes frame before var retainedBefore = execution.RetainedRecords; and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var retainedBefore = execution.RetainedRecords;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () =>
        {
            using var unexpected = await root.ReadAsync(execution, 1, cancellationToken);
        });

        // WHY: The Act phase deliberately closes root before Assert.IsType<InvalidOperationException>(error); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // Assert
        Assert.IsType<InvalidOperationException>(error);
        Assert.Equal(1, retainedBefore);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Same(transaction, host.Database.CurrentTransaction);
        Assert.True(facts.GatesReleased);
    }
}
