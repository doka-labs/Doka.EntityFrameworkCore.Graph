namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>
    /// Reports a missing covered original map during removal without allocating or repairing derived state.
    /// </summary>
    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task RemoveOriginalAsync_Removal_NeverRepairsAMissingCoveredBeforeMap(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: true);
        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        const string scope = " WHERE `S0` = 2 AND `S1` = 11 AND `S2` = 7 AND `Generation` = 1";
        var arcs = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        // WHY: The real map-reference FKs restrict deletion while dependents exist. Create the
        // missing-covered-map state using legal scoped deletes; retain the Host original and G2.
        await ExecuteAsync(
            host,
            $$"""DELETE FROM {{Table(host, operation.Binding.Descriptor, arcs)}}{{scope}}""",
            cancellationToken);

        if (named)
        {
            await ExecuteAsync(
                host,
                $$"""
                DELETE FROM {{
                    Table(host, operation.Binding.Descriptor, GraphAdjacencyTableRole.MultiOwner)
                }}{{scope}}
                """,
                cancellationToken);
        }

        await ExecuteAsync(
            host,
            $$"""
            DELETE FROM {{
                Table(host, operation.Binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)
            }}{{scope}}
            """,
            cancellationToken);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        var maps = await CountAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.CompactOriginal,
            cancellationToken);

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("Missing coverage was accepted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(1, maps);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Preserves catalog-read primary identity when disposal also fails during productive withdrawal.
    /// </summary>
    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task RemoveOriginalAsync_CatalogReadAndDisposalFailures_KeepTheOriginalPrimaryAndOrderedCleanup(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken);
        using var operationCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var cleanup = new InvalidOperationException("Actual guard catalog reader cleanup failed.");
        var fault = new CatalogCancellationFault(operationCancellation, cleanup);
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: true);
        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            operationCancellation.Token);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        var before = FixtureRetained(execution);
        fault.Armed = true;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            operationCancellation.Token));

        fault.Armed = false;
        var commands = database.Probe.Commands.ToArray();
        var after = execution.RetainedRecords;
        var recorded = facts.CleanupFailures.ToArray();
        var native = await ScalarAsync(host, "SELECT 1", cancellationToken);
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The catalog failure was lost."),
            CancellationToken.None);

        // Assert
        var primary = Assert.IsType<OperationCanceledException>(failure, exactMatch: false);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.Equal(operationCancellation.Token, primary.CancellationToken);
        Assert.True(operationCancellation.IsCancellationRequested);
        Assert.Same(cleanup, Assert.Single(recorded));
        Assert.True(
            Assert.IsType<RemovalFaultReader>(fault.Reader)
                .InnerDisposed);

        Assert.Equal(before, after);
        Assert.Equal(1, native);
        Assert.DoesNotContain(
            commands,
            command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal)
                || command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));

        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Rejects an FK-valid coherent replacement pair that no longer represents the protected original payload.
    /// </summary>
    [Theory]
    [MemberData(nameof(MappedKinds))]
    public async Task RemoveOriginalAsync_ACoherentWrongEndpointPair_CannotBeRemovedAsTheCapturedOriginal(
        string target,
        string layout,
        bool named,
        string mode,
        bool directed
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(
            target,
            layout,
            named,
            false,
            cancellationToken,
            mode: mode,
            directed: directed);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(
            host,
            named,
            remove: true,
            kind: directed
                ? EdgeKind.Directed
                : EdgeKind.Undirected);

        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        await ChangeArcEndpointAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyEndpointSide.To,
            0,
            cancellationToken);

        if (!directed)
        {
            await ChangeArcEndpointAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyEndpointSide.From,
                1,
                cancellationToken);
        }

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        var count = await CountAsync(
            host,
            operation.Binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        await frame.CompensateAsync(
            failure
            ?? new InvalidOperationException("A coherent wrong endpoint pair was accepted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(
            directed
                ? 2
                : 4,
            count);

        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
