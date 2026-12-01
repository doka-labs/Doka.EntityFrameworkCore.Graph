namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphReachabilityBackendTests
{
    private static (long From, long To)[] LargeOriginals()
    {
        List<(long From, long To)> edges = [];

        for (var leaf = 2; leaf <= WideLeaves + 1; leaf++)
        {
            edges.Add((1, leaf));
        }

        edges.Add((WideLeaves, MergeNode));
        edges.Add((WideLeaves + 1, MergeNode));
        edges.Add((2, 3));
        edges.Add((3, 2));

        for (var node = MergeNode; node < LastDeepNode; node++)
        {
            edges.Add((node, node + 1));
        }

        edges.Add((LastDeepNode, MergeNode));
        edges.Add((MergeNode, MergeNode));

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return edges.ToArray();
    }

    private static async Task SeedLargeAsync(
        NativeDatabase database,
        bool installed,
        CancellationToken cancellationToken
    )
    {
        await using var seed = database.CreateContext();
        var nodes = Enumerable
            .Range(1, WideLeaves + 1)
            .Select(value => (long)value)
            .Concat(
                Enumerable
                    .Range((int)MergeNode, (int)(LastDeepNode - MergeNode + 1))
                    .Select(value => (long)value))
            .Append(9999L)
            .ToArray();

        var originals = LargeOriginals();

        if (installed)
        {
            seed.Add(
                new NativeCompositeInstance
                {
                    Tenant = 1,
                    Graph = 7,
                });

            foreach (var node in nodes)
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

            for (var index = 0; index < originals.Length; index++)
            {
                var original = originals[index];
                seed.Add(
                    new NativeCompositeEdge
                    {
                        StorageId = (index + 1) * 1000L,
                        Tenant = 1,
                        Graph = 7,
                        FromKind = 2,
                        FromLocal = original.From.ToString(CultureInfo.InvariantCulture),
                        ToKind = 2,
                        ToLocal = original.To.ToString(CultureInfo.InvariantCulture),
                    });
            }
        }
        else
        {
            seed.Add(new NativeGraphInstance { Id = 7 });

            foreach (var node in nodes)
            {
                seed.Add(
                    new NativeNode
                    {
                        GraphId = 7,
                        Id = node,
                        Enabled = true,
                    });
            }

            for (var index = 0; index < originals.Length; index++)
            {
                var original = originals[index];
                seed.Add(
                    new NativeEdge
                    {
                        StorageId = (index + 1) * 1000L,
                        GraphId = 7,
                        FromId = original.From,
                        ToId = original.To,
                        Enabled = true,
                    });
            }
        }

        await seed.SaveChangesAsync(cancellationToken);
    }

    private static bool IsFrontierPortionRead(
        NativeCommandObservation command
    ) => command.Sql.Contains("`Sequence`", StringComparison.Ordinal)
        && command.Sql.Contains("LIMIT", StringComparison.OrdinalIgnoreCase)
        && (command.Sql.Contains("`NativeWorkCurrent`", StringComparison.Ordinal)
            || command.Sql.Contains("`NativeWorkNext`", StringComparison.Ordinal)
            || command.Sql.Contains("`doka_g_", StringComparison.Ordinal))
        && !command.Sql.Contains("`NativeEdges`", StringComparison.Ordinal)
        && !command.Sql.Contains("`CompositeEdges`", StringComparison.Ordinal);

    private static bool IsOriginalLocatorPage(
        NativeCommandObservation command
    ) => Regex.IsMatch(
        command.Sql,
        @"\ASELECT\s+`[^`]+`\.`StorageId`\s+FROM\s+`(?:NativeEdges|CompositeEdges)`",
        RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

    private static long PaginationValue(
        NativeCommandObservation command,
        string keyword
    )
    {
        var match = Regex.Match(
            command.Sql,
            @"\b" + keyword + @"\s+(?<value>@\w+|\d+)",
            RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        if (!match.Success)
        {
            return 0;
        }

        var value = match.Groups["value"].Value;

        if (!value.StartsWith('@'))
        {
            return long.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
        }

        var parameter = Assert.Single(
            command.Parameters,
            item =>
                string.Equals(item.Name.TrimStart('@'), value.TrimStart('@'), StringComparison.Ordinal));

        return parameter.Value switch
        {
            int number => number,
            long number => number,
            _ => throw new InvalidOperationException("Expected an integer pagination parameter."),
        };
    }

    private static async Task<ExclusionObservation> RunExclusionAsync<TGraphKey, TNodeKey, TEdgeKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> scope,
        TNodeKey from,
        TNodeKey to,
        TNodeKey disconnectedFrom,
        TNodeKey disconnectedTo,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var context = scope.Binding.Context;
        GraphSupport support;
        IReadOnlyList<NativeCommandObservation> inspection;
        ConnectionState before;

        using (database.Probe.Observe())
        {
            support = scope
                .ReachabilityBetween(from, to)
                .InspectSupport();

            inspection = database.Probe.Commands;
            before = context.Database.GetDbConnection()
                .State;
        }

        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        ReadObservation positive;

        using (database.Probe.Observe())
        {
            var answer = await scope
                .ReachabilityBetween(from, to)
                .ExecuteAsync(cancellationToken);

            positive = Capture(database, answer);
        }

        ReadObservation negative;

        using (database.Probe.Observe())
        {
            var answer = await scope
                .ReachabilityBetween(disconnectedFrom, disconnectedTo)
                .ExecuteAsync(cancellationToken);

            negative = Capture(database, answer);
        }

        return new ExclusionObservation(
            support,
            inspection,
            before,
            positive,
            negative,
            ReferenceEquals(transaction, context.Database.CurrentTransaction));
    }

    private static void ConfigureSourceFilter(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        model.HasGraph<NativeDirectedGraph>(graph => graph.Nodes<NativeNode>(node =>
            node.WhereSource(row => row.Id > 0)));
    }

    private static void ConfigureJoinedRoute(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureJoined(model);
        model.HasGraph<NativeJoinedGraph>(graph => graph.AllowSelfEdges());
    }

    private static void ConfigureSelfRule(
        ModelBuilder model
    )
    {
        NativeGraphDefinitions.ConfigureScalar(model);
        DeclareLongGraph<SelfRuleRouteGraph, NativeNode>(
            model,
            "native.exclusion.self-rule",
            row => row.GraphId,
            row => row.Id,
            false);
    }

    private static void ConfigureHostGraphTables(
        ModelBuilder model
    )
    {
        model
            .Entity<NativeGraphInstance>()
            .ToTable("NativeGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.Id);

        model
            .Entity<NativeGraphInstance>()
            .Property(row => row.Id)
            .ValueGeneratedNever();

        model
            .Entity<NativeEdge>()
            .ToTable("NativeEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<NativeEdge>()
            .Property(row => row.Payload)
            .HasMaxLength(1024);
    }

    private static void DeclareLongGraph<TGraph, TNode>(
        ModelBuilder model,
        string identity,
        Expression<Func<TNode, long>> graphKey,
        Expression<Func<TNode, long>> nodeKey,
        bool selfEdges
    )
        where TGraph : GraphAccess
        where TNode : class
    {
        model.HasGraph<TGraph>(graph =>
        {
            graph
                .HasIdentity(identity)
                .IsDirected();

            if (selfEdges)
            {
                graph.AllowSelfEdges();
            }

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<TNode>(node => node
                .HasGraphKey(graphKey)
                .HasNodeKey(nodeKey));

            graph.Edges<NativeEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.FromId)
                .HasTarget(row => row.ToId));
        });
    }

    private static void ConfigureInheritance(
        ModelBuilder model
    )
    {
        ConfigureHostGraphTables(model);
        model
            .Entity<HierarchyNode>()
            .ToTable("HierarchyNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<HierarchyNode>()
            .HasDiscriminator<string>("RowKind")
            .HasValue<HierarchyNode>("base")
            .HasValue<DerivedHierarchyNode>("derived")
            .IsComplete(false);

        DeclareLongGraph<InheritanceRouteGraph, HierarchyNode>(
            model,
            "native.exclusion.inheritance",
            row => row.GraphId,
            row => row.Id,
            true);
    }

    private static void ConfigureSharedTable(
        ModelBuilder model
    )
    {
        ConfigureHostGraphTables(model);
        model
            .Entity<SplitNode>()
            .ToTable("SplitNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SplitDetail>()
            .ToTable("SplitNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<SplitDetail>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<SplitDetail>()
            .Property(row => row.Payload)
            .HasMaxLength(64);

        model
            .Entity<SplitNode>()
            .HasOne(row => row.Detail)
            .WithOne()
            .HasForeignKey<SplitDetail>(row => row.StorageId);

        DeclareLongGraph<SharedTableRouteGraph, SplitNode>(
            model,
            "native.exclusion.shared-table",
            row => row.GraphId,
            row => row.Id,
            true);
    }
}
