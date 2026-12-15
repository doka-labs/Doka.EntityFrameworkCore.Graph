namespace Doka.Graph.Providers.Tests;

/// <summary>Checks that ordinary Host persistence visits affected owners rather than unrelated graph rows.</summary>
public sealed partial class ProviderHostIncrementalTests
{
    private static readonly string[] s_expectedProviderHostIncremental1 = ["node", "node"];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostIncrementalTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Uses every native primary portable profile and each kind of local Host transition.</summary>
    public static TheoryData<string, string> Cases
    {
        get
        {
            var cases = new TheoryData<string, string>();

            var targets = ProviderTarget.Selected();

            // WHY: Keep the selected IReadOnlyList indexed while expanding its targets into theory cases in selection
            // order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < targets.Count; index++)
            {
                var target = targets[index];

                if (target is { IsSqlite: false, IsPostgres: false })
                {
                    continue;
                }

                foreach (var operation in new[]
                    {
                        "edge-add",
                        "edge-update",
                        "edge-delete",
                        "node-data",
                        "node-add",
                        "isolated-node-delete",
                    })
                {
                    cases.Add(target.Alias, operation);
                }
            }

            return cases;
        }
    }

    private async Task<Case> ArrangeAsync(
        string target,
        string operation,
        int nodes,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        ProviderNativeCommandProbe? probe = null;
        IncrementalContext? host = null;

        try
        {
            probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
            host = database.CreateContext<IncrementalContext>(
                options => new IncrementalContext(options),
                sharedConnection: probe.Connection);

            await host.Database.EnsureCreatedAsync(cancellationToken);
            var transaction = await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken);

            AddNodesAndFirstEdge(host, nodes);
            await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
            host.ChangeTracker.Clear();

            switch (operation)
            {
                case "edge-add":
                    host.Add(
                        new Edge
                        {
                            Id = 12,
                            Source = 2,
                            Target = 3,
                        });

                    break;
                case "edge-update":
                    (await host
                        .Set<Edge>()
                        .SingleAsync(cancellationToken)).Label = "changed";

                    break;
                case "edge-delete":
                    host.Remove(
                        await host
                            .Set<Edge>()
                            .SingleAsync(cancellationToken));

                    break;
                case "node-data":
                    (await host
                        .Set<Node>()
                        .SingleAsync(row => row.Id == 1, cancellationToken)).Label = "changed";

                    break;
                case "node-add":
                    host.Add(new Node { Id = nodes + 1 });

                    break;
                case "isolated-node-delete":
                    host.Remove(
                        await host
                            .Set<Node>()
                            .SingleAsync(row => row.Id == nodes, cancellationToken));

                    break;
                default:
                    throw new InvalidOperationException("The local transition fixture does not recognize this case.");
            }

            return new Case(database, probe, host, transaction);
        }
        catch
        {
            if (host is not null)
            {
                await host.DisposeAsync();
            }

            if (probe is not null)
            {
                await probe.DisposeAsync();
            }

            await database.DisposeAsync();

            throw;
        }
    }

    /// <summary>Adds the given number of nodes and the single edge 11 from node 1 to node 2.</summary>
    private static void AddNodesAndFirstEdge(
        IncrementalContext host,
        int nodes
    )
    {
        for (var index = 1; index <= nodes; index++)
        {
            host.Add(new Node { Id = index });
        }

        host.Add(
            new Edge
            {
                Id = 11,
                Source = 1,
                Target = 2,
            });
    }

    private static GraphScope<long, long, long> Scope(
        IncrementalContext host
    ) => host
        .Graph<IncrementalGraph>()
        .InGraph(1L);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class IncrementalGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LabelValue> NodeData { get; } = new("incremental.node");
        internal static GraphData<LabelValue> EdgeData { get; } = new("incremental.edge");
    }

    private sealed record LabelValue(string Value);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Node
    {
        public long Id { get; set; }
        public string Label { get; set; } = "node";
        public bool Enabled { get; set; } = true;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Edge
    {
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Label { get; set; } = "edge";
    }

    // WHY: Releasing it runs database I/O (ending the transaction and closing the contexts and database), which this
    // code performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed record Case(
        ProviderDatabase Database,
        ProviderNativeCommandProbe Probe,
        IncrementalContext Host,
        IDbContextTransaction Transaction
    ) : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            await Transaction.DisposeAsync();
            await Host.DisposeAsync();
            await Probe.DisposeAsync();
            await Database.DisposeAsync();
        }
    }
}
