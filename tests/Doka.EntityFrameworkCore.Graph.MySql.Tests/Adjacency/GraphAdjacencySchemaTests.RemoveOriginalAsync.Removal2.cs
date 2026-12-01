namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>
    /// Uses captured-before kind and endpoints after a coordinated Host payload change.
    /// </summary>
    [Theory]
    [MemberData(nameof(MappedKinds))]
    public async Task RemoveOriginalAsync_Removal_ConsumesCapturedBeforeKindAndEndpointsAfterTheHostPayloadChanges(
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
            directed
                ? EdgeKind.Directed
                : EdgeKind.Undirected);

        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        await ExecuteAsync(
            host,
            directed
                ? """
                UPDATE `StoreOriginalB`
                SET `From` = 'second', `To` = 'second', `KindText` = 'U', `KindNumber` = 20
                WHERE `Graph` = 7
                """
                : """
                UPDATE `StoreOriginalB`
                SET `From` = 'second', `To` = 'second', `KindText` = 'D', `KindNumber` = 10
                WHERE `Graph` = 7
                """,
            cancellationToken);

        // Act
        await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken);

        var arcs = await CountAsync(
            host,
            operation.Binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        var maps = layout is "originals" or "both"
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.CompactOriginal,
                cancellationToken)
            : 0;

        var surviving = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 7 AND `From` = 'second' AND `To` = 'second'",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0, arcs);
        Assert.Equal(0, maps);
        Assert.Equal(1, surviving);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(facts.CleanupFailures);
    }

    /// <summary>
    /// Preserves another simple pair or parallel named relationship in a different physical source.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_RemovingOneRelationship_PreservesAnotherOriginalInADifferentPhysicalSource(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken);
        await using var host = database.CreateContext();
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new OriginalA
            {
                Graph = 7,
                Tenant = 11,
                Physical = Guid.Parse("eeeeeeee-eeee-eeee-eeee-eeeeeeeeeeee"),
                Name = "parallel",
                From = FirstName,
                To = named
                    ? SecondName
                    : "isolate",
                Enabled = true,
                FromStorageId = s_first,
                ToStorageId = named
                    ? s_second
                    : s_isolate,
            },
            cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: true);
        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);

        // Act
        await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken);

        var parallelArcs = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(
                    host,
                    operation.Binding.Descriptor,
                    named
                        ? GraphAdjacencyTableRole.MultiArc
                        : GraphAdjacencyTableRole.SimpleArc)
            }}{{(named ? " WHERE `L1` = 'parallel'" : string.Empty)}}
            """,
            cancellationToken);

        var owners = named
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.MultiOwner,
                cancellationToken)
            : 0;

        var maps = layout is "originals" or "both"
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.CompactOriginal,
                cancellationToken)
            : 0;

        var surviving = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalA` WHERE `Name` = 'parallel'",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(typeof(OriginalB), original.Source.Metadata.ClrType);
        Assert.Equal(4, parallelArcs);
        Assert.Equal(
            named
                ? 2
                : 0,
            owners);

        Assert.Equal(
            layout is "originals" or "both"
                ? 2
                : 0,
            maps);

        Assert.Equal(1, surviving);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Rejects nonreciprocal retained orientations despite their valid native witnesses and total count.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_TwoNonreciprocalRetainedOrientations_AreRejectedWithoutDerivedDeletion(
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
        await ChangeReverseTargetAsync(host, operation.Binding.Descriptor, cancellationToken);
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
            ?? throw new InvalidOperationException("The nonreciprocal relation was accepted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(4, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
    }

    /// <summary>
    /// Preserves primary failure identity, ordered cleanup and retained accounting at both removal reader stages.
    /// </summary>
    [Theory]
    [MemberData(nameof(ReaderFailures))]
    public async Task RemoveOriginalAsync_ARemovalReaderFailure_PreservesPrimaryCleanupOrderAndRetainedAccounting(
        string target,
        string layout,
        bool named,
        bool derived
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken);
        var localCancellationToken = new CancellationToken(canceled: true);
        var primary = new OperationCanceledException("Actual removal reader failed.", localCancellationToken);
        var cleanup = new InvalidOperationException("Actual removal reader cleanup failed.");
        var fault = new RemovalReaderFault(primary, cleanup);
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: true);
        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        var before = FixtureRetained(execution);
        fault.Prefix = derived
            ? "SELECT `arc`.`Orientation`"
            : "SELECT (";

        fault.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken));

        fault.Armed = false;
        var after = execution.RetainedRecords;
        var native = await ScalarAsync(host, "SELECT 1", cancellationToken);
        var count = await CountAsync(
            host,
            operation.Binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        var recorded = facts.CleanupFailures.ToArray();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The reader failure was lost."),
            CancellationToken.None);

        // Assert
        Assert.Same(primary, failure);
        Assert.Equal(localCancellationToken, primary.CancellationToken);
        Assert.Equal(before, after);
        Assert.Same(cleanup, Assert.Single(recorded));
        Assert.True(
            Assert.IsType<RemovalFaultReader>(fault.Reader)
                .InnerDisposed);

        Assert.Equal(1, native);
        Assert.Equal(4, count);
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
