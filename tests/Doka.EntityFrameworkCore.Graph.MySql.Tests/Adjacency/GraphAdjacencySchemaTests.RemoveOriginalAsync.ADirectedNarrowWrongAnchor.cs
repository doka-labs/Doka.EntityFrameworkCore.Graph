namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphAdjacencySchemaTests
{
    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Rejects a valid narrow endpoint FK that points at another physical principal than the captured original.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task RemoveOriginalAsync_ADirectedNarrowWrongAnchor_DoesNotRepresentTheCapturedOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _servers.CreateDatabaseAsync(
            target,
            model => ConfigureNarrowAdjacency(model, "WrongNarrow_"),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var host = database.CreateContext();
        foreach (var fixtureRow in WrongAnchorRows())
        {
            await NativeDatabase.InsertMappedFixtureRowAsync(host, fixtureRow, cancellationToken);
        }

        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var typed = host
            .Graph<NativeDirectedGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding;

        var binding = typed.HostBinding;
        var bootstrapExecution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var bootstrapFacts = new MySqlGraphMutationBoundary();
        await using var bootstrapFrame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            bootstrapExecution,
            bootstrapFacts,
            cancellationToken);

        using var bootstrap = await MySqlGraphWriteProtection.BootstrapAsync(
            bootstrapFrame,
            binding,
            7L,
            cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            bootstrapFrame,
            source,
            bootstrap.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(bootstrapExecution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(bootstrap, source, root, row, cancellationToken);
        await bootstrapFrame.CompleteAsync(cancellationToken);

        // WHY: Close the completed producer frame before independent native corruption/setup SQL and subsequent
        // validation.
        // ReSharper disable once DisposeOnUsingVariable
        await bootstrapFrame.DisposeAsync();
        await ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation)
            }} SET `CoverageValidated` = 1
            """,
            cancellationToken);

        // WHY: This is an explicit known-population fixture transition, not D's validator or activation API.
        await ExecuteAsync(
            host,
            $$"""
            UPDATE {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope)
            }} SET `ActiveGeneration` = 1, `ActiveShape` = `TargetShape`, `ActiveProof` = 1,
            `TargetGeneration` = NULL, `TargetShape` = NULL
            """,
            cancellationToken);

        await ExecuteAsync(
            host,
            $$"""UPDATE {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc)}} SET `T0` = 13""",
            cancellationToken);

        var request = new GraphEdgeRemoveRequest<long, long, SimpleEdgeKey<long>>(
            typed,
            new SimpleEdgeKey<long>(21, 22, EdgeKind.Directed),
            default);

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken);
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
        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc, cancellationToken);
        await frame.CompensateAsync(
            failure ?? new InvalidOperationException("The unrelated narrow anchor was accepted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(1, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    /// <summary>
    /// Removes the captured old relation through joined, aliased and sparse native witnesses after Host withdrawal.
    /// </summary>
    [Theory]
    [MemberData(nameof(EndpointBindings))]
    public async Task
        RemoveOriginalAsync_CapturedBeforeEndpointBindings_RemoveAfterHostPayloadAndParticipationWithdrawal(
            string target,
            string layout,
            bool named,
            string mode
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, layout, named, false, cancellationToken, mode: mode);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var operation = Local(host, named, remove: true);
        await SeedCoveredAsync(host, operation.Binding, cancellationToken, includeNodeFamilies: true);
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
        var physical = original.Source.Metadata.FindProperty(nameof(OriginalB.ToStorageId))
            ?? throw new InvalidOperationException("The stored target FK is absent from the fixture.");

        protection.BeforeEffect();
        await using (var command = host
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = """
            UPDATE `StoreOriginalB` SET `To` = 'isolate', `ToStorageId` = @physical, `Enabled` = 0
            WHERE `Graph` = 7 AND `Tenant` = 11
            """;

            command.Parameters.Add(
                physical
                    .GetRelationalTypeMapping()
                    .CreateParameter(command, "physical", s_isolate, physical.IsNullable));

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        await ExecuteAsync(
            host,
            "UPDATE `StoreNodes` SET `Enabled` = 0 WHERE `Graph` = 7 AND `Tenant` = 11",
            cancellationToken);

        var before = FixtureRetained(execution);
        using var observation = database.Probe.Observe();

        // Act
        await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken);

        var commands = database.Probe.Commands.ToArray();
        var after = execution.RetainedRecords;
        var arcs = await CountAsync(
            host,
            operation.Binding.Descriptor,
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc,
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

        var originalSurvives = await ScalarAsync(
            host,
            """
            SELECT COUNT(*) FROM `StoreOriginalB`
            WHERE `Graph` = 7 AND `Tenant` = 11 AND `Enabled` = 0 AND `To` = 'isolate'
            """,
            cancellationToken);

        var physicalNodesSurvive = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreNodes` WHERE `Graph` = 7 AND `Tenant` = 11 AND `Enabled` = 0",
            cancellationToken);

        var beforeTarget = original.Value(physical);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0, arcs);
        Assert.Equal(0, owners);
        Assert.Equal(0, maps);
        Assert.Equal(ExpectedRetainedCompactNodes(layout, mode), nodes);

        Assert.Equal(1, originalSurvives);
        Assert.Equal(3, physicalNodesSurvive);
        Assert.Equal(s_second, Assert.IsType<Guid>(beforeTarget));
        Assert.Equal(before, after);
        Assert.Equal([1UL, 2UL], protection.GenerationState.Generations);
        Assert.Contains(
            commands,
            command => command.Sql.StartsWith("SELECT `arc`.`Orientation`", StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains("FROM `StoreNodes` AS p WHERE 1 = 1", StringComparison.Ordinal));

        Assert.DoesNotContain(commands, command => command.Sql.Contains("`Enabled`", StringComparison.Ordinal));
        Assert.Empty(facts.CleanupFailures);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static int ExpectedRetainedCompactNodes(
        string layout,
        string mode
    )
    {
        return layout switch
        {
            "nodes" or "both" => mode switch
            {
                "families" => 12,
                _ => 6,
            },
            _ => 0,
        };
    }

    private static void ConfigureNarrowAdjacency(
        ModelBuilder model,
        string tablePrefix
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Adjacency(storage => storage
            .ToTables(tablePrefix)
            .CompactNodeReferences()
            .CompactOriginalReferences()));
    }

    private static object[] WrongAnchorRows() =>
    [
        new NativeGraphInstance { Id = 7 },
        new NativeNode
        {
            StorageId = 11,
            GraphId = 7,
            Id = 21,
            Enabled = true,
        },
        new NativeNode
        {
            StorageId = 12,
            GraphId = 7,
            Id = 22,
            Enabled = true,
        },
        new NativeNode
        {
            StorageId = 13,
            GraphId = 7,
            Id = 23,
            Enabled = true,
        },
        new NativeEdge
        {
            StorageId = 31,
            GraphId = 7,
            FromId = 21,
            ToId = 22,
            Enabled = true,
        },
    ];
}
