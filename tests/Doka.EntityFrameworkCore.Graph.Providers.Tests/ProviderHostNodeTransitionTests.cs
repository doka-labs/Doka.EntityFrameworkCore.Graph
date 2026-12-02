namespace Doka.Graph.Providers.Tests;

/// <summary>Checks compact principal movement, incident attribution and rollback through public Host saves.</summary>
public sealed partial class ProviderHostNodeTransitionTests
{
    private static readonly string[] s_expectedProviderHostNodeTransition1 =
        ["first-owner", "second-owner", "edge"];

    private static readonly string[] s_expectedProviderHostNodeTransition2 = ["edge", "edge", "edge"];
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderHostNodeTransitionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Pairs primary portable profiles with successful, failing and jointly tracked transitions.</summary>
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

                cases.Add(target.Alias, "success");
                cases.Add(target.Alias, "callback-failure");
                cases.Add(target.Alias, "joint-edge");
            }

            return cases;
        }
    }

    private async Task<State> ArrangeAsync(
        string target,
        int degree,
        CancellationToken cancellationToken
    )
    {
        var database = await _fixture.CreateAsync(target, cancellationToken, initializeSchema: false);
        ProviderNativeCommandProbe? probe = null;
        MoveContext? host = null;

        try
        {
            probe = await ProviderNativeCommandProbe.OpenAsync(database, cancellationToken);
            host = database.CreateContext<MoveContext>(
                options => new MoveContext(options),
                sharedConnection: probe.Connection);

            await host.Database.EnsureCreatedAsync(cancellationToken);

            // WHY: This arrangement represents existing Host data behind a separate mutable
            // table-sharing alias. The functional Act always uses coordinated public Host saves.
            for (var index = 1; index <= degree + 1; index++)
            {
                await host.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "MoveNodes" ("StorageId", "CanonicalId", "Enabled", "Label")
                    VALUES ({0}, {1}, {2}, {3})
                    """,
                    [index, 1000L + index, true, "node"],
                    cancellationToken);
            }

            for (var index = 1; index <= degree; index++)
            {
                await host.Database.ExecuteSqlRawAsync(
                    """
                    INSERT INTO "MoveEdges" ("Id", "SourceId", "TargetId", "Label")
                    VALUES ({0}, {1}, {2}, {3})
                    """,
                    [10L + index, 1L, index + 1L, "edge"],
                    cancellationToken);
            }

            await using (var transaction = await host.Database.BeginTransactionAsync(
                ProviderTarget.MutationIsolation,
                cancellationToken))
            {
                await Scope(host)
                    .Maintenance()
                    .RebuildAsync(cancellationToken);

                await transaction.CommitAsync(cancellationToken);
            }

            return new State(database, probe, host);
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

    private static MoveContext Context(
        ProviderDatabase database
    ) => database.CreateContext<MoveContext>(options => new MoveContext(options));

    private static GraphScope<long, long, long> Scope(
        MoveContext host
    ) => host
        .Graph<MoveGraph>()
        .InGraph(1L);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class MoveGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LabelValue> NodeData { get; } = new("move.node");
        internal static GraphData<LabelValue> EdgeData { get; } = new("move.edge");
    }

    private sealed record LabelValue(string Value);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Node
    {
        public long StorageId { get; set; }
        public long CanonicalId { get; set; }
        public bool Enabled { get; set; } = true;
        public string Label { get; set; } = "node";
        public Writer Writer { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Writer
    {
        public long StorageId { get; set; }
        public long CanonicalId { get; set; }
        public bool Enabled { get; set; } = true;
        public string Label { get; set; } = "node";
        public Node Graph { get; set; } = null!;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class Edge
    {
        public long Id { get; set; }
        public long SourceId { get; set; }
        public long TargetId { get; set; }
        public string Label { get; set; } = "edge";
        public Node From { get; set; } = null!;
        public Node To { get; set; } = null!;
    }

    // WHY: Releasing it runs database I/O (closing the contexts and dropping the database), which this code performs
    // only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed record State(
        ProviderDatabase Database,
        ProviderNativeCommandProbe Probe,
        MoveContext Host
    )
        : IAsyncDisposable
    {
        public async ValueTask DisposeAsync()
        {
            try
            {
                await Host.DisposeAsync();
            }
            finally
            {
                try
                {
                    await Probe.DisposeAsync();
                }
                finally
                {
                    await Database.DisposeAsync();
                }
            }
        }
    }
}
