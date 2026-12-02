namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCompactReferenceTests
{
    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ABoundedRetainedStateFailure_ReleasesOnlyActualOwnedRecordsWithoutMapEffects(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 256 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var batch = Assert.IsType<MySqlGraphRows<object?[]>>(rows);
        var row = batch[0];

        // WHY: Exhaust the map operation after genuine setup, independently of metadata's own footprint.
        var reservation = execution.RemainingRetainedRecords!.Value;
        execution.Retain(reservation);
        var before = execution.RetainedRecords;
        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                source,
                root,
                row,
                cancellationToken);
        });

        var after = execution.RetainedRecords;
        var commands = database.Probe.Commands;
        execution.Release(reservation);
        batch.Dispose();

        // WHY: Release compact source/protection ownership before frame compensation or completion and retained-state
        // checks.
        // ReSharper disable once DisposeOnUsingVariable
        root.Dispose();

        // WHY: Protection is released before the parent proof and frame finalization, so no retained child ownership
        // remains.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        await frame.CompensateAsync(failure!, cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();
        var count = await CountAsync(host, binding.Descriptor, Role(original), cancellationToken);

        // Assert
        Assert.IsType<GraphBudgetExceededException>(failure);
        Assert.Equal(before, after);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0L, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("INSERT INTO ", StringComparison.Ordinal));
        Assert.Same(failure, facts.PrimaryFailure);
        Assert.Empty(facts.CleanupFailures);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SingleGraphRoles))]
    public async Task ResolveAsync_RequestedCompactionElidedForNativeNarrowAnchors_NeverAllocatesAPrivateMap(
        string target,
        bool original
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.Adjacency(storage => storage
                    .ToTables("Narrow_")
                    .CompactNodeReferences()
                    .CompactOriginalReferences()));
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await NativeDatabase.InsertMappedFixtureRowAsync(host, new NativeGraphInstance { Id = 7 }, cancellationToken);
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NativeNode
            {
                StorageId = 11,
                GraphId = 7,
                Id = 21,
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NativeEdge
            {
                StorageId = 31,
                GraphId = 7,
                FromId = 21,
                ToId = 21,
                Enabled = true,
            },
            cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding
            .HostBinding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, 7L, cancellationToken);
        var source = binding.Descriptor.Sources.Single(source => source.Kind
            == (original
                ? GraphSourceKind.Edge
                : GraphSourceKind.Node));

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
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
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

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.UnsupportedCombination,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.DoesNotContain(
            binding.Descriptor.Adjacency!.Tables,
            table =>
                table.Role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal);

        Assert.Empty(commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    [Theory]
    [MemberData(nameof(SingleGraphRoles))]
    public async Task ResolveAsync_AFixedUnmappedScope_UsesItsNativeScopeSlotWithoutRequiringAnInstanceRow(
        string target,
        bool original
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            ConfigureFixed,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NodeRow
            {
                Graph = 7,
                Tenant = 11,
                Physical = s_first,
                Name = FirstName,
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NodeRow
            {
                Graph = 8,
                Tenant = 11,
                Physical = s_first,
                Name = "outside",
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new OriginalB
            {
                Graph = 7,
                Tenant = 11,
                Physical = s_original,
                Name = s_originalName,
                From = FirstName,
                To = FirstName,
                Enabled = true,
            },
            cancellationToken);

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<FixedMapGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding
            .HostBinding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, 7L, cancellationToken);
        var source = Source(binding.Descriptor, original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert.Single(
            Assert.IsType<MySqlGraphRows<object?[]>>(rows)
                .Rows);

        // Act
        var id = await ResolveAsync(
            protection,
            protection.GenerationState.TargetGeneration!.Value,
            source,
            root,
            row,
            cancellationToken);

        var slot = await ScalarAsync(
            host,
            $$"""SELECT `ScopeSlot` FROM {{Table(host, binding.Descriptor, Role(original))}}""",
            cancellationToken);

        var instances = await host
            .Set<InstanceRow>()
            .CountAsync(cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // WHY: Complete actual compact-generation frame cleanup before inspecting post-cleanup native counts, failure
        // disposition and zero retained ownership.
        // ReSharper disable once DisposeOnUsingVariable
        await frame.DisposeAsync();

        // Assert
        Assert.True(id > 0);
        Assert.Equal(1L, slot);
        Assert.Equal(0, instances);
        Assert.DoesNotContain(binding.Descriptor.Sources, candidate => candidate.Kind is GraphSourceKind.Instance);
        Assert.True(facts.CompletionValidated);
    }

    [Theory]
    [MemberData(nameof(GeneratedRoles))]
    public async Task ResolveAsync_ARoot_CannotLendItsValuesUnderAnotherDeclaredSourceDescriptor(
        string target,
        bool original,
        bool named
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", named, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = Source(binding.Descriptor, original);
        var otherSource = Source(binding.Descriptor, !original);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 8, cancellationToken);
        var row = Assert
            .IsType<MySqlGraphRows<object?[]>>(rows)[0];

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () =>
        {
            await ResolveAsync(
                protection,
                protection.GenerationState.TargetGeneration!.Value,
                otherSource,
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

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.True(facts.MarkerRolledBack);
    }
}
