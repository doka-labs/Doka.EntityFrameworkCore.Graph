namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphBroadWorksetTests
{
    /// <summary>Gets temporary and installed layouts for narrow and unbounded graph scopes.</summary>
    public static TheoryData<string, bool, bool> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    cases.Add(target.Alias, installed, false);
                    cases.Add(target.Alias, installed, true);
                }
            }

            return cases;
        }
    }

    /// <summary>Gets separate budget and cancellation failures for each native workset layout.</summary>
    public static TheoryData<string, bool, bool, bool> FailureCases
    {
        get
        {
            var cases = new TheoryData<string, bool, bool, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    foreach (var broadScope in new[] { false, true })
                    {
                        cases.Add(target.Alias, installed, broadScope, false);
                        cases.Add(target.Alias, installed, broadScope, true);
                    }
                }
            }

            return cases;
        }
    }

    private static async Task<PublicResult> PublicAsync<TGraphKey>(
        NativeDatabase database,
        GraphScope<TGraphKey, string, SimpleEdgeKey<string>> scope,
        Inputs values,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
    {
        scope = scope.WithQueryOptions(new GraphQueryOptions { MaxExaminedTransitions = 1000 });
        using var observation = database.Probe.Observe();
        var forward = await scope.CanReachAsync(values.StartAlias, values.End, cancellationToken);
        var reverse = await scope.CanReachAsync(values.End, values.Start, cancellationToken);
        var isolated = await scope.CanReachAsync(values.Start, values.Isolated, cancellationToken);
        var self = await scope.CanReachAsync(values.StartAlias, values.Start, cancellationToken);
        var commands = database.Probe.Commands;
        var request = scope.CreateRequest(GraphStructuralOperation.Reachability, values.StartAlias, values.End, false);
        var executor = (MySqlGraphQueryExecutor)request.Binding.ResolveExecutor();
        var reference = await executor.ReferenceReachabilityAsync(request, cancellationToken);

        return new PublicResult(forward, reverse, isolated, self, reference, commands);
    }

    private static async Task<Inputs> SeedAsync(
        NativeDatabase database,
        bool broadScope,
        CancellationToken cancellationToken
    )
    {
        await using var context = database.CreateContext();
        await context.Database.OpenConnectionAsync(cancellationToken);
        var values = Values(await ScalarAsync(context, "SELECT @@max_sort_length AS `Value`", cancellationToken));

        if (broadScope)
        {
            context.AddRange(
                new BroadInstance
                {
                    StorageId = 1,
                    Scope = values.Graph,
                },
                new BroadInstance
                {
                    StorageId = 2,
                    Scope = values.OtherGraph,
                });
        }
        else
        {
            context.AddRange(new NativeGraphInstance { Id = 7 }, new NativeGraphInstance { Id = 8 });
        }

        long nodeId = 0;
        long edgeId = 0;

        foreach (var graph in new[] { 7L, 8L })
        {
            var graphScope = graph == 7
                ? values.Graph
                : values.OtherGraph;

            foreach (var node in new[] { values.Start, values.Middle, values.End, values.Isolated })
            {
                context.Add(
                    new BroadNode
                    {
                        StorageId = ++nodeId,
                        GraphId = graph,
                        Scope = graphScope,
                        Id = node,
                    });
            }

            var edges = graph == 7
                ? new[]
                {
                    (values.Start, values.Start),
                    (values.Start, values.Middle),
                    (values.Middle, values.Start),
                    (values.Middle, values.End),
                    (values.End, values.Middle),
                }
                : new[] { (values.Start, values.Start) };

            foreach (var (from, to) in edges)
            {
                context.Add(
                    new BroadEdge
                    {
                        StorageId = ++edgeId,
                        GraphId = graph,
                        Scope = graphScope,
                        From = from,
                        To = to,
                    });
            }
        }

        await context.SaveChangesAsync(cancellationToken);

        return values;
    }

    private static void Configure(
        ModelBuilder model,
        bool installed,
        bool broadScope
    )
    {
        model
            .HasCharSet("utf8mb4")
            .UseCollation("utf8mb4_unicode_ci");

        model
            .Entity<BroadNode>()
            .ToTable("BroadNodes")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BroadNode>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BroadNode>()
            .Property(row => row.Id)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadNode>()
            .Property(row => row.Scope)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadEdge>()
            .ToTable("BroadEdges")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BroadEdge>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BroadEdge>()
            .Property(row => row.From)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadEdge>()
            .Property(row => row.To)
            .IsRequired()
            .HasColumnType("longtext");

        model
            .Entity<BroadEdge>()
            .Property(row => row.Scope)
            .IsRequired()
            .HasColumnType("longtext");

        if (broadScope)
        {
            ConfigureBroadScopeGraph(model, installed);
        }
        else
        {
            ConfigureBroadNodeGraph(model, installed);
        }
    }

    private static void ConfigureBroadScopeGraph(
        ModelBuilder model,
        bool installed
    )
    {
        model
            .Entity<BroadInstance>()
            .ToTable("BroadGraphs")
            .UseStorageEngine("InnoDB")
            .HasKey(row => row.StorageId);

        model
            .Entity<BroadInstance>()
            .Property(row => row.StorageId)
            .ValueGeneratedNever();

        model
            .Entity<BroadInstance>()
            .Property(row => row.Scope)
            .IsRequired()
            .HasColumnType("longtext");

        model.HasGraph<BroadScopeGraph>(graph =>
        {
            graph
                .HasIdentity("native.broad.scope")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<BroadInstance>(instance => instance
                .HasGraphKey(row => row.Scope)
                .WhereSource(row => row.StorageId > 0));

            graph.Nodes<BroadNode>(node => node
                .HasGraphKey(row => row.Scope)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.StorageId > 0)
                .DefaultOrder(order => order.Ascending(row => row.Id)));

            graph.Edges<BroadEdge>(edge => edge
                .HasGraphKey(row => row.Scope)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.StorageId > 0));

            if (installed)
            {
                graph.UseInstalledWorksets("Broad");
            }
        });
    }

    private static void ConfigureBroadNodeGraph(
        ModelBuilder model,
        bool installed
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

        model.HasGraph<BroadNodeGraph>(graph =>
        {
            graph
                .HasIdentity("native.broad.nodes")
                .IsDirected()
                .AllowSelfEdges();

            graph.Instances<NativeGraphInstance>(instance => instance.HasGraphKey(row => row.Id));
            graph.Nodes<BroadNode>(node => node
                .HasGraphKey(row => row.GraphId)
                .HasNodeKey(row => row.Id)
                .WhereSource(row => row.StorageId > 0)
                .DefaultOrder(order => order.Ascending(row => row.Id)));

            graph.Edges<BroadEdge>(edge => edge
                .HasGraphKey(row => row.GraphId)
                .HasSource(row => row.From)
                .HasTarget(row => row.To)
                .WhereSource(row => row.StorageId > 0));

            if (installed)
            {
                graph.UseInstalledWorksets("Broad");
            }
        });
    }

    private static ValueTask<GraphWorkset<string>> OpenAsync(
        MySqlGraphSession session,
        GraphInstanceKey graph,
        bool installed,
        CancellationToken cancellationToken
    ) => installed
        ? MySqlGraphInstalledWorkset<string>.CreateAsync(session, graph, cancellationToken)
        : MySqlGraphTemporaryWorkset<string>.CreateAsync(session, graph, cancellationToken);

    private static Inputs Values(
        long sortLength
    )
    {
        var prefix = new string('q', checked((int)sortLength + 64));

        return new Inputs(
            prefix.Length,
            prefix + "caf\u00e9",
            prefix.ToUpperInvariant() + "CAFE",
            prefix + "beta",
            prefix + "gamma",
            prefix + "isolated",
            prefix + "scop\u00e9-a",
            prefix.ToUpperInvariant() + "SCOPE-A",
            prefix + "scope\u00e9-b");
    }

    private static async Task<string[]> PrimaryAsync(
        NativeContext context,
        string address,
        CancellationToken cancellationToken
    ) => (await GraphSetLookupTests.RowsAsync(context, $$"""SHOW INDEX FROM {{address}}""", [], cancellationToken))
        .Where(row => Equals(row["Key_name"], "PRIMARY"))
        .OrderBy(row => Convert.ToInt32(row["Seq_in_index"], CultureInfo.InvariantCulture))
        .Select(row => (string)row["Column_name"]!)

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    private static Task<long> RemainingAsync(
        NativeContext context,
        CancellationToken cancellationToken
    ) => ScalarAsync(
        context,
        """
        SELECT (SELECT COUNT(*)
        FROM `BroadOwner`)+(SELECT COUNT(*)
        FROM `BroadVisited`)+(SELECT COUNT(*)
        FROM `BroadCurrent`)+(SELECT COUNT(*)
        FROM `BroadNext`) AS `Value`
        """,
        cancellationToken);

    private static async Task<long> ScalarAsync(
        NativeContext context,
        string sql,
        CancellationToken cancellationToken
    ) => Convert.ToInt64(
        (await GraphSetLookupTests.RowsAsync(context, sql, [], cancellationToken))
        .Single()["Value"],
        CultureInfo.InvariantCulture);

    private sealed record Inputs(
        int PrefixLength,
        string Start,
        string StartAlias,
        string Middle,
        string End,
        string Isolated,
        string Graph,
        string GraphAlias,
        string OtherGraph
    );

    private sealed record PublicResult(
        bool Forward,
        bool Reverse,
        bool Isolated,
        bool Self,
        bool Reference,
        IReadOnlyList<NativeCommandObservation> Commands
    );

    /// <summary>Declares full text node identities in an ordinary numeric graph scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadNodeGraph : GraphAccess<long, string>;

    /// <summary>Declares full text graph scopes and node identities independently of physical locators.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadScopeGraph : GraphAccess<string, string>;

    /// <summary>Supplies an independent numeric locator for a complete native graph scope.</summary>
    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    public sealed class BroadInstance : INativeHostEntity
    {
        /// <summary>Gets or sets the physical host locator.</summary>
        public long StorageId { get; set; }

        /// <summary>Gets or sets the complete native graph scope.</summary>
        public string Scope { get; set; } = string.Empty;
    }
}
