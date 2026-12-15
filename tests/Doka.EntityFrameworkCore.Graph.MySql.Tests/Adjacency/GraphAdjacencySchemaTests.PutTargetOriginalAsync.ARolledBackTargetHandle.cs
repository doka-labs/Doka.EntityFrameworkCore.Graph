namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Rejects rolled-back target authority even when a fresh actual bootstrap reissues its internal number.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutTargetOriginalAsync_ARolledBackTargetHandle_CannotAuthorizeStoreWritesToAReissuedGeneration(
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
        var binding = CreateBinding(host, named);
        var firstExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var firstFacts = new MySqlGraphMutationBoundary();
        await using var firstFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            firstExecution,
            firstFacts,
            cancellationToken);

        using var stale = await MySqlGraphWriteProtection.BootstrapAsync(
            firstFrame,
            binding,
            s_scope,
            cancellationToken);

        await SeedTargetNodesAsync(stale, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var oldRoot = MySqlGraphWriterSourceQuery.BindScope(
            firstFrame,
            source,
            stale.GraphKey,
            MySqlGraphWriterLock.Share);

        using var oldRows = await oldRoot.ReadAsync(firstExecution, 2, cancellationToken);
        var oldRow = FixtureSingle(
            FixtureBatch(oldRows)
                .Rows);

        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(stale, source, oldRoot, oldRow, cancellationToken);
        var firstGeneration = stale.GenerationState.TargetGeneration;
        var role = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var oldArcs = await CountAsync(host, binding.Descriptor, role, cancellationToken);
        await firstFrame.CompensateAsync(
            new InvalidOperationException("Explicit fixture rollback."),
            CancellationToken.None);

        var reconciliation = stale.ReconcileRollback();

        // WHY: Close the rolled-back frame before opening a fresh frame to test stale-generation authority rejection.
        // ReSharper disable once DisposeOnUsingVariable
        await firstFrame.DisposeAsync();
        var afterRollback = await CountAsync(host, binding.Descriptor, role, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var fresh = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);
        await SeedTargetNodesAsync(fresh, cancellationToken);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            fresh.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(
            stale,
            source,
            oldRoot,
            oldRow,
            cancellationToken));

        var staleCommands = database.Probe.Commands.ToArray();
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(fresh, source, root, row, cancellationToken);
        var actual = await CountAsync(host, binding.Descriptor, role, cancellationToken);
        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT SUM(`CoverageValidated`) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.IsType<InvalidOperationException>(failure);
        Assert.Equal(MySqlGraphProtectionRollback.BootstrapStateLost, reconciliation);
        Assert.Equal(2, oldArcs);
        Assert.Equal(0, afterRollback);
        Assert.Equal(firstGeneration, fresh.GenerationState.TargetGeneration);
        Assert.Equal(1UL, fresh.GenerationState.TargetGeneration);
        Assert.Empty(staleCommands);
        Assert.Equal(2, actual);
        Assert.Equal(0, coverage);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Releases both temporary principal snapshots when stored-kind/self evidence fails before insertion.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutTargetOriginalAsync_AStoredShapeReaderFailure_ReleasesAllTemporaryInsertionPrincipals(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken);
        var primary = new OperationCanceledException("Actual insertion shape reader failed.", cancellationToken);
        var cleanup = new InvalidOperationException("Actual insertion shape reader cleanup failed.");
        var fault = new RemovalReaderFault(primary, cleanup);
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        await SeedTargetNodesAsync(protection, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        var before = FixtureRetained(execution);
        fault.Prefix = "SELECT ((";
        fault.Armed = true;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(
            protection,
            source,
            root,
            row,
            cancellationToken));

        fault.Armed = false;
        var commands = database.Probe.Commands.ToArray();
        var after = execution.RetainedRecords;
        var native = await ScalarAsync(host, "SELECT 1", cancellationToken);
        var count = await CountAsync(
            host,
            binding.Descriptor,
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
        Assert.Equal(cancellationToken, primary.CancellationToken);
        Assert.Same(cleanup, Assert.Single(recorded));
        Assert.True(
            Assert.IsType<RemovalFaultReader>(fault.Reader)
                .InnerDisposed);

        Assert.Equal(before, after);
        Assert.Equal(1, native);
        Assert.Equal(0, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Null(GraphFailures.Inspect(primary));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Keeps generated identities above Int64.MaxValue intact through actual owner/arc foreign-key writes.
    /// </summary>
    [Theory]
    [MemberData(nameof(GeneratedLayouts))]
    public async Task PutTargetOriginalAsync_DerivedRows_PreserveFullUnsignedCompactNodeAndOriginalReferences(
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
        var binding = CreateBinding(host, named);

        // WHY: Allocator DDL is isolated fixture setup before the Host transaction starts. Product
        // mutation never changes schema, introduces an implicit commit or uses signed LastInsertedId.
        if (layout is "nodes" or "both")
        {
            await ExecuteAsync(
                host,
                $$"""
                ALTER TABLE {{
                    Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode)
                }} AUTO_INCREMENT = 9223372036854775808
                """,
                cancellationToken);
        }

        if (layout is "originals" or "both")
        {
            await ExecuteAsync(
                host,
                $$"""
                ALTER TABLE {{
                    Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal)
                }} AUTO_INCREMENT = 9223372036854775808
                """,
                cancellationToken);
        }

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        await SeedTargetNodesAsync(protection, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        var unsignedReferences = UnsignedReferenceCountSql(host, binding.Descriptor, layout, named);

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var actual = await ScalarAsync(host, unsignedReferences, cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2, actual);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(facts.CleanupFailures);
    }

    private static string UnsignedReferenceCountSql(
        NativeContext host,
        GraphModelDescriptor descriptor,
        string layout,
        bool named
    )
    {
        var arc = Table(
            host,
            descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        List<string> predicates = [];
        var from = $$"""{{arc}} AS a""";

        if (layout is "nodes" or "both")
        {
            predicates.Add("a.`FromNode` > 9223372036854775807 AND a.`ToNode` > 9223372036854775807");
        }

        if (layout is "originals" or "both")
        {
            if (named)
            {
                from += $$"""
                     JOIN {{
                         Table(host, descriptor, GraphAdjacencyTableRole.MultiOwner)
                     }} AS o USING (`S0`,`S1`,`S2`,`Generation`,`L0`,`L1`)
                    """;

                predicates.Add("o.`Original` > 9223372036854775807");
            }
            else
            {
                predicates.Add("a.`Original` > 9223372036854775807");
            }
        }

        return $$"""SELECT COUNT(*) FROM {{from}} WHERE {{string.Join(" AND ", predicates)}}""";
    }
}
