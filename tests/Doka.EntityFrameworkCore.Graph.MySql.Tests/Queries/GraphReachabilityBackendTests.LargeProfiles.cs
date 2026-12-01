namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    /// <summary>Gets wide/deep cases for the three actual production routes.</summary>
    public static TheoryData<string, string> LargeProfiles => Profiles("recursive-directed", "temporary", "installed");

    /// <summary>Gets individually observable narrow-recursion exclusions.</summary>
    public static TheoryData<string, string> ExclusionProfiles => Profiles(
        "source-filter",
        "global-filter",
        "inheritance",
        "shared-table",
        "joined-endpoint",
        "work-cap",
        "state-cap",
        "self-rule");

    /// <summary>Gets four real route profiles; each case reuses one database for its literal request matrix.</summary>
    public static TheoryData<string, string> RouteProfiles
    {
        get
        {
            var data = new TheoryData<string, string>();
            var targets = MariaDbTarget.Selected();
            var profiles = new[] { "recursive-directed", "recursive-undirected", "temporary", "installed" };

            // WHY: Preserve the configured IReadOnlyList order without materializing another target sequence.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                foreach (var profile in profiles)
                {
                    data.Add(targets[targetIndex].Alias, profile);
                }
            }

            return data;
        }
    }

    /// <summary>Gets physically dangling and wrong-scope originals while preserving actual FK metadata.</summary>
    public static TheoryData<string, bool> IntegrityCases
    {
        get
        {
            var data = new TheoryData<string, bool>();
            var targets = MariaDbTarget.Selected();

            // WHY: Preserve the configured IReadOnlyList order without materializing another target sequence.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
            {
                data.Add(targets[targetIndex].Alias, false);
                data.Add(targets[targetIndex].Alias, true);
            }

            return data;
        }
    }

    private static async Task<IReadOnlyList<MatrixObservation>> RunMatrixAsync<TGraphKey, TNodeKey, TEdgeKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        IReadOnlyList<Pair<TNodeKey>> pairs,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        List<MatrixObservation> observations = [];

        // WHY: Generate both traversal directions for each ordered request pair before advancing the pair list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var pairIndex = 0; pairIndex < pairs.Count; pairIndex++)
        {
            var pair = pairs[pairIndex];

            foreach (var direction in new[] { GraphTraversalDirection.Forward, GraphTraversalDirection.Reverse })
            {
                var request = scope.CreateRequest(
                    GraphStructuralOperation.Reachability,
                    pair.From,
                    pair.To,
                    false,
                    direction);

                var executor = (MySqlGraphQueryExecutor)request.Binding.ResolveExecutor();
                ReadObservation selected;

                using (database.Probe.Observe())
                {
                    var answer = direction is GraphTraversalDirection.Forward
                        ? await scope
                            .ReachabilityBetween(pair.From, pair.To)
                            .ExecuteAsync(cancellationToken)
                        : await executor.ReachabilityAsync(request, cancellationToken);

                    selected = Capture(database, answer);
                }

                ReadObservation reference;

                using (database.Probe.Observe())
                {
                    var answer = await executor.ReferenceReachabilityAsync(request, cancellationToken);
                    reference = Capture(database, answer);
                }

                observations.Add(
                    new MatrixObservation(
                        direction is GraphTraversalDirection.Forward
                            ? pair.Forward
                            : pair.Reverse,
                        !EqualityComparer<TNodeKey>.Default.Equals(pair.From, pair.To),
                        selected,
                        reference));
            }
        }

        return observations;
    }

    private static ReadObservation Capture(
        NativeDatabase database,
        bool answer
    ) => new(
        answer,
        database.Probe.Commands,
        database.Probe.HostConstructions,
        database.Probe.HostMaterializations,
        database.Probe.OpenReaders);

    private static void AssertClosedReadersAndNoHosts(
        ReadObservation observation
    )
    {
        Assert.Equal(0, observation.HostConstructions);
        Assert.Equal(0, observation.HostMaterializations);
        Assert.Equal(0, observation.OpenReaders);
        Assert.All(observation.Commands, command => Assert.Equal(0, command.OpenReadersAtStart));
    }

    private static void AssertSelectedRoute(
        IReadOnlyList<NativeCommandObservation> commands,
        string profile
    )
    {
        if (profile.StartsWith("recursive-", StringComparison.Ordinal))
        {
            Assert.Contains(commands, IsRecursive);
            Assert.DoesNotContain(commands, IsTemporaryCreate);
            Assert.DoesNotContain(commands, IsInstalledWrite);
        }
        else if (profile == "temporary")
        {
            Assert.DoesNotContain(commands, IsRecursive);
            Assert.Contains(commands, IsTemporaryCreate);
            Assert.Contains(
                commands,
                command => command
                    .Sql
                    .TrimStart()
                    .StartsWith("DROP TEMPORARY TABLE ", StringComparison.OrdinalIgnoreCase));

            Assert.DoesNotContain(commands, IsInstalledWrite);
        }
        else
        {
            Assert.DoesNotContain(commands, IsRecursive);
            Assert.DoesNotContain(commands, IsTemporaryCreate);
            Assert.Contains(
                commands,
                command => command
                    .Sql
                    .TrimStart()
                    .StartsWith("INSERT INTO `NativeWorkOwner`", StringComparison.OrdinalIgnoreCase));

            Assert.Contains(
                commands,
                command => command
                    .Sql
                    .TrimStart()
                    .StartsWith("DELETE FROM `NativeWorkOwner`", StringComparison.OrdinalIgnoreCase));

            Assert.All(commands.Where(IsInstalledWrite), command => Assert.True(command.HasTransaction));
        }
    }

    private static bool IsRecursive(
        NativeCommandObservation command
    ) => command
        .Sql
        .TrimStart()
        .StartsWith("WITH RECURSIVE ", StringComparison.OrdinalIgnoreCase);

    private static bool IsTemporaryCreate(
        NativeCommandObservation command
    ) => command
        .Sql
        .TrimStart()
        .StartsWith("CREATE TEMPORARY TABLE ", StringComparison.OrdinalIgnoreCase);

    private static bool IsInstalledWrite(
        NativeCommandObservation command
    ) => Regex.IsMatch(
        command.Sql,
        @"\A\s*(INSERT INTO|UPDATE|DELETE FROM)\s+`NativeWork",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    private static void ConfigureInstalled(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureInstalledComposite(model);
        model.HasGraph<NativeCompositeGraph>(graph => graph.AllowSelfEdges());
    }

    private static NativeNodeKey CompositeNode(
        long node
    ) => new(2, node.ToString(CultureInfo.InvariantCulture));

    private static async Task SeedInstalledAsync(
        NativeDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        seed.Add(
            new NativeCompositeInstance
            {
                Tenant = 1,
                Graph = 7,
            });

        for (var node = 1; node <= 6; node++)
        {
            seed.Add(
                new NativeCompositeNode
                {
                    Tenant = 1,
                    Graph = 7,
                    Kind = 2,
                    Local = node.ToString(CultureInfo.InvariantCulture),
                });
        }

        var originals = GraphDirectReadTests.LiteralEdges;

        // WHY: Seed the supplied original edge list in its declared fixture order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < originals.Count; index++)
        {
            var original = originals[index];
            seed.Add(
                new NativeCompositeEdge
                {
                    Tenant = 1,
                    Graph = 7,
                    FromKind = 2,
                    FromLocal = original.From.ToString(CultureInfo.InvariantCulture),
                    ToKind = 2,
                    ToLocal = original.To.ToString(CultureInfo.InvariantCulture),
                });
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static async Task<int[]> ReadWarningCodesAsync(
        NativeContext context,
        CancellationToken cancellationToken
    )
    {
        await using var command = context
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SHOW WARNINGS";
        command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();
        await using var reader = await command.ExecuteReaderAsync(cancellationToken);
        List<int> codes = [];

        while (await reader.ReadAsync(cancellationToken))
        {
            codes.Add(reader.GetInt32(1));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return codes.ToArray();
    }

    private static async Task<long> AddCorruptOriginalAsync(
        NativeDatabase database,
        bool wrongScope,
        CancellationToken cancellationToken
    )
    {
        await using var setup = database.CreateContext();

        if (wrongScope)
        {
            setup.Add(new NativeGraphInstance { Id = 8 });
            setup.Add(
                new NativeNode
                {
                    GraphId = 8,
                    Id = 999,
                });

            await setup.SaveChangesAsync(cancellationToken);
        }

        await setup.Database.OpenConnectionAsync(cancellationToken);
        var constraints = Convert.ToInt64(
            await GraphTemporaryWorksetTests.ScalarAsync(
                setup,
                """
                SELECT COUNT(*)
                FROM information_schema.REFERENTIAL_CONSTRAINTS
                WHERE CONSTRAINT_SCHEMA = DATABASE() AND TABLE_NAME = 'NativeEdges'
                """,
                cancellationToken),
            CultureInfo.InvariantCulture);

        // WHY: Keep both actual scoped FKs and metadata intact while simulating previously corrupted host data.
        // Re-enabling checks before graph execution prevents this fixture from depending on disabled read-time guards.
        await setup.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 0", cancellationToken);

        try
        {
            await setup.Database.ExecuteSqlRawAsync(
                """INSERT INTO `NativeEdges` (`GraphId`,`FromId`,`ToId`,`TenantId`,`Enabled`) VALUES (7,1,999,0,1)""",
                cancellationToken);
        }
        finally
        {
            await setup.Database.ExecuteSqlRawAsync("SET SESSION foreign_key_checks = 1", CancellationToken.None);
        }

        return constraints;
    }

    private static TheoryData<string, string> Profiles(
        params string[] profiles
    )
    {
        var data = new TheoryData<string, string>();
        var targets = MariaDbTarget.Selected();

        // WHY: Selected targets are already an indexable ordered list.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var targetIndex = 0; targetIndex < targets.Count; targetIndex++)
        {
            foreach (var profile in profiles)
            {
                data.Add(targets[targetIndex].Alias, profile);
            }
        }

        return data;
    }

    private static async Task<LargeObservation> RunLargeAsync<TGraphKey, TNodeKey, TEdgeKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        IReadOnlyList<Pair<TNodeKey>> pairs,
        Func<TNodeKey, long> ordinal,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var matrix = await RunMatrixAsync(database, scope, pairs, cancellationToken);
        using var observation = database.Probe.Observe();
        var result = await scope
            .PathsBetween(pairs[0].From, pairs[0].To)
            .ShortestAsync(cancellationToken);

        var read = Capture(database, result.Outcome is GraphPathOutcome.Found);
        var path = result.Path;
        var steps = new (long From, long To)[path?.Count ?? 0];

        if (path is not null)
        {
            for (var index = 0; index < steps.Length; index++)
            {
                var step = path[index];
                steps[index] = (ordinal(step.From.Key), ordinal(step.To.Key));
            }
        }

        return new LargeObservation(matrix, path?.Count ?? -1, steps, read);
    }

    private static bool IsLargeOriginal(
        long from,
        long to
    ) => (from == 1 && to is >= 2 and <= WideLeaves + 1)
        || (from is WideLeaves or WideLeaves + 1 && to == MergeNode)
        || (from == 2 && to == 3)
        || (from == 3 && to == 2)
        || (from is >= MergeNode and < LastDeepNode && to == from + 1)
        || (from == LastDeepNode && to == MergeNode)
        || (from == MergeNode && to == MergeNode);
}
