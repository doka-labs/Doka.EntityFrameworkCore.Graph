namespace Doka.Graph.Providers.Tests;

/// <summary>Checks selected native local-protection profiles using independent scoped Host transactions.</summary>
public sealed partial class ProviderLocalProtectionTests
{
    private readonly ProviderDatabaseFixture _fixture;

    public ProviderLocalProtectionTests(
        ProviderDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    private static LocalContext Create(
        ProviderDatabase database
    ) => database.CreateContext<LocalContext>(options => new LocalContext(options));

    private static GraphScope<long, long, long> Scope(
        LocalContext host,
        long graph
    ) => host
        .Graph<LocalGraph>()
        .InGraph(graph);

    private static Task<GraphChangeReceipt> ChangeAsync(
        LocalContext host,
        long graph,
        string value,
        CancellationToken cancellationToken
    ) => Scope(host, graph)
        .Mutations()
        .Edge(graph)
        .WithData(LocalGraph.Data)
        .ReplaceAsync(new LocalData(value), cancellationToken);

    private static async Task SeedAsync(
        ProviderDatabase database,
        CancellationToken cancellationToken
    )
    {
        await using var host = Create(database);
        await host.Database.EnsureCreatedAsync(cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(
            ProviderTarget.MutationIsolation,
            cancellationToken);

        host.AddRange(new LocalInstance { Id = 1 }, new LocalInstance { Id = 2 });
        host.AddRange(
            new LocalNode
            {
                GraphId = 1,
                Id = 11,
            },
            new LocalNode
            {
                GraphId = 1,
                Id = 12,
            },
            new LocalNode
            {
                GraphId = 2,
                Id = 21,
            },
            new LocalNode
            {
                GraphId = 2,
                Id = 22,
            });

        host.AddRange(
            new LocalEdge
            {
                GraphId = 1,
                Id = 1,
                Source = 11,
                Target = 12,
                Label = "one",
            },
            new LocalEdge
            {
                GraphId = 2,
                Id = 2,
                Source = 21,
                Target = 22,
                Label = "two",
            });

        await host.SaveGraphHostChangesAsync(host.SaveChangesAsync, cancellationToken);
        host.ChangeTracker.Clear();

        // WHY: The actual Host coordinator publishes new instances and their initial population.
        // Explicit rebuild then establishes the maintenance baseline before concurrent ordinary work.
        await Scope(host, 1)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        await Scope(host, 2)
            .Maintenance()
            .RebuildAsync(cancellationToken);

        await transaction.CommitAsync(cancellationToken);
    }

    private static async Task<bool> ObserveUntilCompleteAsync(
        LocalContext observer,
        LocalContext blocker,
        LocalContext waiter,
        Task operation,
        CancellationToken cancellationToken
    )
    {
        await observer.Database.OpenConnectionAsync(cancellationToken);
        var blockerId = ((NpgsqlConnection)blocker.Database.GetDbConnection()).ProcessID;
        var waiterId = ((NpgsqlConnection)waiter.Database.GetDbConnection()).ProcessID;
        await using var command = observer
            .Database
            .GetDbConnection()
            .CreateCommand();

        command.CommandText = "SELECT @blocker = ANY(pg_blocking_pids(@waiter))";
        command.Parameters.Add(new NpgsqlParameter("blocker", blockerId));
        command.Parameters.Add(new NpgsqlParameter("waiter", waiterId));

        while (!operation.IsCompleted)
        {
            if (await command.ExecuteScalarAsync(cancellationToken) is true)
            {
                return true;
            }

            // WHY: This yields the observer connection between native lock observations. The
            // verdict comes from PostgreSQL's blocker relation, never an elapsed-time threshold.
            await Task.WhenAny(operation, Task.Delay(10, cancellationToken));
            cancellationToken.ThrowIfCancellationRequested();
        }

        return false;
    }

    private static async Task<bool> ObserveAndReleaseAsync(
        LocalContext observer,
        LocalContext blocker,
        LocalContext waiter,
        IDbContextTransaction transaction,
        Task operation,
        CancellationTokenSource waiterCancellation,
        CancellationToken cancellationToken
    )
    {
        Exception? failure = null;
        var observed = false;

        try
        {
            observed = await ObserveUntilCompleteAsync(observer, blocker, waiter, operation, cancellationToken);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await ReleaseAndJoinWaiterAsync(
            () => transaction.RollbackAsync(CancellationToken.None),
            waiterCancellation,
            operation,
            failure);

        GraphReadCleanup.Throw(failure);

        return observed;
    }

    private static async Task<Exception?> ReleaseAndJoinWaiterAsync(
        Func<Task> rollback,
        CancellationTokenSource waiterCancellation,
        Task operation,
        Exception? failure
    )
    {
        try
        {
            // WHY: This callback releases the blocker during cleanup; operation cancellation cannot abandon it.
            await rollback();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);

            try
            {
                // WHY: Failed rollback can retain the blocker lock until the outer fixture unwinds.
                // Cancel this helper's owned waiter before joining it so cleanup can reach that unwind.
                await waiterCancellation.CancelAsync();
            }
            catch (Exception cancellationFailure)
            {
                failure = GraphReadCleanup.Combine(failure, cancellationFailure);
            }
        }

        try
        {
            await operation;
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        return failure;
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalGraph : GraphAccess<long, long, long>
    {
        internal static GraphData<LocalData> Data { get; } = new("providers.local-data");
    }

    private sealed record LocalData(string Label);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalInstance
    {
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalNode
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed class LocalEdge
    {
        public long GraphId { get; set; }
        public long Id { get; set; }
        public long Source { get; set; }
        public long Target { get; set; }
        public string Label { get; set; } = string.Empty;
    }
}
