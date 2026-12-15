namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Keeps target population separate from coverage while preserving actual original orientation and native self
    /// aliases.
    /// </summary>
    [Theory]
    [MemberData(nameof(Orientations))]
    public async Task PutTargetOriginalAsync_OwnedTarget_StoresActualOrientationsWithoutClaimingCoverage(
        string target,
        string layout,
        bool named,
        bool self
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, self, cancellationToken);
        await using var host = database.CreateContext();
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
        var batch = FixtureBatch(rows);
        var stored = FixtureSingle(batch.Rows);
        var before = FixtureRetained(execution);

        using var observation = database.Probe.Observe();

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, stored, cancellationToken);
        var actual = await ReadArcsAsync(host, binding.Descriptor, cancellationToken);
        var ownerCount = named
            ? await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.MultiOwner, cancellationToken)
            : 0;

        var nodeCount = layout is "nodes" or "both"
            ? await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken)
            : 0;

        var originalCount = layout is "originals" or "both"
            ? await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactOriginal, cancellationToken)
            : 0;

        var coverage = await ScalarAsync(
            host,
            $$"""
            SELECT SUM(`CoverageValidated`) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }}
            """,
            cancellationToken);

        var active = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} WHERE `ActiveGeneration` IS NOT NULL
            """,
            cancellationToken);

        var after = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            self
                ? 1
                : 2,
            actual.Count);

        Assert.Equal(
            new ArcRow(
                0,
                FirstName,
                self
                    ? FirstName
                    : SecondName,
                (byte)EdgeKind.Undirected),
            actual[0]);

        if (!self)
        {
            Assert.Equal(new ArcRow(1, SecondName, FirstName, (byte)EdgeKind.Undirected), actual[1]);
        }

        Assert.Equal(
            named
                ? 1
                : 0,
            ownerCount);

        Assert.Equal(
            layout is "nodes" or "both"
                ? 3
                : 0,
            nodeCount);

        Assert.Equal(
            layout is "originals" or "both"
                ? 1
                : 0,
            originalCount);

        Assert.Equal(0, coverage);
        Assert.Equal(0, active);
        Assert.Equal(before, after);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>
    /// Releases a partially acquired principal owner when the second current endpoint is unavailable.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutTargetOriginalAsync_MissingSecondEndpoint_ReleasesTheFirstTemporaryPrincipalWithoutDerivedRows(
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
        await host.Database.ExecuteSqlRawAsync(
            "UPDATE `StoreNodes` SET `Enabled` = 0 WHERE `Name` = 'second'",
            cancellationToken);

        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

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
        var before = FixtureRetained(execution);

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(
            protection,
            source,
            root,
            stored,
            cancellationToken));

        var after = execution.RetainedRecords;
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
        var reference = Assert.IsType<GraphReferenceException>(failure);
        Assert.Equal(GraphReferenceRole.Node, reference.Role);
        Assert.Equal(before, after);
        Assert.Equal(0, count);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(facts.CleanupFailures);
        Assert.Null(GraphFailures.Inspect(reference));
    }

    /// <summary>
    /// Requires actual target ownership instead of accepting an ordinary local handle.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutTargetOriginalAsync_Target_StoreRejectsALocalHandleWithoutDerivedDispatch(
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
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken));

        var commands = database.Probe.Commands.ToArray();
        await frame.CompensateAsync(
            failure ?? throw new InvalidOperationException("The invalid call succeeded."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.False(facts.EffectsMayHaveDispatched);
    }

    /// <summary>
    /// Populates the owned target without duplicating retained covered relationships.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task PutTargetOriginalAsync_ANewTarget_DoesNotReinsertAlreadyCoveredRetainedGenerations(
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
        await SeedCoveredAsync(host, binding, cancellationToken);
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
        var original = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, original, cancellationToken);
        var actual = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(
                    host,
                    binding.Descriptor,
                    named
                        ? GraphAdjacencyTableRole.MultiArc
                        : GraphAdjacencyTableRole.SimpleArc)
            }}
            """,
            cancellationToken);

        var active = await ScalarAsync(
            host,
            $$"""SELECT `ActiveGeneration` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)}}""",
            cancellationToken);

        var uncovered = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }} WHERE `Generation` = 3 AND `CoverageValidated` = 0
            """,
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(6, actual);
        Assert.Equal(2, active);
        Assert.Equal(1, uncovered);
        Assert.Equal(3UL, protection.GenerationState.TargetGeneration);
        Assert.Equal([1UL, 2UL, 3UL], protection.GenerationState.Generations);
    }
}
