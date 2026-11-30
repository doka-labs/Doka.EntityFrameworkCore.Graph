namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks actual derived DML against native relationships and independent stored-row oracles.</summary>
public sealed class GraphAdjacencySchemaTests
{
    private const string FirstName = "r\u00e9sum\u00e9 ";
    private const string SecondName = "second";
    private static readonly string s_originalName = "e" + (char)0x0301 + "dge ";
    private static readonly ScopeKey s_scope = new(2, 11, 7);
    private static readonly Guid s_first = new("11111111-1111-1111-1111-111111111111");
    private static readonly Guid s_second = new("22222222-2222-2222-2222-222222222222");
    private static readonly Guid s_isolate = new("33333333-3333-3333-3333-333333333333");
    private static readonly Guid s_original = new("dddddddd-dddd-dddd-dddd-dddddddddddd");
    private readonly GraphDatabaseFixture _servers;

    public GraphAdjacencySchemaTests(
        GraphDatabaseFixture servers
    )
    {
        _servers = servers;
    }

    /// <summary>Uses every actual layout in simple and named multigraph mode.</summary>
    public static TheoryData<string, string, bool> Layouts => Cases();

    /// <summary>Separates native self aliases from two-orientation originals in every layout and mode.</summary>
    public static TheoryData<string, string, bool, bool> Orientations
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Exercises joined principals, deduplicated aliases and disjoint literal families.</summary>
    public static TheoryData<string, string, bool, string> EndpointBindings
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, "joined");
                        cases.Add(target.Alias, layout, named, "aliases");
                        cases.Add(target.Alias, layout, named, "families");
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Separates custom native kind constants from their structural enum representation.</summary>
    public static TheoryData<string, string, bool, string, bool> MappedKinds
    {
        get
        {
            var cases = new TheoryData<string, string, bool, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        foreach (var directed in new[] { false, true })
                        {
                            cases.Add(target.Alias, layout, named, "text-kind", directed);
                            cases.Add(target.Alias, layout, named, "number-kind", directed);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses every explicitly selected native MariaDB target.</summary>
    public static TheoryData<string> Targets
    {
        get
        {
            var cases = new TheoryData<string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias);
            }

            return cases;
        }
    }

    /// <summary>Separates failure in stored-before evidence from derived-orientation validation.</summary>
    public static TheoryData<string, string, bool, bool> ReaderFailures
    {
        get
        {
            var cases = new TheoryData<string, string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "native", "nodes", "originals", "both" })
                {
                    foreach (var named in new[] { false, true })
                    {
                        cases.Add(target.Alias, layout, named, false);
                        cases.Add(target.Alias, layout, named, true);
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Uses each layout with an actual generated compact role.</summary>
    public static TheoryData<string, string, bool> GeneratedLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "nodes", "originals", "both" })
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Uses the two layouts with actual compact-original maps in both graph modes.</summary>
    public static TheoryData<string, string, bool> OriginalLayouts
    {
        get
        {
            var cases = new TheoryData<string, string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var layout in new[] { "originals", "both" })
                {
                    cases.Add(target.Alias, layout, false);
                    cases.Add(target.Alias, layout, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets independent protected, wrong-scope, contradictory and ordinary address cases.</summary>
    public static TheoryData<string, int> OwnedAddressCases
    {
        get
        {
            var cases = new TheoryData<string, int>();
            var targets = MariaDbTarget.Selected();

            // WHY: Retain each selected target's catalog order while assigning independent address cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                for (var variant = 0; variant < 4; variant++)
                {
                    cases.Add(targets[targetIndex].Alias, variant);
                }
            }

            return cases;
        }
    }

    private static TheoryData<string, string, bool> Cases()
    {
        var cases = new TheoryData<string, string, bool>();

        var selectedTargets = MariaDbTarget.Selected();

        // WHY: Preserve catalog order when generating each selected native target's test cases.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
        {
            var target = selectedTargets[targetIndex];
            foreach (var layout in new[] { "native", "nodes", "originals", "both" })
            {
                cases.Add(target.Alias, layout, false);
                cases.Add(target.Alias, layout, true);
            }
        }

        return cases;
    }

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
            ? await CountAsync(
                host,
                binding.Descriptor,
                GraphAdjacencyTableRole.MultiOwner,
                cancellationToken)
            : 0;

        var nodeCount = layout is "nodes" or "both"
            ? await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode, cancellationToken)
            : 0;

        var originalCount = layout is "originals" or "both"
            ? await CountAsync(
                host,
                binding.Descriptor,
                GraphAdjacencyTableRole.CompactOriginal,
                cancellationToken)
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
        var source = operation.Binding.Descriptor.Sources.Single(source =>
            source.Metadata.ClrType == typeof(OriginalB));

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
    /// Withdraws derived participation while preserving physical Host rows and isolated-node maps.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_Removal_WithdrawsDerivedParticipationWhileTheOriginalAndIsolatedNodesSurvive(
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

        // WHY: Capture participation before the Host transition; the original row and physical
        // endpoint principals survive. Named removal must not invent caller endpoint requirements.
        await ExecuteAsync(host, "UPDATE `StoreOriginalB` SET `Enabled` = 0 WHERE `Graph` = 7", cancellationToken);

        if (named)
        {
            await ExecuteAsync(host, "UPDATE `StoreNodes` SET `Enabled` = 0 WHERE `Graph` = 7", cancellationToken);
        }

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

        var surviving = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 7 AND `Enabled` = 0",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0, arcs);
        Assert.Equal(0, owners);
        Assert.Equal(0, maps);
        Assert.Equal(
            layout is "nodes" or "both"
                ? 6
                : 0,
            nodes);

        Assert.Equal(1, surviving);
        Assert.Equal([1UL, 2UL], protection.GenerationState.Generations);

        if (named)
        {
            Assert.Null(protection.From);
            Assert.Null(protection.To);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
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

        var source = operation.Binding.Descriptor.Sources.Single(source =>
            source.Metadata.ClrType == typeof(OriginalB));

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

    /// <summary>
    /// Releases repeated bounded principal owners while retaining independent original snapshots.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task
        ReadOriginalEndpointsAsync_RepeatedTemporaryEndpointOwners_PreserveIndependentlyHeldOriginalWitnesses(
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
        List<(object? Physical, long? Retained)> results = [];
        var physical = original.Source.Metadata.FindProperty(nameof(OriginalB.Physical))
            ?? throw new InvalidOperationException("The original fixture lost its physical key.");

        // Act
        for (var index = 0; index < 16; index++)
        {
            using (await protection.ReadOriginalEndpointsAsync(
                original.Source,
                original.Root,
                original.Values,
                cancellationToken))
            {
                // WHY: Each iteration deliberately ends the temporary owner before examining the
                // independent protected original and actual retained ledger.
            }

            results.Add((original.Value(physical), execution.RetainedRecords));
        }

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(16, results.Count);
        Assert.All(
            results,
            result =>
            {
                Assert.Equal(s_original, Assert.IsType<Guid>(result.Physical));
                Assert.Equal(before, result.Retained);
            });

        Assert.Equal(before, execution.RetainedRecords);
        Assert.Same(original, Assert.Single(protection.Originals));
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Rejects a current source root that does not own the exact protected-before snapshot.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_Removal_RejectsASeparateCurrentRootThatDoesNotOwnTheProtectedBeforeSnapshot(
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
        var source = FixtureSingle(protection.Originals)
            .Source;

        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        using var observation = database.Probe.Observe();

        // Act
        var failure = await Record.ExceptionAsync(async () => await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            source,
            root,
            row,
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
            ?? throw new InvalidOperationException("The unowned snapshot was accepted."),
            CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphQueryFailureReason.InvalidRequest,
            Assert.IsType<GraphQueryException>(failure)
                .Reason);

        Assert.Empty(commands);
        Assert.Equal(4, count);
        Assert.False(facts.EffectsMayHaveDispatched);
    }

    /// <summary>
    /// Preserves native principal values for joined endpoints, direct aliases and selected literal families.
    /// </summary>
    [Theory]
    [MemberData(nameof(EndpointBindings))]
    public async Task PutTargetOriginalAsync_ActualEndpointBindings_PreserveTheSelectedFamilyAndNativePrincipalValues(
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

        using var observation = database.Probe.Observe();

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var arcs = await ReadArcsAsync(host, binding.Descriptor, cancellationToken);
        var role = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var selected = layout is "nodes" or "both"
            ? await ScalarAsync(
                host,
                $$"""
                SELECT COUNT(*) FROM {{
                    Table(host, binding.Descriptor, GraphAdjacencyTableRole.CompactNode)
                }} WHERE `N0` = 3
                """,
                cancellationToken)
            : await ScalarAsync(
                host,
                $$"""SELECT COUNT(*) FROM {{Table(host, binding.Descriptor, role)}} WHERE `F0` = 3 AND `T0` = 3""",
                cancellationToken);

        var after = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2, arcs.Count);
        Assert.Equal(new ArcRow(0, FirstName, SecondName, (byte)EdgeKind.Undirected), arcs[0]);
        Assert.Equal(new ArcRow(1, SecondName, FirstName, (byte)EdgeKind.Undirected), arcs[1]);
        Assert.Equal(
            layout is "nodes" or "both"
                ? 3
                : 2,
            selected);

        Assert.Equal(before, after);

        if (mode is "joined")
        {
            Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.SourceKey!.BindingKind);
            Assert.Equal(GraphEndpointBindingKind.PrincipalJoin, source.TargetKey!.BindingKind);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
    }

    /// <summary>
    /// Detects a missing retained nonself orientation before dispatching derived deletion.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_AMissingRetainedNonselfOrientation_IsRejectedBeforeDerivedRemoval(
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
        var role = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        await ExecuteAsync(
            host,
            $$"""
            DELETE FROM {{Table(host, operation.Binding.Descriptor, role)}}
            WHERE `Generation` = 1 AND `Orientation` = 1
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
        var count = await CountAsync(host, operation.Binding.Descriptor, role, cancellationToken);
        var missing = failure ?? new InvalidOperationException("A corrupt partial relation was accepted.");
        await frame.CompensateAsync(missing, CancellationToken.None);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(failure)
                .Reason);

        Assert.Equal(3, count);
        Assert.DoesNotContain(commands, command => command.Sql.StartsWith("DELETE FROM ", StringComparison.Ordinal));
        Assert.False(facts.EffectsMayHaveDispatched);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Resolves mapped text and numeric structural kinds through native declared comparisons.
    /// </summary>
    [Theory]
    [MemberData(nameof(MappedKinds))]
    public async Task PutTargetOriginalAsync_CustomMappedKindConstants_AreComparedNativelyBeforeDerivingOrientations(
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
        var binding = CreateBinding(host, named);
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

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var actual = await ReadArcsAsync(host, binding.Descriptor, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(
            directed
                ? 1
                : 2,
            actual.Count);

        Assert.Equal(
            new ArcRow(
                0,
                FirstName,
                SecondName,
                (byte)(directed
                    ? EdgeKind.Directed
                    : EdgeKind.Undirected)),
            actual[0]);

        if (!directed)
        {
            Assert.Equal(new ArcRow(1, SecondName, FirstName, (byte)EdgeKind.Undirected), actual[1]);
        }

        Assert.Equal(0, database.Probe.OpenReaders);
    }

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
        var source = operation.Binding.Descriptor.Sources.Single(source =>
            source.Metadata.ClrType == typeof(OriginalB));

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

    /// <summary>
    /// Stores the actual compiler-selected narrow Host anchors when requested compact maps are elided.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PutTargetOriginalAsync_ElidedCompaction_StoresActualNarrowHostAnchorsInsteadOfLogicalKeyValues(
        string target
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
                    .ToTables("StoreNarrow_")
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
            new NativeNode
            {
                StorageId = 12,
                GraphId = 7,
                Id = 22,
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
                ToId = 22,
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
        var source = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(execution, 2, cancellationToken);
        var row = FixtureSingle(
            FixtureBatch(rows)
                .Rows);

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var from = await ScalarAsync(
            host,
            $$"""SELECT `F0` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc)}}""",
            cancellationToken);

        var to = await ScalarAsync(
            host,
            $$"""SELECT `T0` FROM {{Table(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc)}}""",
            cancellationToken);

        var count = await CountAsync(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc, cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(11, from);
        Assert.Equal(12, to);
        Assert.Equal(1, count);
        Assert.DoesNotContain(
            binding.Descriptor.Adjacency!.Tables,
            table =>
                table.Role is GraphAdjacencyTableRole.CompactNode or GraphAdjacencyTableRole.CompactOriginal);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Uses the fixed unmapped scope slot without requiring an instance population.
    /// </summary>
    [Theory]
    [MemberData(nameof(Targets))]
    public async Task PutTargetOriginalAsync_AFixedScope_StoresItsActualScopeSlotWithoutAnInstancePopulation(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "both", false, false, cancellationToken, mode: "fixed");
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = host
            .Graph<FixedStoreGraph>()
            .InGraph(7L)
            .Mutations()
            .Binding
            .HostBinding;

        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, 7L, cancellationToken);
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

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var count = await ScalarAsync(
            host,
            $$"""
            SELECT COUNT(*) FROM {{
                Table(host, binding.Descriptor, GraphAdjacencyTableRole.SimpleArc)
            }} WHERE `ScopeSlot` = 1
            """,
            cancellationToken);

        var instances = await ScalarAsync(host, "SELECT COUNT(*) FROM `StoreInstances`", cancellationToken);
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2, count);
        Assert.Equal(0, instances);
        Assert.DoesNotContain(
            binding.Descriptor.Sources,
            mappedSource => mappedSource.Kind is GraphSourceKind.Instance);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

    /// <summary>
    /// Deletes derived rows before the original while retaining the complete relation in another scope.
    /// </summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task RemoveOriginalAsync_ExplicitDerivedRemoval_PrecedesExactOriginalDeleteAndPreservesAnotherScope(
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
        var otherScope = new ScopeKey(2, 11, 8);
        await SeedCoveredAsync(host, CreateBinding(host, named, otherScope), cancellationToken, otherScope);
        var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            operation.Binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await operation.Protect(frame, cancellationToken);
        var original = FixtureSingle(protection.Originals);
        var role = named
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        // Act
        await MySqlGraphAdjacencyStore.RemoveOriginalAsync(
            protection,
            original.Source,
            original.Root,
            original.Values,
            cancellationToken);

        var remainingBeforeOriginalDelete = await ScalarAsync(
            host,
            $$"""SELECT COUNT(*) FROM {{Table(host, operation.Binding.Descriptor, role)}} WHERE `S2` = 7""",
            cancellationToken);

        await using (var command = host
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = """
            DELETE FROM `StoreOriginalB` WHERE `Graph` = 7 AND `Tenant` = 11 AND `Physical` = @physical
            """;

            var parameter = command.CreateParameter();
            parameter.ParameterName = "physical";
            parameter.Value = s_original.ToString();
            command.Parameters.Add(parameter);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var otherArcs = await ScalarAsync(
            host,
            $$"""SELECT COUNT(*) FROM {{Table(host, operation.Binding.Descriptor, role)}} WHERE `S2` = 8""",
            cancellationToken);

        var otherOriginal = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 8",
            cancellationToken);

        var removedOriginal = await ScalarAsync(
            host,
            "SELECT COUNT(*) FROM `StoreOriginalB` WHERE `Graph` = 7",
            cancellationToken);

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

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(0, remainingBeforeOriginalDelete);
        Assert.Equal(0, removedOriginal);
        Assert.Equal(1, otherOriginal);
        Assert.Equal(4, otherArcs);
        Assert.Equal(
            layout is "originals" or "both"
                ? 2
                : 0,
            maps);

        Assert.Equal(
            layout is "nodes" or "both"
                ? 12
                : 0,
            nodes);

        Assert.Equal(0, database.Probe.OpenReaders);
    }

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

    private static Task ChangeReverseTargetAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        CancellationToken cancellationToken
    ) => ChangeArcEndpointAsync(
        host,
        descriptor,
        GraphAdjacencyEndpointSide.To,
        1,
        cancellationToken);

    private static async Task ChangeArcEndpointAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        GraphAdjacencyEndpointSide side,
        byte orientation,
        CancellationToken cancellationToken
    )
    {
        var role = descriptor.IsMultigraph
            ? GraphAdjacencyTableRole.MultiArc
            : GraphAdjacencyTableRole.SimpleArc;

        var table = Table(host, descriptor, role);
        var prefix = side is GraphAdjacencyEndpointSide.From
            ? "F"
            : "T";

        var compactColumn = side is GraphAdjacencyEndpointSide.From
            ? "FromNode"
            : "ToNode";

        var position = orientation.ToString(CultureInfo.InvariantCulture);

        if (descriptor.Adjacency!.Tables.Any(item => item.Role is GraphAdjacencyTableRole.CompactNode))
        {
            await ExecuteAsync(
                host,
                $$"""
                UPDATE {{table}} SET `{{compactColumn}}` = (SELECT `Node` FROM {{
                    Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
                }}
                WHERE `S2` = 7 AND `Generation` = 1 AND `N0` = 3 AND `N1` = 'isolate')
                WHERE `S2` = 7 AND `Generation` = 1 AND `Orientation` = {{position}}
                """,
                cancellationToken);

            return;
        }

        var endpoint = descriptor.Adjacency.Endpoints.Single(item => item.Side == side);
        var values = new Dictionary<IProperty, object?>();

        for (var index = 0; index < endpoint.PrincipalTuple.Count; index++)
        {
            values[endpoint.WitnessTuple[index].Metadata] = endpoint.PrincipalTuple[index].Name switch
            {
                nameof(NodeRow.Graph) => 7L,
                nameof(NodeRow.Tenant) => 11L,
                nameof(NodeRow.Physical) => s_isolate,
                nameof(NodeRow.Name) => "isolate",
                _ => throw new InvalidOperationException("The fixture omitted an actual native principal field."),
            };
        }

        var mapping = host.Model.FindEntityType(
                descriptor.Adjacency.Tables.Single(item => item.Role == role)
                    .EntityName)
            ?? throw new InvalidOperationException("The native arc fixture lost its actual metadata.");

        var kind = mapping.FindProperty(prefix + "0")
            ?? throw new InvalidOperationException("The literal endpoint coordinate is absent.");

        var identity = mapping.FindProperty(prefix + "1")
            ?? throw new InvalidOperationException("The mapped endpoint coordinate is absent.");

        values[kind] = (byte)3;
        values[identity] = "isolate";
        var sql = host.GetService<ISqlGenerationHelper>();
        var store = StoreObjectIdentifier.Table(
            mapping.GetTableName()
            ?? throw new InvalidOperationException("The native fixture lost its actual table."),
            mapping.GetSchema());

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        var assignments = new List<string>(values.Count);

        foreach (var (property, value) in values)
        {
            var name = "corrupt" + assignments.Count.ToString(CultureInfo.InvariantCulture);
            var column = property.GetColumnName(store)
                ?? throw new InvalidOperationException("The native fixture lost an actual mapped column.");

            assignments.Add($$"""{{sql.DelimitIdentifier(column)}} = @{{name}}""");
            command.Parameters.Add(
                property
                    .GetRelationalTypeMapping()
                    .CreateParameter(
                        command,
                        name,
                        value,
                        property.IsNullable));
        }

        command.CommandText = $$"""
            UPDATE {{table}} SET {{string.Join(", ", assignments)}}
            WHERE `S2` = 7 AND `Generation` = 1 AND `Orientation` = {{position}}
            """;

        await command.ExecuteNonQueryAsync(cancellationToken);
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

    /// <summary>Rejects saved generation authority after its operation releases the owned native evidence.</summary>
    [Theory]
    [MemberData(nameof(Layouts))]
    public async Task Dispose_SavedGenerationAuthority_CannotOutliveItsOperation(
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
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(
            binding,
            execution,
            facts,
            cancellationToken);

        using var protection = await MySqlGraphWriteProtection.BootstrapAsync(
            frame,
            binding,
            s_scope,
            cancellationToken);

        var authority = protection.GenerationState;
        var generation = FixtureTarget(protection);
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Dispose the protection to verify that both saved generation authority and later property access reject
        // reuse.
        // ReSharper disable once DisposeOnUsingVariable
        protection.Dispose();
        var savedFailure = Record.Exception(() => authority.RequireGeneration(generation));

        // WHY: The released protection is intentionally accessed to verify its disposed-state rejection.
        // ReSharper disable once AccessToDisposedClosure
        var accessFailure = Record.Exception(() => _ = protection.GenerationState);

        // Assert
        Assert.IsType<ObjectDisposedException>(savedFailure);
        Assert.IsType<ObjectDisposedException>(accessFailure);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Empty(database.Probe.Commands);
        Assert.Equal(0, database.Probe.OpenReaders);
    }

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

        using var stale =
            await MySqlGraphWriteProtection.BootstrapAsync(firstFrame, binding, s_scope, cancellationToken);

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

        var arc = Table(
            host,
            binding.Descriptor,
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
                         Table(host, binding.Descriptor, GraphAdjacencyTableRole.MultiOwner)
                     }} AS o USING (`S0`,`S1`,`S2`,`Generation`,`L0`,`L1`)
                    """;

                predicates.Add("o.`Original` > 9223372036854775807");
            }
            else
            {
                predicates.Add("a.`Original` > 9223372036854775807");
            }
        }

        // Act
        await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(protection, source, root, row, cancellationToken);
        var actual = await ScalarAsync(
            host,
            $$"""SELECT COUNT(*) FROM {{from}} WHERE {{string.Join(" AND ", predicates)}}""",
            cancellationToken);

        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Equal(2, actual);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(facts.CleanupFailures);
    }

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
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);
                model.HasGraph<NativeDirectedGraph>(graph => graph.Adjacency(storage => storage
                    .ToTables("WrongNarrow_")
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
            new NativeNode
            {
                StorageId = 12,
                GraphId = 7,
                Id = 22,
                Enabled = true,
            },
            cancellationToken);

        await NativeDatabase.InsertMappedFixtureRowAsync(
            host,
            new NativeNode
            {
                StorageId = 13,
                GraphId = 7,
                Id = 23,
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
                ToId = 22,
                Enabled = true,
            },
            cancellationToken);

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
            failure
            ?? new InvalidOperationException("The unrelated narrow anchor was accepted."),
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

    /// <summary>
    /// Reuses the actual complete physical scope barrier while preserving every current principal read.
    /// </summary>
    [Theory]
    [MemberData(nameof(EndpointBindings))]
    public async Task
        ReadOriginalEndpointsAsync_BootstrapScopeProtection_AvoidsRedundantEndpointGuardsButKeepsCurrentAdmissionReads(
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
        var binding = CreateBinding(host, named);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var setup = database.Probe.Commands.ToArray();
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

        var physical = host
                .Model
                .FindEntityType(typeof(NodeRow))
                ?.FindProperty(nameof(NodeRow.Physical))
            ?? throw new InvalidOperationException("The actual node fixture lost its physical identity.");

        var guardPrefix = $$"""
            FROM `StoreNodes` {{(database.Target.IsMariaDb ? "FORCE INDEX" : "USE INDEX")}} (
            """;

        var before = FixtureRetained(execution);
        using var observation = database.Probe.Observe();
        object? from;
        object? to;

        // Act
        using (var principals = await protection.ReadOriginalEndpointsAsync(source, root, row, cancellationToken))
        {
            from = principals.From.Value(physical);
            to = principals.To.Value(physical);
        }

        var commands = database.Probe.Commands.ToArray();
        var catalogs = commands.Count(command => command.Sql.StartsWith(
                "SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,",
                StringComparison.Ordinal)
            && command.Sql.Contains("FROM information_schema.STATISTICS ", StringComparison.Ordinal));

        var guards = commands.Count(command => command.Sql.Contains(guardPrefix, StringComparison.Ordinal));

        var captures = commands.Count(command => command.Sql.Contains(" FROM (\n", StringComparison.Ordinal)
            && command.Sql.Contains("FROM `StoreNodes` AS p WHERE (", StringComparison.Ordinal));

        var after = execution.RetainedRecords;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        Assert.Contains(
            setup,
            command => command.Sql.Contains(
                    guardPrefix,
                    StringComparison.Ordinal)
                && command.Sql.EndsWith(" FOR UPDATE", StringComparison.Ordinal));

        Assert.Equal(0, catalogs);
        Assert.Equal(0, guards);
        Assert.Equal(
            mode is "aliases"
                ? 4
                : 2,
            captures);

        Assert.Equal(s_first, Assert.IsType<Guid>(from));
        Assert.Equal(s_second, Assert.IsType<Guid>(to));
        Assert.Equal(before, after);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    /// <summary>Preserves one independently selected complete address contract under a held owner scope.</summary>
    /// <param name="target">The selected native server.</param>
    /// <param name="variant">The protected, wrong-scope, contradictory or ordinary binding form.</param>
    [Theory]
    [MemberData(nameof(OwnedAddressCases))]
    public async Task BindAddress_AnOwnedAddress_KeepsItsScopeAndAllOverlappingCoordinates(
        string target,
        int variant
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, "native", false, false, cancellationToken);
        await using var host = database.CreateContext();
        await OpenAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var binding = CreateBinding(host, false);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 128 },
            cancellationToken);

        var facts = new MySqlGraphMutationBoundary();
        await using var frame = await MySqlGraphMutationScope.OpenAsync(binding, execution, facts, cancellationToken);
        using var protection =
            await MySqlGraphWriteProtection.BootstrapAsync(frame, binding, s_scope, cancellationToken);

        var source = binding.Descriptor.Sources.Single(source => source.Metadata.ClrType == typeof(NodeRow));
        var address = new[] { nameof(NodeRow.Graph), nameof(NodeRow.Tenant), nameof(NodeRow.Physical) }
            .Select(name => source.Metadata.FindProperty(name)
                ?? throw new InvalidOperationException("The fixture lost its complete mapped node address."))
            .ToArray();

        var selectedAddress = variant is 2
            ? address
                .Concat([address[2]])

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()
            : address;

        object?[] values = variant switch
        {
            0 or 3 => [s_scope.Graph, s_scope.Tenant, s_first],
            1 => [s_scope.Graph + 1, s_scope.Tenant, s_first],
            2 => [s_scope.Graph, s_scope.Tenant, s_first, s_second],
            _ => throw new ArgumentOutOfRangeException(nameof(variant)),
        };

        var effectsBefore = facts.EffectsMayHaveDispatched;
        var retainedBefore = FixtureRetained(execution);
        var guardPrefix = $$"""
            FROM `StoreNodes` {{(database.Target.IsMariaDb ? "FORCE INDEX" : "USE INDEX")}} (
            """;

        object? primed = null;

        if (variant is not 0)
        {
            // WHY: Warm the held owner with a valid address before testing reuse for a different binding.
            // A cached accepted prefix must not hide a foreign scope, contradiction, or ordinary-read guard.
            using var warm = MySqlGraphWriterSourceQuery.BindAddress(
                protection,
                source,
                address,
                [s_scope.Graph, s_scope.Tenant, s_first],
                MySqlGraphWriterLock.Share);

            using var warmRows = await warm.ReadAsync(execution, 2, cancellationToken);
            primed = warm.Value(
                FixtureSingle(
                    FixtureBatch(warmRows)
                        .Rows),
                address[2]);
        }

        using var observation = database.Probe.Observe();
        bool hasRows;
        object? actual;

        // Act
        using (var root = variant is 3
            ? MySqlGraphWriterSourceQuery.BindAddress(
                frame,
                source,
                protection.GraphKey,
                selectedAddress,
                values,
                MySqlGraphWriterLock.Share)
            : MySqlGraphWriterSourceQuery.BindAddress(
                protection,
                source,
                selectedAddress,
                values,
                MySqlGraphWriterLock.Share))
        using (var rows = await root.ReadAsync(execution, 2, cancellationToken))
        {
            hasRows = rows is not null;
            actual = rows is null
                ? null
                : root.Value(
                    FixtureSingle(
                        FixtureBatch(rows)
                            .Rows),
                    address[2]);
        }

        var commands = database.Probe.Commands;
        var effectsAfter = facts.EffectsMayHaveDispatched;
        var retainedAfter = execution.RetainedRecords;
        var openReadersAfterRead = database.Probe.OpenReaders;
        await frame.CompleteAsync(cancellationToken);

        // Assert
        if (variant is not 0)
        {
            Assert.Equal(s_first, primed);
        }

        if (variant is 1 or 2)
        {
            Assert.False(hasRows);
        }
        else
        {
            Assert.True(hasRows);
            Assert.Equal(s_first, actual);
        }

        if (variant is 3)
        {
            Assert.Contains(commands, command => command.Sql.Contains(guardPrefix, StringComparison.Ordinal));
        }
        else
        {
            Assert.DoesNotContain(commands, command => command.Sql.Contains(guardPrefix, StringComparison.Ordinal));
        }

        Assert.Equal(effectsBefore, effectsAfter);
        Assert.Equal(retainedBefore, retainedAfter);
        Assert.Equal(0, openReadersAfterRead);
    }

    /// <summary>Requires a real fixture input batch before the subject operation begins.</summary>
    private static MySqlGraphRows<object?[]> FixtureBatch(
        MySqlGraphRows<object?[]>? rows
    ) => rows
        ?? throw new InvalidOperationException("The fixture requires a scalar input batch.");

    /// <summary>Requires one known fixture input without asserting the subject operation's behavior.</summary>
    private static T FixtureSingle<T>(
        IReadOnlyList<T> values
    ) => values is { Count: 1 }
        ? values[0]
        : throw new InvalidOperationException("The fixture requires exactly one current input witness.");

    /// <summary>Requires enabled retained-state accounting for a fixture that measures ownership.</summary>
    private static long FixtureRetained(
        GraphExecutionScope execution
    ) => execution.RetainedRecords
        ?? throw new InvalidOperationException("The fixture requires enabled retained-state accounting.");

    /// <summary>Requires the actual target produced by fixture bootstrap before population.</summary>
    private static ulong FixtureTarget(
        MySqlGraphWriteProtection protection
    ) => protection.GenerationState.TargetGeneration
        ?? throw new InvalidOperationException("The fixture requires its actual bootstrap target.");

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
                    .CreateParameter(
                        command,
                        "physical",
                        s_isolate,
                        physical.IsNullable));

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
        Assert.Equal(
            layout switch
            {
                "nodes" or "both" => mode switch
                {
                    "families" => 12,
                    _ => 6,
                },
                _ => 0,
            },
            nodes);

        Assert.Equal(1, originalSurvives);
        Assert.Equal(3, physicalNodesSurvive);
        Assert.Equal(s_second, Assert.IsType<Guid>(beforeTarget));
        Assert.Equal(before, after);
        Assert.Equal([1UL, 2UL], protection.GenerationState.Generations);
        Assert.Contains(
            commands,
            command => command.Sql.StartsWith(
                "SELECT `arc`.`Orientation`",
                StringComparison.Ordinal));

        Assert.DoesNotContain(
            commands,
            command => command.Sql.Contains(
                "FROM `StoreNodes` AS p WHERE 1 = 1",
                StringComparison.Ordinal));

        Assert.DoesNotContain(commands, command => command.Sql.Contains("`Enabled`", StringComparison.Ordinal));
        Assert.Empty(facts.CleanupFailures);
        Assert.True(facts.EffectsMayHaveDispatched);
        Assert.True(facts.CompletionValidated);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
    }

    private static PlannedOperation Local(
        NativeContext host,
        bool named,
        bool remove,
        EdgeKind kind = EdgeKind.Undirected
    )
    {
        var from = new NodeKey(
            3,
            kind is EdgeKind.Directed
                ? "RESUME"
                : SecondName);

        var to = new NodeKey(
            3,
            kind is EdgeKind.Directed
                ? SecondName
                : "RESUME");

        var structure = new EdgeInput<NodeKey>(from, to);

        if (named)
        {
            var binding = host
                .Graph<NamedStoreGraph>()
                .InGraph(s_scope)
                .Mutations()
                .Binding;

            var key = new OriginalKey(5, "EDGE");

            if (remove)
            {
                var request = new GraphEdgeRemoveRequest<ScopeKey, NodeKey, OriginalKey>(binding, key, default);

                return new PlannedOperation(
                    binding.HostBinding,
                    (frame, cancellationToken) =>
                        MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
            }

            var add = new GraphEdgeAddRequest<ScopeKey, NodeKey, OriginalKey>(binding, key, structure, default);

            return new PlannedOperation(
                binding.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, add, cancellationToken));
        }

        var simple = host
            .Graph<SimpleStoreGraph>()
            .InGraph(s_scope)
            .Mutations()
            .Binding;

        var identity = new SimpleEdgeKey<NodeKey>(from, to, kind);

        if (remove)
        {
            var request = new GraphEdgeRemoveRequest<ScopeKey, NodeKey, SimpleEdgeKey<NodeKey>>(
                simple,
                identity,
                default);

            return new PlannedOperation(
                simple.HostBinding,
                (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, request, cancellationToken));
        }

        var operation = new GraphEdgeAddRequest<ScopeKey, NodeKey, SimpleEdgeKey<NodeKey>>(
            simple,
            identity,
            structure,
            default);

        return new PlannedOperation(
            simple.HostBinding,
            (frame, cancellationToken) => MySqlGraphWriteProtection.LocalAsync(frame, operation, cancellationToken));
    }

    /// <summary>Sets up a known relation; this fixture transition is not a rebuild/coverage implementation.</summary>
    private static async Task SeedCoveredAsync(
        NativeContext host,
        GraphBinding binding,
        CancellationToken cancellationToken,
        ScopeKey? scope = null,
        bool includeNodeFamilies = false
    )
    {
        var graph = scope ?? s_scope;

        for (var generationIndex = 0; generationIndex < 2; generationIndex++)
        {
            var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
            var facts = new MySqlGraphMutationBoundary();
            await using var frame = await MySqlGraphMutationScope.OpenAsync(
                binding,
                execution,
                facts,
                cancellationToken);

            using var protection = await MySqlGraphWriteProtection.BootstrapAsync(
                frame,
                binding,
                graph,
                cancellationToken);

            await SeedTargetNodesAsync(protection, cancellationToken);

            if (includeNodeFamilies)
            {
                await SeedTargetNodeFamiliesAsync(protection, cancellationToken);
            }

            // WHY: Seed each declared edge source in descriptor order before qualifying coverage.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = binding.Descriptor.Sources[sourceIndex];

                if (source.Kind is not GraphSourceKind.Edge)
                {
                    continue;
                }

                using var root = MySqlGraphWriterSourceQuery.BindScope(
                    frame,
                    source,
                    protection.GraphKey,
                    MySqlGraphWriterLock.Share);

                using var rows = await root.ReadAsync(execution, 2, cancellationToken);

                if (rows is null)
                {
                    continue;
                }

                for (var rowIndex = 0; rowIndex < rows.Count; rowIndex++)
                {
                    await MySqlGraphAdjacencyStore.PutTargetOriginalAsync(
                        protection,
                        source,
                        root,
                        rows[rowIndex],
                        cancellationToken);
                }
            }

            var generation = FixtureTarget(protection);
            await frame.CompleteAsync(cancellationToken);

            // WHY: Close the completed producer frame before independent native corruption/setup SQL and subsequent
            // validation.
            // ReSharper disable once DisposeOnUsingVariable
            await frame.DisposeAsync();
            var generationTable = Table(host, binding.Descriptor, GraphAdjacencyTableRole.Generation);
            var header = Table(host, binding.Descriptor, GraphAdjacencyTableRole.Scope);

            // WHY: Coverage participates in the active FK. The independent known-population fixture
            // changes native key state directly, without mutating EF-tracked keys or claiming D's audit.
            await using var command = host
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
            command.CommandText = $$"""
                UPDATE {{generationTable}} SET `CoverageValidated` = 1
                WHERE `S0` = 2 AND `S1` = 11 AND `S2` = @graph AND `Generation` = @generation
                """;

            var value = command.CreateParameter();
            value.ParameterName = "generation";
            value.Value = generation;
            command.Parameters.Add(value);
            var graphValue = command.CreateParameter();
            graphValue.ParameterName = "graph";
            graphValue.Value = graph.Graph;
            command.Parameters.Add(graphValue);
            await command.ExecuteNonQueryAsync(cancellationToken);
            command.CommandText = $$"""
                UPDATE {{header}}
                SET `ActiveGeneration` = @generation, `ActiveShape` = `TargetShape`, `ActiveProof` = 1,
                `TargetGeneration` = NULL, `TargetShape` = NULL WHERE `S0` = 2 AND `S1` = 11 AND `S2` = @graph
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }
    }

    private static async Task InsertOriginalAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = """
        INSERT INTO `StoreOriginalB` (`Graph`,`Tenant`,`Physical`,`Name`,`From`,`To`,`Enabled`,
        `FromStorageId`,`ToStorageId`,`KindNumber`)
        VALUES (7,11,@physical,@name,'RESUME','second',1,@first,@second,20)
        """;

        foreach (var (name, value) in new[]
            {
                ("physical", s_original.ToString()),
                ("name", s_originalName),
                ("first", s_first.ToString()),
                ("second", s_second.ToString()),
            })
        {
            var parameter = command.CreateParameter();
            parameter.ParameterName = name;
            parameter.Value = value;
            command.Parameters.Add(parameter);
        }

        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static async Task ExecuteAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private async Task<NativeDatabase> CreateAsync(
        string target,
        string layout,
        bool named,
        bool self,
        CancellationToken cancellationToken,
        bool originalPresent = true,
        string mode = "direct",
        bool directed = false
    )
    {
        var database = await _servers.CreateDatabaseAsync(
            target,
            model =>
            {
                if (mode is "fixed")
                {
                    ConfigureFixed(model);
                }
                else
                {
                    Configure(model, layout, named, mode);
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        try
        {
            await using var seed = database.CreateContext();

            foreach (var graph in new[] { 7L, 8L })
            {
                if (mode is not "fixed")
                {
                    await NativeDatabase.InsertMappedFixtureRowAsync(
                        seed,
                        new InstanceRow
                        {
                            Graph = graph,
                            Tenant = 11,
                        },
                        cancellationToken);
                }

                await NativeDatabase.InsertMappedFixtureRowAsync(
                    seed,
                    new NodeRow
                    {
                        Graph = graph,
                        Tenant = 11,
                        Physical = s_first,
                        Name = FirstName,
                        Enabled = true,
                    },
                    cancellationToken);

                await NativeDatabase.InsertMappedFixtureRowAsync(
                    seed,
                    new NodeRow
                    {
                        Graph = graph,
                        Tenant = 11,
                        Physical = s_second,
                        Name = SecondName,
                        Enabled = true,
                    },
                    cancellationToken);

                await NativeDatabase.InsertMappedFixtureRowAsync(
                    seed,
                    new NodeRow
                    {
                        Graph = graph,
                        Tenant = 11,
                        Physical = s_isolate,
                        Name = "isolate",
                        Enabled = true,
                    },
                    cancellationToken);

                if (originalPresent)
                {
                    await NativeDatabase.InsertMappedFixtureRowAsync(
                        seed,
                        new OriginalB
                        {
                            Graph = graph,
                            Tenant = 11,
                            Physical = s_original,
                            Name = s_originalName,
                            From = mode is "joined"
                                ? "unused-from"
                                : "RESUME",
                            To = true switch
                            {
                                _ when mode is "joined" => "unused-to",
                                _ when self => FirstName,
                                _ => SecondName,
                            },
                            FromStorageId = s_first,
                            ToStorageId = self
                                ? s_first
                                : s_second,
                            KindText = directed
                                ? "d "
                                : "u ",
                            KindNumber = directed
                                ? 10
                                : 20,
                            Enabled = true,
                        },
                        cancellationToken);
                }
            }

            return database;
        }
        catch (Exception primary)
        {
            var failure = await GraphReadCleanup.CaptureAsync(database, primary);
            GraphReadCleanup.Throw(failure);

            throw;
        }
    }

    private static async ValueTask SeedTargetNodesAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        if (protection.Descriptor.Adjacency!.Tables.All(table => !(table.Role is GraphAdjacencyTableRole.CompactNode)))
        {
            return;
        }

        var source = protection.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.HostNode);
        using var root = MySqlGraphWriterSourceQuery.BindScope(
            protection.Frame,
            source,
            protection.GraphKey,
            MySqlGraphWriterLock.Share);

        using var rows = await root.ReadAsync(protection.Frame.Execution, 8, cancellationToken);
        var batch = FixtureBatch(rows);
        var generation = FixtureTarget(protection);

        for (var index = 0; index < batch.Count; index++)
        {
            await MySqlGraphCompactReferences.ResolveNodeAsync(
                protection,
                generation,
                source,
                root,
                batch[index],
                cancellationToken);
        }
    }

    /// <summary>Completes declared node aliases/families for this targeted known-population fixture only.</summary>
    private static async Task SeedTargetNodeFamiliesAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        if (protection.Descriptor.Adjacency!.Tables.All(table => !(table.Role is GraphAdjacencyTableRole.CompactNode)))
        {
            return;
        }

        // WHY: Seed each declared node family in descriptor order for the target proof.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = protection.Descriptor.Sources[sourceIndex];

            if (source.Kind is not GraphSourceKind.Node)
            {
                continue;
            }

            using var root = MySqlGraphWriterSourceQuery.BindScope(
                protection.Frame,
                source,
                protection.GraphKey,
                MySqlGraphWriterLock.Share);

            using var rows = await root.ReadAsync(protection.Frame.Execution, 8, cancellationToken);
            var batch = FixtureBatch(rows);
            var generation = FixtureTarget(protection);

            for (var rowIndex = 0; rowIndex < batch.Count; rowIndex++)
            {
                await MySqlGraphCompactReferences.ResolveNodeAsync(
                    protection,
                    generation,
                    source,
                    root,
                    batch[rowIndex],
                    cancellationToken);
            }
        }
    }

    private static GraphBinding CreateBinding(
        NativeContext host,
        bool named,
        ScopeKey? scope = null
    ) => named
        ? host
            .Graph<NamedStoreGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding
        : host
            .Graph<SimpleStoreGraph>()
            .InGraph(scope ?? s_scope)
            .Mutations()
            .Binding
            .HostBinding;

    private static async Task OpenAsync(
        NativeContext host,
        CancellationToken cancellationToken
    )
    {
        await host.Database.OpenConnectionAsync(cancellationToken);
        await MySqlTestSessionFacts.ApplySnapshotProfileAsync(host, false, cancellationToken);
    }

    private static string Table(
        NativeContext host,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role
    )
    {
        var table = descriptor.Adjacency!.Tables.Single(table => table.Role == role);

        return host
            .GetService<ISqlGenerationHelper>()
            .DelimitIdentifier(table.TableName, table.Schema);
    }

    private static Task<long> CountAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        GraphAdjacencyTableRole role,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        host,
        $$"""SELECT COUNT(*) FROM {{Table(host, descriptor, role)}}""",
        cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext host,
        string sql,
        CancellationToken cancellationToken
    )
    {
        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;

        return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
    }

    private static async Task<List<ArcRow>> ReadArcsAsync(
        NativeContext host,
        GraphModelDescriptor descriptor,
        CancellationToken cancellationToken
    )
    {
        var adjacency = descriptor.Adjacency!;
        var arc = Table(
            host,
            descriptor,
            descriptor.IsMultigraph
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        var compact = adjacency.Tables.Any(table => table.Role is GraphAdjacencyTableRole.CompactNode);
        var sql = compact
            ? $$"""
            SELECT a.`Orientation`, f.`N1`, t.`N1`, a.`Kind` FROM {{arc}} a
            JOIN {{
                Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
            }} f ON f.`Node` = a.`FromNode` JOIN {{
                Table(host, descriptor, GraphAdjacencyTableRole.CompactNode)
            }} t ON t.`Node` = a.`ToNode`
            ORDER BY a.`Orientation`
            """
            : $$"""SELECT `Orientation`, `F1`, `T1`, `Kind` FROM {{arc}} ORDER BY `Orientation`""";

        await using var command = host
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = host.Database.CurrentTransaction?.GetDbTransaction();
        command.CommandText = sql;
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<ArcRow> rows = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            rows.Add(new ArcRow(reader.GetByte(0), reader.GetString(1), reader.GetString(2), reader.GetByte(3)));
        }

        return rows;
    }

    private static void Configure(
        ModelBuilder model,
        string layout,
        bool named,
        string mode = "direct"
    )
    {
        model
            .Entity<InstanceRow>()
            .ToTable("StoreInstances")
            .UseStorageEngine("InnoDB")
            .HasKey(row => new
            {
                row.Graph,
                row.Tenant,
            });

        var node = model
            .Entity<NodeRow>()
            .ToTable("StoreNodes")
            .UseStorageEngine("InnoDB");

        node.HasKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Physical,
        });

        node
            .Property(row => row.Physical)
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        node
            .Property(row => row.Name)
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        node.HasAlternateKey(row => new
        {
            row.Graph,
            row.Tenant,
            row.Name,
        });

        OriginalMapping<OriginalA>(model, "StoreOriginalA", mode is "joined");
        OriginalMapping<OriginalB>(model, "StoreOriginalB", mode is "joined");
        var scope = GraphKey.Components(
            (ScopeKey value) => new
            {
                value.Domain,
                value.Tenant,
                value.Graph,
            },
            parts => new ScopeKey(parts.Domain, parts.Tenant, parts.Graph));

        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        var original = GraphKey.Components(
            (OriginalKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new OriginalKey(parts.Kind, parts.Name));

        if (named)
        {
            model.HasGraph<NamedStoreGraph>(Definition);
        }
        else
        {
            model.HasGraph<SimpleStoreGraph>(Definition);
        }

        void Definition<TGraph>(
            GraphModelBuilder<TGraph> graph
        )
            where TGraph : GraphAccess
        {
            if (mode is "text-kind" or "number-kind")
            {
                graph
                    .IsMixed()
                    .AllowSelfEdges();
            }
            else
            {
                graph
                    .IsUndirected()
                    .AllowSelfEdges();
            }

            if (named)
            {
                graph.IsMultigraph();
            }

            graph.Instances<InstanceRow>(source => source.HasGraphKey(
                scope,
                row => new
                {
                    Domain = (byte)2,
                    row.Tenant,
                    row.Graph,
                }));

            graph.HostNodes<NodeRow>(source => source
                .HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    })
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled));

            if (mode is "families")
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)4,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }
            else if (mode is "aliases")
            {
                graph.Nodes<NodeRow>(source => source
                    .HasGraphKey(
                        scope,
                        row => new
                        {
                            Domain = (byte)2,
                            row.Tenant,
                            row.Graph,
                        })
                    .HasNodeKey(
                        key,
                        row => new
                        {
                            Kind = (byte)3,
                            row.Name,
                        })
                    .WhereSource(row => row.Enabled));
            }

            graph.Edges<OriginalA>(source =>
            {
                source.HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    });

                if (mode is "joined")
                {
                    source
                        .HasSourceReference<NodeRow>(row => row.FromNode!)
                        .HasTargetReference<NodeRow>(row => row.ToNode!);
                }
                else
                {
                    source
                        .HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.From,
                            })
                        .HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.To,
                            });
                }

                if (mode is "text-kind")
                {
                    source.HasKind(row => row.KindText, "D", "U");
                }
                else if (mode is "number-kind")
                {
                    source.HasKind(row => row.KindNumber, 10, 20);
                }

                source.WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        original,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Edges<OriginalB>(source =>
            {
                source.HasGraphKey(
                    scope,
                    row => new
                    {
                        Domain = (byte)2,
                        row.Tenant,
                        row.Graph,
                    });

                if (mode is "joined")
                {
                    source
                        .HasSourceReference<NodeRow>(row => row.FromNode!)
                        .HasTargetReference<NodeRow>(row => row.ToNode!);
                }
                else
                {
                    source
                        .HasSource(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.From,
                            })
                        .HasTarget(
                            key,
                            row => new
                            {
                                Kind = (byte)3,
                                Name = row.To,
                            });
                }

                if (mode is "text-kind")
                {
                    source.HasKind(row => row.KindText, "D", "U");
                }
                else if (mode is "number-kind")
                {
                    source.HasKind(row => row.KindNumber, 10, 20);
                }

                source.WhereSource(row => row.Enabled);

                if (named)
                {
                    source.HasEdgeKey(
                        original,
                        row => new
                        {
                            Kind = (byte)5,
                            row.Name,
                        });
                }
            });

            graph.Adjacency(storage =>
            {
                storage.ToTables("StoreAdj_");

                if (layout is "nodes" or "both")
                {
                    storage.CompactNodeReferences();
                }

                if (layout is "originals" or "both")
                {
                    storage.CompactOriginalReferences();
                }
            });
        }
    }

    private static void ConfigureFixed(
        ModelBuilder model
    )
    {
        Configure(model, "both", named: false);
        var key = GraphKey.Components(
            (NodeKey value) => new
            {
                value.Kind,
                value.Name,
            },
            parts => new NodeKey(parts.Kind, parts.Name));

        model.HasGraph<FixedStoreGraph>(graph =>
        {
            graph
                .IsUndirected()
                .AllowSelfEdges()
                .FixedInstance(7L);

            graph.HostNodes<NodeRow>(source => source
                .HasNodeKey(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        row.Name,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Edges<OriginalB>(source => source
                .HasSource(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.From,
                    })
                .HasTarget(
                    key,
                    row => new
                    {
                        Kind = (byte)3,
                        Name = row.To,
                    })
                .WhereSource(row => row.Enabled && row.Graph == 7 && row.Tenant == 11));

            graph.Adjacency(storage => storage
                .ToTables("StoreFixed_")
                .CompactNodeReferences()
                .CompactOriginalReferences());
        });
    }

    private static void OriginalMapping<TEntity>(
        ModelBuilder model,
        string name,
        bool joined
    )
        where TEntity : class
    {
        var entity = model
            .Entity<TEntity>()
            .ToTable(name)
            .UseStorageEngine("InnoDB");

        entity.HasKey("Graph", "Tenant", "Physical");
        entity
            .Property<Guid>("Physical")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        entity
            .Property<string>("Name")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("From")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("To")
            .HasMaxLength(80)
            .UseCollation("utf8mb4_unicode_ci");

        entity
            .Property<string>("KindText")
            .HasMaxLength(3)
            .UseCollation("utf8mb4_unicode_ci")
            .HasDefaultValue("U");

        entity
            .Property<Guid>("FromStorageId")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        entity
            .Property<Guid>("ToStorageId")
            .HasConversion<string>()
            .HasColumnType("char(36)")
            .UseCollation("utf8mb4_bin")
            .ValueGeneratedNever();

        if (joined)
        {
            entity
                .HasOne<NodeRow>("FromNode")
                .WithMany()
                .HasForeignKey("Graph", "Tenant", "FromStorageId")
                .OnDelete(DeleteBehavior.Restrict);

            entity
                .HasOne<NodeRow>("ToNode")
                .WithMany()
                .HasForeignKey("Graph", "Tenant", "ToStorageId")
                .OnDelete(DeleteBehavior.Restrict);
        }
        else
        {
            entity.Ignore("FromNode");
            entity.Ignore("ToNode");
        }
    }

    /// <summary>Supplies a real FK-valid duplicate immediately before the second generation's native insert.</summary>
    private sealed class ArcConflict : DbCommandInterceptor
    {
        private int _inserts;
        internal string InsertPrefix { get; set; } = "unarmed";
        internal bool Armed { get; set; }
        internal bool Injected { get; private set; }
        internal MySqlException? Duplicate { get; private set; }

        /// <inheritdoc />
        public override async ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (!Armed
                || Injected
                || !command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal)
                || ++_inserts != 3)
            {
                return result;
            }

            // WHY: Two real G1 orientations precede this G2 insert. Executing the same prepared
            // native insert once supplies real FK-valid rows; the product then receives real 1062.
            Injected = true;
            await using var duplicate = command.Connection?.CreateCommand()
                ?? throw new InvalidOperationException("The intercepted native command lost its connection.");

            duplicate.Transaction = command.Transaction;
            duplicate.CommandText = command.CommandText;

            // WHY: Clone native parameters in their original binding order.
            for (var parameterIndex = 0; parameterIndex < command.Parameters.Count; parameterIndex++)
            {
                var original = command.Parameters[parameterIndex];
                var copy = duplicate.CreateParameter();
                copy.ParameterName = original.ParameterName;
                copy.DbType = original.DbType;
                copy.Direction = original.Direction;
                copy.Precision = original.Precision;
                copy.Scale = original.Scale;
                copy.Size = original.Size;
                copy.Value = original.Value;
                duplicate.Parameters.Add(copy);
            }

            await duplicate.ExecuteNonQueryAsync(cancellationToken);

            return result;
        }

        /// <inheritdoc />
        public override Task CommandFailedAsync(
            DbCommand command,
            CommandErrorEventData eventData,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && command.CommandText.StartsWith(InsertPrefix, StringComparison.Ordinal)
                && eventData.Exception is MySqlException { Number: 1062 } duplicate)
            {
                Duplicate = duplicate;
            }

            return Task.CompletedTask;
        }
    }

    /// <summary>Faults one real selected reader after native execution while retaining its native disposal.</summary>
    private sealed class RemovalReaderFault : DbCommandInterceptor
    {
        private readonly Exception _cleanupFailure;
        private readonly Exception _readFailure;

        public RemovalReaderFault(
            Exception readFailure,
            Exception cleanupFailure
        )
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal string Prefix { get; set; } = "unarmed";
        internal bool Armed { get; set; }
        internal RemovalFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(Prefix, StringComparison.Ordinal))
            {
                Reader = new RemovalFaultReader(result, _readFailure, _cleanupFailure);

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Cancels the actual catalog operation only after its genuine native dispatch.</summary>
    private sealed class CatalogCancellationFault
        : DbCommandInterceptor
    {
        private readonly Exception _cleanup;
        private readonly CancellationTokenSource _operation;

        public CatalogCancellationFault(
            CancellationTokenSource operation,
            Exception cleanup
        )
        {
            _operation = operation;
            _cleanup = cleanup;
        }

        internal bool Armed { get; set; }
        internal RemovalFaultReader? Reader { get; private set; }

        /// <inheritdoc />
        public override ValueTask<DbDataReader> ReaderExecutedAsync(
            DbCommand command,
            CommandExecutedEventData eventData,
            DbDataReader result,
            CancellationToken cancellationToken = default
        )
        {
            if (Armed
                && Reader is null
                && command.CommandText.StartsWith(
                    "SELECT INDEX_NAME,SEQ_IN_INDEX,COLUMN_NAME,SUB_PART,NON_UNIQUE,INDEX_TYPE,COLLATION,",
                    StringComparison.Ordinal)
                && command.CommandText.Contains(" FROM information_schema.STATISTICS ", StringComparison.Ordinal))
            {
                Reader = new RemovalFaultReader(result, null, _cleanup);
                _operation.Cancel();

                return ValueTask.FromResult<DbDataReader>(Reader);
            }

            return ValueTask.FromResult(result);
        }
    }

    /// <summary>Releases a real native reader before exposing an independent cleanup failure.</summary>
    private sealed class RemovalFaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception? _cleanupFailure;
        private readonly Exception? _readFailure;

        public RemovalFaultReader(
            DbDataReader inner,
            Exception? readFailure,
            Exception? cleanupFailure
        )
            : base(inner)
        {
            _readFailure = readFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal bool InnerDisposed { get; private set; }

        /// <inheritdoc />
        public override int Depth => Inner.Depth;

        /// <inheritdoc />
        public override int FieldCount => Inner.FieldCount;

        /// <inheritdoc />
        public override bool HasRows => Inner.HasRows;

        /// <inheritdoc />
        public override bool IsClosed => Inner.IsClosed;

        /// <inheritdoc />
        public override int RecordsAffected => Inner.RecordsAffected;

        /// <inheritdoc />
        public override object this[
            int ordinal
        ] => Inner[ordinal];

        /// <inheritdoc />
        public override object this[
            string name
        ] => Inner[name];

        /// <inheritdoc />
        public override bool GetBoolean(
            int ordinal
        ) => Inner.GetBoolean(ordinal);

        /// <inheritdoc />
        public override byte GetByte(
            int ordinal
        ) => Inner.GetByte(ordinal);

        /// <inheritdoc />
        public override long GetBytes(
            int ordinal,
            long offset,
            byte[]? buffer,
            int start,
            int length
        ) => Inner.GetBytes(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override char GetChar(
            int ordinal
        ) => Inner.GetChar(ordinal);

        /// <inheritdoc />
        public override long GetChars(
            int ordinal,
            long offset,
            char[]? buffer,
            int start,
            int length
        ) => Inner.GetChars(ordinal, offset, buffer, start, length);

        /// <inheritdoc />
        public override string GetDataTypeName(
            int ordinal
        ) => Inner.GetDataTypeName(ordinal);

        /// <inheritdoc />
        public override DateTime GetDateTime(
            int ordinal
        ) => Inner.GetDateTime(ordinal);

        /// <inheritdoc />
        public override decimal GetDecimal(
            int ordinal
        ) => Inner.GetDecimal(ordinal);

        /// <inheritdoc />
        public override double GetDouble(
            int ordinal
        ) => Inner.GetDouble(ordinal);

        /// <inheritdoc />
        public override IEnumerator GetEnumerator() => ((IEnumerable)Inner).GetEnumerator();

        /// <inheritdoc />
        public override Type GetFieldType(
            int ordinal
        ) => Inner.GetFieldType(ordinal);

        /// <inheritdoc />
        public override float GetFloat(
            int ordinal
        ) => Inner.GetFloat(ordinal);

        /// <inheritdoc />
        public override Guid GetGuid(
            int ordinal
        ) => Inner.GetGuid(ordinal);

        /// <inheritdoc />
        public override short GetInt16(
            int ordinal
        ) => Inner.GetInt16(ordinal);

        /// <inheritdoc />
        public override int GetInt32(
            int ordinal
        ) => Inner.GetInt32(ordinal);

        /// <inheritdoc />
        public override long GetInt64(
            int ordinal
        ) => Inner.GetInt64(ordinal);

        /// <inheritdoc />
        public override string GetName(
            int ordinal
        ) => Inner.GetName(ordinal);

        /// <inheritdoc />
        public override int GetOrdinal(
            string name
        ) => Inner.GetOrdinal(name);

        /// <inheritdoc />
        public override string GetString(
            int ordinal
        ) => Inner.GetString(ordinal);

        /// <inheritdoc />
        public override object GetValue(
            int ordinal
        ) => Inner.GetValue(ordinal);

        /// <inheritdoc />
        public override int GetValues(
            object[] values
        ) => Inner.GetValues(values);

        /// <inheritdoc />
        public override bool IsDBNull(
            int ordinal
        ) => Inner.IsDBNull(ordinal);

        /// <inheritdoc />
        public override bool NextResult() => Inner.NextResult();

        /// <inheritdoc />
        public override Task<bool> NextResultAsync(
            CancellationToken cancellationToken
        ) => Inner.NextResultAsync(cancellationToken);

        /// <inheritdoc />
        public override DataTable? GetSchemaTable() => Inner.GetSchemaTable();

        /// <inheritdoc />
        protected override void CloseReader() => Inner.Close();

        /// <inheritdoc />
        protected override Task CloseReaderAsync() => Inner.CloseAsync();

        /// <inheritdoc />
        public override bool Read() => _readFailure is null
            ? Inner.Read()
            : throw _readFailure;

        /// <inheritdoc />
        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        ) => _readFailure is null
            ? Inner.ReadAsync(cancellationToken)
            : Task.FromException<bool>(_readFailure);

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            // WHY: The cleanup failure must be real to the consumer without leaking the actual
            // server reader. Subsequent native commands independently verify it has been released.
            await Inner.DisposeAsync();
            InnerDisposed = true;

            if (_cleanupFailure is not null)
            {
                throw _cleanupFailure;
            }
        }

        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                Inner.Dispose();
                InnerDisposed = true;

                if (_cleanupFailure is not null)
                {
                    throw _cleanupFailure;
                }
            }
        }
    }

    private sealed record PlannedOperation(
        GraphBinding Binding,
        Func<MySqlGraphMutationScope, CancellationToken, ValueTask<MySqlGraphWriteProtection>> Protect
    );

    private sealed record ArcRow(
        byte Orientation,
        string From,
        string To,
        byte Kind
    );

    /// <summary>Uses literal scope plus mapped values in a different order from the physical PK.</summary>
    public readonly record struct ScopeKey(
        byte Domain,
        long Tenant,
        long Graph
    );

    /// <summary>Uses an actual literal node family and a natively collated textual component.</summary>
    public readonly record struct NodeKey(
        byte Kind,
        string Name
    );

    /// <summary>Identifies separate named relationships independently of their physical source.</summary>
    public readonly record struct OriginalKey(
        byte Kind,
        string Name
    );

    /// <summary>Declares the simple derived-store fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SimpleStoreGraph : GraphAccess<ScopeKey, NodeKey>;

    /// <summary>Declares the named derived-store fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NamedStoreGraph : GraphAccess<ScopeKey, NodeKey, OriginalKey>;

    /// <summary>Declares a fixed graph with an unmapped physical scope slot.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class FixedStoreGraph : GraphAccess<long, NodeKey>;

    /// <summary>Owns a real graph instance in the fixture.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class InstanceRow
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; set; }
    }

    /// <summary>Owns a physical principal with independent identity and participation.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class NodeRow : INativeHostEntity
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; set; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; set; }

        /// <summary>Gets or sets the converted physical locator.</summary>
        public Guid Physical { get; set; }

        /// <summary>Gets or sets its textual graph key.</summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets current participation.</summary>
        public bool Enabled { get; set; }
    }

    /// <summary>Owns the first independent physical relationship source.</summary>
    public sealed class OriginalA : INativeHostEntity
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets its converted physical locator.</summary>
        public Guid Physical { get; set; }

        /// <summary>Gets or sets its logical relationship key.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored source coordinate.</summary>
        public string From { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored target coordinate.</summary>
        public string To { get; init; } = string.Empty;

        /// <summary>Gets or sets a natively collated structural-kind code.</summary>

        // WHY: EF Core materializes this mapped property through its setter.
        // ReSharper disable once AutoPropertyCanBeMadeGetOnly.Global
        public string KindText { get; set; } = "U";

        /// <summary>Gets or sets a custom numeric structural-kind code.</summary>
        public int KindNumber { get; set; }

        /// <summary>Gets or sets the stored source principal's converted physical FK.</summary>
        public Guid FromStorageId { get; set; }

        /// <summary>Gets or sets the stored target principal's converted physical FK.</summary>
        public Guid ToStorageId { get; set; }

        /// <summary>Gets or sets the actual joined source principal.</summary>
        public NodeRow? FromNode { get; set; }

        /// <summary>Gets or sets the actual joined target principal.</summary>
        public NodeRow? ToNode { get; set; }

        /// <summary>Gets or sets current participation.</summary>
        public bool Enabled { get; init; }
    }

    /// <summary>Owns the second independent physical relationship source.</summary>
    public sealed class OriginalB : INativeHostEntity
    {
        /// <summary>Gets or sets its mapped graph scope.</summary>
        public long Graph { get; init; }

        /// <summary>Gets or sets its tenant scope.</summary>
        public long Tenant { get; init; }

        /// <summary>Gets or sets its converted physical locator.</summary>
        public Guid Physical { get; set; }

        /// <summary>Gets or sets its logical relationship key.</summary>
        public string Name { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored source coordinate.</summary>
        public string From { get; init; } = string.Empty;

        /// <summary>Gets or sets the actual stored target coordinate.</summary>
        public string To { get; init; } = string.Empty;

        /// <summary>Gets or sets a natively collated structural-kind code.</summary>
        public string KindText { get; init; } = "U";

        /// <summary>Gets or sets a custom numeric structural-kind code.</summary>
        public int KindNumber { get; init; }

        /// <summary>Gets or sets the stored source principal's converted physical FK.</summary>
        public Guid FromStorageId { get; set; }

        /// <summary>Gets or sets the stored target principal's converted physical FK.</summary>
        public Guid ToStorageId { get; set; }

        /// <summary>Gets or sets the actual joined source principal.</summary>
        public NodeRow? FromNode { get; set; }

        /// <summary>Gets or sets the actual joined target principal.</summary>
        public NodeRow? ToNode { get; set; }

        /// <summary>Gets or sets current participation.</summary>
        public bool Enabled { get; init; }
    }
}
