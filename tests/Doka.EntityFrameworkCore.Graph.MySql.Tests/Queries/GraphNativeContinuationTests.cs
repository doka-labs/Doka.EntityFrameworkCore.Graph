using MySqlGuidFormat = MySqlConnector.MySqlGuidFormat;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks physical native continuation independently of logical node or edge ordering.</summary>
public sealed class GraphNativeContinuationTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Uses only assembly-owned databases and records diagnostic plans without timing gates.</summary>
    public GraphNativeContinuationTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Gets complete/partial pages, native GUID representations and the explicit codec fallback.</summary>
    public static TheoryData<string, string, int> Profiles
    {
        get
        {
            var cases = new TheoryData<string, string, int>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, "composite", 384);
                cases.Add(target.Alias, "composite", 385);
                cases.Add(target.Alias, "text", 385);
                cases.Add(target.Alias, "binary-guid", 260);
                cases.Add(target.Alias, "text-guid", 260);
                cases.Add(target.Alias, "native-guid", 260);
                cases.Add(target.Alias, "converted", 260);
            }

            return cases;
        }
    }

    /// <summary>Gets independently counted sufficient and insufficient continuation budgets.</summary>
    public static TheoryData<string, bool> TightCaps
    {
        get
        {
            var cases = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Selected returns an indexable list; the index loop follows the loop rule for indexable
            // collections that are not arrays.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                cases.Add(targets[index].Alias, false);
                cases.Add(targets[index].Alias, true);
            }

            return cases;
        }
    }

    /// <summary>Checks each physical original once, including filtered early addresses and exact-budget EOF.</summary>
    [Theory]
    [MemberData(nameof(Profiles))]
    public async Task OpenEdgesAsync_NativePhysicalPages_FollowDatabaseOrderWithoutLosingFilteredOrConvertedOriginals(
        string target,
        string profile,
        int count
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        if (profile == "native-guid"
            && !native.IsMariaDb)
        {
            GraphNativeUuidFixture.AssertUnsupported(native, model => Configure(model, profile, true));

            return;
        }

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, profile, native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, profile, count, false, cancellationToken);
        await using var context = CreateContext(database, profile);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var expected = await StoredOrderAsync(context, profile, cancellationToken);
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = count,
                MaxRetainedSearchStates = 10000,
            },
            cancellationToken);

        var request = Request(context);
        await using var source = new MySqlGraphReadSource<long, long, long>(request);
        await source.InspectNodeAsync(1, execution, cancellationToken);
        List<long> values = [];
        List<int> sizes = [];
        var eof = false;
        using var observation = database.Probe.Observe();
        execution.Retain(1);

        // Act
        await using (var cursor = await source.OpenEdgesAsync(
            1,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken))
        {
            for (var page = 0; page < 10; page++)
            {
                using var batch = await cursor.ReadAsync(cancellationToken);

                if (batch is null)
                {
                    eof = true;

                    break;
                }

                sizes.Add(batch.Count);

                for (var index = 0; index < batch.Count; index++)
                {
                    values.Add(batch[index].EdgeKey);
                }
            }
        }

        execution.Release(1);
        var commands = database.Probe.Commands;
        var seekCommand = commands.FirstOrDefault(command => command.Parameters.Any(parameter =>
            parameter.Name.TrimStart('@') == "seek_l0"));

        var plan = seekCommand is null
            ? null
            : await ExplainAsync(context, seekCommand, cancellationToken);

        // WHY: Release continuation cursor/source/workset ownership before checking bounded retained-state and
        // closed-reader results.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        Assert.True(eof);
        Assert.Equal(expected, values);
        Assert.Equal(
            Enumerable
                .Range(1, count)
                .Select(value => (long)value),
            values.Order());

        Assert.Equal(
            count,
            values
                .Distinct()
                .Count());

        Assert.Equal(count, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.All(sizes, size => Assert.InRange(size, 1, 128));
        Assert.True(sizes.Count >= 3);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);

        if (profile == "native-guid")
        {
            // WHY: UUIDv1's native storage order differs from the CLR's low-field-first GUID comparison.
            Assert.NotEqual(
                Enumerable
                    .Range(1, count)
                    .Select(value => (long)value)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                expected);
        }

        if (profile == "converted")
        {
            Assert.Null(seekCommand);
            Assert.Contains(commands, command => command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));
        }
        else
        {
            Assert.NotNull(seekCommand);
            Assert.DoesNotContain(
                commands,
                command => command.Sql.Contains(
                    "OFFSET",
                    StringComparison.OrdinalIgnoreCase));

            Assert.NotNull(plan);
            Assert.True(MySqlExplainFacts.HasNativeSelectPlan(plan));
            _output.WriteLine(profile + " direct native plan: " + JsonSerializer.Serialize(plan));
        }
    }

    /// <summary>Checks that a later Current anchor may resume at a physically smaller composite locator.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task OpenEdges_FrontierContinuationOrdersSequenceBeforeLocatorAnd_ReleasesLastPosition(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "frontier", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedAsync(database, "frontier", 385, true, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 400,
                MaxRetainedSearchStates = 10000,
            },
            cancellationToken);

        var request = Request(context);
        await using var source = new MySqlGraphReadSource<long, long, long>(request);
        await source.InspectNodeAsync(1, execution, cancellationToken);
        var session = source.GetInitializedSession(execution, cancellationToken);
        await using var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        await workset.SeedAsync(9, cancellationToken);

        long[] initialNodes;

        using (var initial = await workset.ReadCurrentAsync(2, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            initialNodes = initial!.Nodes.ToArray();
        }

        using var initialEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        await workset.AddNextBatchAsync(new long[] { 1, 2 }, cancellationToken);
        await workset.AdvanceAsync(cancellationToken);
        using var portion = await workset.ReadCurrentAsync(2, cancellationToken);
        List<long> actual = [];
        var eof = false;
        using var observation = database.Probe.Observe();
        execution.Retain(1);

        // Act
        await using (var cursor = MySqlGraphWorksetQuery.OpenEdges(
            request,
            source,
            session,
            workset,
            portion!,
            GraphTraversalDirection.Forward))
        {
            for (var page = 0; page < 10; page++)
            {
                using var batch = await cursor.ReadAsync(cancellationToken);

                if (batch is null)
                {
                    eof = true;

                    break;
                }

                for (var index = 0; index < batch.Count; index++)
                {
                    actual.Add(batch[index].EdgeKey);
                }
            }
        }

        execution.Release(1);
        var commands = database.Probe.Commands;

        // WHY: MySQL must reuse its already bound Current row to avoid reopening a temporary table.
        // Its real EF-translated sequence seek therefore has generated parameter names.
        var continued = commands.First(command => native.IsMariaDb
            ? command.Parameters.Any(parameter => parameter.Name.TrimStart('@') == "seek_sequence")
            : command.Sql.Contains("`SeekEdges`", StringComparison.Ordinal)
            && command.Sql.Contains("`Sequence` > @", StringComparison.Ordinal));

        var plan = await ExplainAsync(context, continued, cancellationToken);

        // WHY: Release continuation cursor/source/workset ownership before checking bounded retained-state and
        // closed-reader results.
        // ReSharper disable once DisposeOnUsingVariable
        portion!.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        Assert.Equal(new long[] { 9 }, initialNodes);
        Assert.Null(initialEnd);
        Assert.True(eof);
        Assert.Equal(
            Enumerable
                .Range(1, 400)
                .Select(value => (long)value),
            actual);

        Assert.Equal(
            400,
            actual
                .Distinct()
                .Count());

        Assert.Equal(400, execution.ExaminedTransitions);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.DoesNotContain(commands, command => command.Sql.Contains("OFFSET", StringComparison.OrdinalIgnoreCase));
        Assert.True(MySqlExplainFacts.HasNativeSelectPlan(plan));
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
        _output.WriteLine("frontier native plan: " + JsonSerializer.Serialize(plan));
    }

    /// <summary>Checks the real old/new position overlap with only one native original per page.</summary>
    [Theory]
    [MemberData(nameof(TightCaps))]
    public async Task
        ReadTightCursorAsync_DirectTightCap_AccountsForOneHeldPositionAndDeniesUnreservedNextMaterialization(
            string target,
            bool sufficient
        )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "frontier", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedTightGraphAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: A cursor owns one record. Candidate, admission and returned batches each own
        // one row plus one administrator. Replacement temporarily owns old and new positions: 1 + 6 + 2 = 9.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 3,
                MaxRetainedSearchStates = sufficient
                    ? 9
                    : 8,
            },
            cancellationToken);

        await using var source = new MySqlGraphReadSource<long, long, long>(Request(context));
        await source.InspectNodeAsync(1, execution, cancellationToken);
        var beforeCursor = execution.RetainedRecords;
        execution.Retain(1);
        await using var cursor = await source.OpenEdgesAsync(
            1,
            GraphTraversalDirection.Forward,
            execution,
            cancellationToken);

        using var observation = database.Probe.Observe();

        // Act
        var actual = await ReadTightCursorAsync(cursor, execution, database.Probe, cancellationToken);
        execution.Release(1);

        // WHY: Release continuation cursor/source/workset ownership before checking bounded retained-state and
        // closed-reader results.
        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        AssertTightCompletion(actual, sufficient);
        Assert.Equal(0, beforeCursor);
        Assert.Equal(
            sufficient
                ? [1, 2, 3]
                : [1],
            actual.Values);

        Assert.Equal(
            sufficient
                ? 3
                : 1,
            execution.ExaminedTransitions);

        Assert.Equal(
            Enumerable.Repeat(
                2L,
                sufficient
                    ? 3
                    : 1),
            actual.HeldAfterBatches);

        Assert.Equal(
            sufficient
                ? 1
                : 2,
            actual.BeforeCursorDispose);

        Assert.Equal(1, actual.AfterCursorDispose);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Counts workspace rows, the live Current portion and both positions independently.</summary>
    [Theory]
    [MemberData(nameof(TightCaps))]
    public async Task ReadTightCursorAsync_FrontierTightCap_AccountsForRealWorkspacePortionAndPosition(
        string target,
        bool sufficient
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "frontier", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedTightGraphAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        // WHY: Workspace owner + three Visited + two Current rows own six records. The live
        // two-node portion owns three; cursor one, pipeline six and old/new positions two: 6 + 3 + 1 + 6 + 2 = 18.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions
            {
                MaxExaminedTransitions = 5,
                MaxRetainedSearchStates = sufficient
                    ? 18
                    : 17,
            },
            cancellationToken);

        var request = Request(context);
        await using var source = new MySqlGraphReadSource<long, long, long>(request);
        await source.InspectNodeAsync(1, execution, cancellationToken);
        var session = source.GetInitializedSession(execution, cancellationToken);
        await using var workset = await MySqlGraphTemporaryWorkset<long>.CreateAsync(
            session,
            GraphInstanceKey.Of(7L),
            cancellationToken);

        await workset.SeedAsync(9, cancellationToken);
        long[] initialNodes;

        using (var initial = await workset.ReadCurrentAsync(2, cancellationToken))
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            initialNodes = initial!.Nodes.ToArray();
        }

        using var initialEnd = await workset.ReadCurrentAsync(2, cancellationToken);
        await workset.AddNextBatchAsync(new long[] { 1, 2 }, cancellationToken);
        await workset.AdvanceAsync(cancellationToken);
        using var portion = await workset.ReadCurrentAsync(2, cancellationToken);
        var beforeCursor = execution.RetainedRecords;
        execution.Retain(1);
        await using var cursor = MySqlGraphWorksetQuery.OpenEdges(
            request,
            source,
            session,
            workset,
            portion!,
            GraphTraversalDirection.Forward);

        using var observation = database.Probe.Observe();

        // Act
        var actual = await ReadTightCursorAsync(cursor, execution, database.Probe, cancellationToken);
        execution.Release(1);

        // WHY: Release continuation cursor/source/workset ownership before checking bounded retained-state and
        // closed-reader results.
        // ReSharper disable once DisposeOnUsingVariable
        portion!.Dispose();

        // ReSharper disable once DisposeOnUsingVariable
        await workset.DisposeAsync();

        // ReSharper disable once DisposeOnUsingVariable
        await source.DisposeAsync();

        // Assert
        AssertTightCompletion(actual, sufficient);
        Assert.Equal(new long[] { 9 }, initialNodes);
        Assert.Null(initialEnd);
        Assert.Equal(9, beforeCursor);
        Assert.Equal(
            sufficient
                ?
                [
                    1,
                    2,
                    3,
                    4,
                    5,
                ]
                : [1],
            actual.Values);

        Assert.Equal(
            sufficient
                ? 5
                : 1,
            execution.ExaminedTransitions);

        Assert.Equal(
            Enumerable.Repeat(
                11L,
                sufficient
                    ? 5
                    : 1),
            actual.HeldAfterBatches);

        Assert.Equal(
            sufficient
                ? 10
                : 11,
            actual.BeforeCursorDispose);

        Assert.Equal(10, actual.AfterCursorDispose);
        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    /// <summary>Checks that denied replacement leaves the real old position and native continuation intact.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task MoveAfter_PositionReplacement_ReservesTheNewCopyBeforeReleasingItsExistingNativeBound(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        var native = MariaDbTarget
            .Selected()
            .Single(selected => selected.Alias == target);

        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model => Configure(model, "frontier", native.IsMariaDb),
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await SeedTightGraphAsync(database, cancellationToken);
        await using var context = database.CreateContext();
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var binding = context
            .Graph<SeekGraph>()
            .InGraph(7)
            .Binding;

        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 1 },
            cancellationToken);

        await using var session = await MySqlGraphSession.OpenAsync(binding, execution, true, cancellationToken);
        var edge = binding.Descriptor.Sources.Single(source => source.Kind is GraphSourceKind.Edge);
        using var address = MySqlGraphAddressQuery.Bind(session, edge)
            ?? throw new InvalidOperationException("The literal native composite address must qualify for seek.");

        address.MoveAfter(0, new object?[] { 7L, "Z", 1L });
        using var observation = database.Probe.Observe();

        // Act
        // WHY: Record.Exception completes this position check before the address owner is disposed.
        // ReSharper disable once AccessToDisposedClosure
        var error = Record.Exception(() => address.MoveAfter(0, new object?[] { 7L, "Z", 2L }));
        var heldAfterDenial = execution.RetainedRecords;
        var ordinary = MySqlGraphSourceQuery.Root(context, edge, GraphInstanceKey.Of(7L));
        var bounded = address.Direct(ordinary);
        var typed = bounded.Provider.CreateQuery<SeekEdge>(bounded.Expression);
        var remaining = await typed
            .Where(row => row.From == 1)
            .OrderBy(row => row.Order)
            .Select(row => row.Order)
            .ToArrayAsync(cancellationToken);

        var commands = database.Probe.Commands;

        // WHY: Release the denied continuation address before checking the retained-state ledger returns to zero.
        // ReSharper disable once DisposeOnUsingVariable
        address.Dispose();

        // Assert
        Assert.Equal(
            GraphBudgetKind.RetainedSearchStates,
            Assert.IsType<GraphBudgetExceededException>(error)
                .Budget);

        Assert.Equal(1, heldAfterDenial);
        Assert.Equal(new long[] { 2, 3 }, remaining);
        Assert.Contains(
            commands,
            command => command.Parameters.Any(parameter =>
                parameter.Name.TrimStart('@') == "seek_l2" && Equals(parameter.Value, 1L)));

        Assert.Equal(0, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.HostConstructions);
        Assert.Equal(0, database.Probe.HostMaterializations);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static async Task<TightCursorObservation> ReadTightCursorAsync(
        IGraphEdgeCursor<long, long> cursor,
        GraphExecutionScope execution,
        NativeCommandProbe probe,
        CancellationToken cancellationToken
    )
    {
        List<long> values = [];
        List<long> held = [];
        var eof = false;
        var commandStart = probe.Commands.Count;
        var error = await Record.ExceptionAsync(async () =>
        {
            for (var page = 0; page < 8; page++)
            {
                commandStart = probe.Commands.Count;
                var batch = await cursor.ReadAsync(cancellationToken);

                if (batch is null)
                {
                    eof = true;

                    break;
                }

                using (batch)
                {
                    for (var index = 0; index < batch.Count; index++)
                    {
                        values.Add(batch[index].EdgeKey);
                    }
                }

                held.Add(execution.RetainedRecords!.Value);
            }
        });

        var lastCommands = probe
            .Commands
            .Skip(commandStart)
            .ToArray();

        var beforeDispose = execution.RetainedRecords!.Value;
        await cursor.DisposeAsync();

        return new TightCursorObservation(

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            values.ToArray(),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            held.ToArray(),
            eof,
            error,
            lastCommands,
            beforeDispose,
            execution.RetainedRecords!.Value);
    }

    private static void AssertTightCompletion(
        TightCursorObservation actual,
        bool sufficient
    )
    {
        Assert.Equal(sufficient, actual.Eof);

        if (sufficient)
        {
            Assert.Null(actual.Error);
        }
        else
        {
            Assert.Equal(
                GraphBudgetKind.RetainedSearchStates,
                Assert.IsType<GraphBudgetExceededException>(actual.Error)
                    .Budget);

            var proof = Assert.Single(actual.LastCommands);

            // WHY: The denied read may prove that another original exists, but cannot project another candidate row.
            Assert.Matches(@"\A\s*SELECT\s+EXISTS\s*\(", proof.Sql);
        }
    }

    private static async Task SeedTightGraphAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        context.Add(new SeekInstance { Id = 7 });

        foreach (var id in new long[]
            {
                1,
                2,
                3,
                4,
                9,
            })
        {
            context.Add(
                new SeekNode
                {
                    StorageId = id,
                    GraphId = 7,
                    Id = id,
                });
        }

        for (var id = 1; id <= 5; id++)
        {
            context.Add(
                Edge(
                    id,
                    7,
                    id <= 3
                        ? 1
                        : 2,
                    id <= 3
                        ? "Z"
                        : "A",
                    true,
                    true));
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static GraphStructuralRequest<long, long, long> Request(
        NativeContext context
    )
    {
        var scope = context
            .Graph<SeekGraph>()
            .InGraph(7);

        var binding = new GraphExecutionBinding<long>(scope.Binding, scope.Reference, null);

        return new GraphStructuralRequest<long, long, long>(
            binding,
            GraphStructuralOperation.ShortestPath,
            1,
            3,
            false,
            true,
            [],
            [],
            [],
            []);
    }

    private static void Configure(
        ModelBuilder model,
        string profile,
        bool nativeUuid
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        var instance = model.Entity<SeekInstance>();
        instance
            .ToTable("SeekGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        instance
            .Property(row => row.Id)
            .ValueGeneratedNever();

        var node = model.Entity<SeekNode>();
        node
            .ToTable("SeekNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        node
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        var edge = model.Entity<SeekEdge>();
        edge
            .ToTable("SeekEdges")
            .UseStorageEngine("InnoDB");

        // WHY: An unrelated locator must not require MariaDB's UUID type on ordinary MySQL profiles.
        // The explicit native-guid profile still maps uuid and must prove its real provider rejection there.
        edge
            .Property(row => row.GuidLocator)
            .HasColumnType(
                nativeUuid
                    ? "uuid"
                    : "binary(16)")
            .ValueGeneratedNever();

        edge
            .Property(row => row.Prefix)
            .HasMaxLength(64)
            .UseCollation(
                profile == "text"
                    ? "utf8mb4_unicode_ci"
                    : "utf8mb4_bin");

        edge
            .Property(row => row.Converted)
            .HasConversion<LocatorConverter>()
            .ValueGeneratedNever();

        if (profile is "binary-guid" or "text-guid" or "native-guid")
        {
            edge.HasKey(row => new
            {
                row.GraphId,
                row.GuidLocator,
            });

            edge
                .Property(row => row.GuidLocator)
                .HasColumnType(
                    profile switch
                    {
                        "binary-guid" => "binary(16)",
                        "text-guid" => "char(36)",
                        _ => "uuid",
                    })
                .ValueGeneratedNever();
        }
        else if (profile == "converted")
        {
            edge.HasKey(row => new
            {
                row.GraphId,
                row.Converted,
            });
        }
        else
        {
            edge.HasKey(row => new
            {
                row.GraphId,
                row.Prefix,
                row.Order,
            });
        }

        edge.HasQueryFilter(row => row.Visible);
        model.HasGraph<SeekGraph>(graph =>
        {
            graph
                .HasIdentity("native.seek." + profile)
                .IsDirected()
                .IsMultigraph()
                .AllowSelfEdges();

            graph.Instances<SeekInstance>(source => source.HasGraphKey(row => row.Id));
            graph.Nodes<SeekNode>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id));

            graph.Edges<SeekEdge>(source => source
                .HasGraphKey(row => row.GraphId)
                .HasEdgeKey(row => row.Id)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.Keep));
        });
    }

    private static async Task SeedAsync(
        NativeDatabase database,
        string profile,
        int count,
        bool frontier,
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(database, profile);
        context.AddRange(new SeekInstance { Id = 7 }, new SeekInstance { Id = 8 });

        foreach (var graph in new long[] { 7, 8 })
        {
            foreach (var id in new long[]
                {
                    1,
                    2,
                    3,
                    4,
                    9,
                })
            {
                context.Add(
                    new SeekNode
                    {
                        StorageId = graph * 100 + id,
                        GraphId = graph,
                        Id = id,
                    });
            }
        }

        for (var index = 1; index <= count; index++)
        {
            context.Add(
                Edge(
                    index,
                    7,
                    1,
                    profile == "frontier"
                        ? "Z"
                        : ProfilePrefix(profile, index),
                    true,
                    true));
        }

        // WHY: These raw addresses precede visible originals but must never consume their page limit.
        for (var index = 1; index <= 260; index++)
        {
            context.Add(Edge(10000 + index, 7, 1, "0", index % 2 == 0, index % 2 != 0));
        }

        context.Add(Edge(1, 8, 1, "0", true, true));

        if (frontier)
        {
            for (var index = 386; index <= 400; index++)
            {
                context.Add(Edge(index, 7, 2, "A", true, true));
            }
        }

        await context.SaveChangesAsync(cancellationToken);
    }

    private static SeekEdge Edge(
        long id,
        long graph,
        long from,
        string prefix,
        bool keep,
        bool visible
    ) => new()
    {
        GraphId = graph,
        Id = id,
        From = from,
        To = from == 1
            ? 3
            : 4,
        Prefix = prefix,
        Order = id,
        Converted = new SeekLocator(id),
        GuidLocator = new Guid(
            checked((int)(id * 65537)),
            (short)(id % 3),
            (short)(0x1000 + id % 7),
            0x80,
            0,
            0,
            0,
            0,
            0,
            0,
            1),
        Keep = keep,
        Visible = visible,
    };

    private static string ProfilePrefix(
        string profile,
        int index
    ) => profile == "text"
        ? (index % 4) switch { 0 => "a", 1 => "A", 2 => "\u00e9", _ => "E" }
        : "shared-prefix";

    private static NativeContext CreateContext(
        NativeDatabase database,
        string profile
    )
    {
        var context = database.CreateContext();

        if (profile == "binary-guid")
        {
            // WHY: The pinned native binary mapping delegates GUID transport to the host connection format.
            var connectionString = context.Database.GetConnectionString()
                ?? throw new InvalidOperationException("The owned native fixture has no configured connection string.");

            var connection = new MySqlConnectionStringBuilder(connectionString)
            {
                GuidFormat = MySqlGuidFormat.Binary16,
            };

            context.Database.SetConnectionString(connection.ConnectionString);
        }

        return context;
    }

    private static async Task<long[]> StoredOrderAsync(
        NativeContext context,
        string profile,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();
        var order = profile switch
        {
            "converted" => "`Converted`",
            "binary-guid" or "text-guid" or "native-guid" => "`GuidLocator`",
            _ => "`Prefix`,`Order`",
        };

        command.CommandText = $$"""
            SELECT `Id` FROM `SeekEdges` WHERE `GraphId`=7 AND `From`=1 AND `Keep`=1 AND `Visible`=1
            ORDER BY {{order}}
            """;

        List<long> values = [];
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        while (await reader.ReadAsync(cancellationToken))
        {
            values.Add(reader.GetInt64(0));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return values.ToArray();
    }

    private static async Task<List<MySqlExplainFacts.SelectPlanRow>> ExplainAsync(
        NativeContext context,
        NativeCommandObservation observed,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.Transaction = context.Database.CurrentTransaction!.GetDbTransaction();

        // WHY: MariaDB's JSON diagnostic can contain SQL-style binary escapes that are not JSON escapes.
        // Native tabular SELECT/table metadata carries this proof without interpreting those SQL leaves.
        command.CommandText = $$"""{{MySqlExplainFacts.TraditionalPrefix(context)}}{{observed.Sql}}""";

        var observedParameters = observed.Parameters;

        // WHY: Replay the captured statement parameters in their original binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var parameterIndex = 0; parameterIndex < observedParameters.Count; parameterIndex++)
        {
            var observedParameter = observedParameters[parameterIndex];
            var parameter = (MySqlParameter)command.CreateParameter();
            parameter.ParameterName = observedParameter.Name;
            parameter.DbType = observedParameter.DbType;
            parameter.Value = observedParameter.Value ?? DBNull.Value;
            parameter.Size = observedParameter.Size;
            parameter.Precision = observedParameter.Precision;
            parameter.Scale = observedParameter.Scale;

            if (Enum.TryParse<MySqlDbType>(observedParameter.NativeType, out var nativeType))
            {
                parameter.MySqlDbType = nativeType;
            }

            command.Parameters.Add(parameter);
        }

        return await MySqlExplainFacts.ReadTraditionalSelectPlanAsync(command, cancellationToken);
    }

    private sealed record TightCursorObservation(
        long[] Values,
        long[] HeldAfterBatches,
        bool Eof,
        Exception? Error,
        NativeCommandObservation[] LastCommands,
        long BeforeCursorDispose,
        long AfterCursorDispose
    );

    /// <summary>A dedicated multigraph keeps logical identity separate from every physical locator.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekGraph : GraphAccess<long, long, long>;

    /// <summary>The mapped physical instance population.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the scoped graph identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>A node with an independent physical address.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekNode : INativeHostEntity
    {
        /// <summary>Records construction independently of the graph materialization observer.</summary>
        public SeekNode()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the physical primary key.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the logical node identity.</summary>
        public long Id { get; set; }
    }

    /// <summary>An original with deliberately independent logical and physical identities.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class SeekEdge : INativeHostEntity
    {
        /// <summary>Records construction independently of the graph materialization observer.</summary>
        public SeekEdge()
        {
            NativeCommandProbe.ObserveConstruction();
        }

        /// <summary>Gets or sets the graph scope.</summary>
        public long GraphId { get; set; }

        /// <summary>Gets or sets the independent logical multiedge identity.</summary>
        public long Id { get; set; }

        /// <summary>Gets or sets the canonical source node.</summary>
        public long From { get; set; }

        /// <summary>Gets or sets the canonical target node.</summary>
        public long To { get; set; }

        /// <summary>Gets or sets the native collated address prefix.</summary>
        public string Prefix { get; set; } = "";

        /// <summary>Gets or sets the numeric physical suffix.</summary>
        public long Order { get; set; }

        /// <summary>Gets or sets the native GUID address.</summary>
        public Guid GuidLocator { get; set; }

        /// <summary>Gets or sets the explicitly converted fallback address.</summary>
        public SeekLocator Converted { get; set; }

        /// <summary>Gets or sets source population participation.</summary>
        public bool Keep { get; set; }

        /// <summary>Gets or sets ordinary EF global-filter participation.</summary>
        public bool Visible { get; set; }
    }

    /// <summary>A physical host key whose provider order deliberately reverses its model value.</summary>
    public readonly record struct SeekLocator(long Value);

    /// <summary>Provides the host's reversible codec; Graph must retain its OFFSET reference for it.</summary>
    public sealed class LocatorConverter : ValueConverter<SeekLocator, long>
    {
        /// <summary>Declares a fixed, lossless reverse-order mapping without graph-specific conversion.</summary>
        public LocatorConverter() : base(value => 20000 - value.Value, value => new SeekLocator(20000 - value)) { }
    }
}
