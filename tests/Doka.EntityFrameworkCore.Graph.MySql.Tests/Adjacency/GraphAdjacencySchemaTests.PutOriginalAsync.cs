namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    /// <summary>
    /// Rejects a target handle at the local-maintenance boundary before dependent commands execute.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutOriginalAsync_Local_StoreRejectsABootstrapHandleBeforeDependentDml(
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
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var batch = FixtureBatch(rows);
        var stored = FixtureSingle(batch.Rows);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.PutOriginalAsync(
            protection,
            source,
            root,
            stored,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        var count = await CountAsync(
            host,
            binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
            cancellationToken);

        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The invalid call succeeded."),
            CancellationToken.None);

        // Assert
        var query = Assert.IsType<GraphQueryException>(failure);
        Assert.Equal(GraphQueryFailureReason.InvalidRequest, query.Reason);
        Assert.Empty(commands);
        Assert.Equal(0, count);
        Assert.Null(GraphFailures.Inspect(query));
    }

    /// <summary>
    /// Maintains every retained generation from stored values even when the request names the reverse pair.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutOriginalAsync_LocalStoredReadback_MaintainsBothRetainedGenerationsInOriginalOrientation(
        string target,
        string layout,
        bool named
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
            originalPresent: false);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: false);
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
        await InsertOriginalAsync(host, cancellationToken);
        var source =
            operation.Binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var batch = FixtureBatch(rows);
        var row = FixtureSingle(batch.Rows);
        var before = FixtureRetained(execution);

        // Act
        await MySqlGraphAdjacencyStore.PutOriginalAsync(protection, source, root, row, cancellationToken);
        var actual = await ReadArcsAsync(host, operation.Binding.Descriptor, cancellationToken);
        var generations = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(DISTINCT `Generation`) FROM {{
                Table(
                    host,
                    operation.Binding.Descriptor,
                    named
                        ? GraphAdjacencyTableRole.MultiArc
                        : GraphAdjacencyTableRole.SimpleArc)
            }}
            """,
            cancellationToken);

        var owners = named
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.MultiOwner,
                cancellationToken)
            : 0;

        var after = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal([1UL, 2UL], protection.GenerationState.Generations);
        Assert.Equal(2, generations);
        Assert.Equal(4, actual.Count);
        Assert.Equal(2, actual.Count(arc => arc == new ArcRow(0, FirstName, SecondName, (byte)EdgeKind.Undirected)));
        Assert.Equal(2, actual.Count(arc => arc == new ArcRow(1, SecondName, FirstName, (byte)EdgeKind.Undirected)));
        Assert.Equal(
            named
                ? 2
                : 0,
            owners);

        Assert.Equal(before, after);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Rejects genuine current readback outside the operation's native protected logical identity.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutOriginalAsync_SameFrameReadbackOutsideTheHeldLogicalIdentity_CannotCreateDerivedRows(
        string target,
        string layout,
        bool named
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
            originalPresent: false);

        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: false);
        await SeedCoveredAsync(host, operation.Binding, cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        await InsertOriginalAsync(host, cancellationToken);
        await ExecuteAsync(
            host,
            named
                ? "UPDATE `StoreOriginalB` SET `Name` = 'other' WHERE `Graph` = 7"
                : "UPDATE `StoreOriginalB` SET `To` = 'isolate' WHERE `Graph` = 7",
            cancellationToken);

        var source =
            operation.Binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var original = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.PutOriginalAsync(
            protection,
            source,
            root,
            original,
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
            failure ?? throw new InvalidOperationException("The unheld original was accepted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Equal(0, count);
        Assert.False(facts.EffectsMayHaveDispatched);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Restores the entire marker after a real native conflict following successful earlier-generation writes.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutOriginalAsync_ANativeSecondGeneration_ConflictRollsBackOriginalMapsOwnersAndAllPriorArcs(
        string target,
        string layout,
        bool named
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
            originalPresent: false);

        var conflict = new ArcConflict();
        await using var host = database.CreateContext(interceptor: conflict);
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: false);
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
        protection.BeforeEffect();
        await InsertOriginalAsync(host, cancellationToken);
        var source =
            operation.Binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(OriginalB));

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
        var arcRole = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        conflict.InsertPrefix = $$"""INSERT INTO {{Table(host, operation.Binding.Descriptor, arcRole)}}""";
        conflict.Armed = true;

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.PutOriginalAsync(
            protection,
            source,
            root,
            row,
            cancellationToken));

        var retained = execution.RetainedRecords;
        var partial = await CountAsync(host, operation.Binding.Descriptor, arcRole, cancellationToken);
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The native conflict was lost."),
            CancellationToken.None);

        var reconciliation = protection.ReconcileRollback();
        var arcs = await CountAsync(host, operation.Binding.Descriptor, arcRole, cancellationToken);
        var originals = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 7",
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

        var nodes = layout is "nodes" or "both"
            ? await CountAsync(
                host,
                operation.Binding.Descriptor,
                GraphAdjacencyTableRole.CompactNode,
                cancellationToken)
            : 0;

        // Assert
        Assert.Equal(
            1062,
            Assert.IsType<MySqlException>(failure)
                .Number);

        Assert.Same(conflict.Duplicate, failure);
        Assert.True(conflict.Injected);
        Assert.Equal(3, partial);
        Assert.Equal(before, retained);
        Assert.Equal(0, originals);
        Assert.Equal(0, arcs);
        Assert.Equal(0, owners);
        Assert.Equal(0, maps);
        Assert.Equal(
            layout is "nodes" or "both"
                ? 6
                : 0,
            nodes);

        Assert.Equal(MySqlGraphProtectionRollback.NativeLocksRetained, reconciliation);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.FinalIdentityVerified);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(Assert.IsType<MySqlException>(failure)));
        Assert.Equal(0, database.Probe.OpenReaders);
    }
}
