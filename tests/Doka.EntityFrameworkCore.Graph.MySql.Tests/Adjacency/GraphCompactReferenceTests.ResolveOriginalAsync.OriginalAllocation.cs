namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ResolveOriginalAsync_OriginalAllocation_RetainsTheCompleteSelectedSparseWitness(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken);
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

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var id = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var repeated = await MySqlGraphCompactReferences.ResolveOriginalAsync(
            protection,
            protection.GenerationState.TargetGeneration.Value,
            source,
            root,
            row,
            cancellationToken);

        var map = binding.Descriptor.Adjacency!.Tables.Single(table =>
            table.Role is GraphAdjacencyTableRole.CompactOriginal);

        var stored = await host
            .Set<Dictionary<string, object>>(map.EntityName)
            .AsNoTracking()
            .SingleAsync(cancellationToken);

        var selected = binding.Descriptor.Adjacency.Originals.Single(original =>
            original.SourcePaths.Contains(source.Path));

        var other = binding.Descriptor.Adjacency.Originals.Single(original =>
            !original.SourcePaths.Contains(source.Path));

        var inserts = database
            .Probe
            .Commands
            .Where(command => command.Sql.StartsWith(
                "INSERT INTO ",
                StringComparison.Ordinal))
            .ToArray();

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(id > 0);
        Assert.Equal(id, repeated);
        Assert.Equal(id, stored["Original"]);
        Assert.Equal(selected.Slot, stored["Source"]);
        var insert = Assert.Single(inserts);
        Assert.DoesNotContain("`Original`", insert.Sql, StringComparison.Ordinal);

        for (var index = 0; index < selected.ScopedPrincipalTuple.Count; index++)
        {
            Assert.Equal(
                root.Value(row, selected.ScopedPrincipalTuple[index].Metadata),
                stored[selected.WitnessTuple[index].Name]);
        }

        Assert.All(other.WitnessTuple, property => Assert.Null(stored[property.Name]));
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(facts.EffectsMayHaveDispatched);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ResolveOriginalAsync_ARealSameFrameOriginalWithAnUnheldLogicalIdentity_CannotObtainAMap(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        protection.BeforeEffect();
        await PutOriginalAsync(
            host,
            named
                ? "OTHER"
                : s_originalName,
            cancellationToken,
            target: named
                ? FirstName
                : IsolateName);

        var source = operation.Binding.Descriptor.Sources.Single(source =>
            source.Metadata.ClrType == typeof(OriginalB));

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveOriginalAsync(
                protection,
                1UL,
                source,
                root,
                row,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var maps = await CountAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.CompactOriginal,
            cancellationToken);

        var originals = await host
            .Set<OriginalB>()
            .Where(storedRow => storedRow.Graph == 7)
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Contains("held native identity", failure.Message, StringComparison.Ordinal);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Equal(0L, maps);
        Assert.Equal(0, originals);
        Assert.True(facts.MarkerRolledBack);
        Assert.True(facts.EffectsMayHaveDispatched);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task ResolveOriginalAsync_HeldOriginalCorrelation_KeepsAReadCancellationBeforeItsDisposalFailure(
        string target,
        string layout,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        using var canceled = new CancellationTokenSource();
        await canceled.CancelAsync();
        var primary = new OperationCanceledException("The owned original correlation was interrupted.", canceled.Token);
        var cleanup = new InvalidOperationException("The actual correlation reader disposal failed after closing.");
        var fault = new ReaderFault(primary, cleanup);
        await using var host = database.CreateContext(interceptor: fault);
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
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
        await PutOriginalAsync(host, s_originalName, cancellationToken);
        var source = Source(operation.Binding.Descriptor, original: true);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        fault.ReadPrefix = "SELECT 1 FROM `MapOriginalB`";
        fault.Enabled = true;

        var retainedBefore = execution.RetainedRecords;

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveOriginalAsync(
                protection,
                1UL,
                source,
                root,
                row,
                cancellationToken);
        });

        var retainedAfter = execution.RetainedRecords;
        var secondaries = facts.CleanupFailures.ToArray();
        var beforePublisher = GraphFailures.Inspect(primary);
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(retainedBefore is > 0);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Same(primary, failure);
        Assert.Equal(
            canceled.Token,
            Assert.IsType<OperationCanceledException>(failure)
                .CancellationToken);

        var secondary = Assert.Single(secondaries);
        Assert.Same(cleanup, secondary);
        Assert.Null(beforePublisher);
        Assert.Same(primary, facts.PrimaryFailure);
        Assert.True(
            Assert.IsType<FaultReader>(fault.Reader)
                .InnerDisposed);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(OriginalLayouts))]
    public async Task
        ResolveOriginalAsync_MissingMapsOfAnExistingOriginal_AreNotSilentlyRecreatedUnderCoveredGenerations(
            string target,
            string layout,
            bool named
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, cancellationToken, originalPresent: false);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        var operation = Local(host, named);
        await SeedCoveredEmptyAsync(host, operation.Binding.Descriptor, cancellationToken);

        // WHY: This deliberate uncoordinated Host insertion corrupts prior complete coverage.
        // A local graph request must detect the missing existing-original map, not implicitly rebuild it.
        await PutOriginalAsync(host, s_originalName, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var existing = Assert.Single(protection.Originals);
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await MySqlGraphCompactReferences.ResolveOriginalAsync(
                protection,
                1UL,
                existing.Source,
                existing.Root,
                existing.Values,
                cancellationToken);
        });

        var commands = database.Probe.Commands;
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var count = await CountAsync(
            host,
            operation.Binding.Descriptor,
            GraphAdjacencyTableRole.CompactOriginal,
            cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(0L, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.True(facts.MarkerRolledBack);
    }
}
