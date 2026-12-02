namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

// WHY: Releasing it runs database I/O (dropping the migration database), which this code performs only through
// asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Owns an empty database and composes actual provider, Graph, and optional migration services.</summary>
public sealed partial class GraphMigrationDatabase : IAsyncDisposable
{
    private readonly bool _configureBeforeGraph;
    private readonly Action<IServiceCollection, DbContext>? _configureDesignServices;
    private readonly Action<DbContextOptionsBuilder>? _configureOptions;
    private readonly string _connection;
    private readonly IAsyncDisposable _owner;
    private IMigrationsIdGenerator? _migrationIds;

    internal GraphMigrationDatabase(
        string target,
        string connection,
        IAsyncDisposable owner,
        Action<DbContextOptionsBuilder>? configureOptions,
        Action<IServiceCollection, DbContext>? configureDesignServices,
        bool configureBeforeGraph
    )
    {
        Target = target;
        _connection = connection;
        _owner = owner;
        _configureOptions = configureOptions;
        _configureDesignServices = configureDesignServices;
        _configureBeforeGraph = configureBeforeGraph;
    }

    /// <summary>Gets the existing database target alias.</summary>
    public string Target { get; }

    /// <summary>Releases only the database owned by this scenario, independently of caller cancellation.</summary>
    /// <returns>The owned cleanup operation.</returns>
    public ValueTask DisposeAsync() => _owner.DisposeAsync();

    /// <summary>Creates an actual provider context for one historical stage and compiled migration assembly.</summary>
    /// <param name="stage">The historical model version.</param>
    /// <param name="migrationsAssembly">The actual generated chain, or null before initial scaffolding.</param>
    /// <returns>A context owned by the caller.</returns>
    public GraphMigrationContext CreateContext(
        GraphMigrationStage stage = GraphMigrationStage.Current,
        Assembly? migrationsAssembly = null
    )
    {
        var options = new DbContextOptionsBuilder<GraphMigrationContext>();
        migrationsAssembly ??= typeof(GraphMigrationContext).Assembly;

        if (_configureBeforeGraph)
        {
            _configureOptions?.Invoke(options);
        }

        if (GraphMigrationTargets.IsMySql(Target))
        {
            options.UseMySql(
                _connection,
                NativeMigrationTarget.Resolve(Target)
                    .NativeVersion,
                native => native
                    .UseGraphs()
                    .MigrationsAssembly(migrationsAssembly));
        }
        else if (Target.StartsWith("postgres", StringComparison.Ordinal))
        {
            var target = PortableMigrationTarget.Resolve(Target);
            options.UseNpgsql(
                _connection,
                native => native
                    .SetPostgresVersion(target.EngineMajor, 0)
                    .UseGraphs()
                    .MigrationsAssembly(migrationsAssembly));
        }
        else if (Target.StartsWith("sqlserver", StringComparison.Ordinal))
        {
            var target = PortableMigrationTarget.Resolve(Target);
            options.UseSqlServer(
                _connection,
                native => native
                    .UseGraphs()
                    .UseCompatibilityLevel(target.EfLevel)
                    .MigrationsAssembly(migrationsAssembly));
        }
        else
        {
            options.UseSqlite(
                _connection,
                native => native
                    .UseGraphs()
                    .MigrationsAssembly(migrationsAssembly));
        }

        if (!_configureBeforeGraph)
        {
            _configureOptions?.Invoke(options);
        }

        // WHY: Every generated chain has its own assembly identity. Retaining those EF service roots globally
        // would grow a migration-only cache across independent scenarios and trigger provider-count diagnostics.
        options.EnableServiceProviderCaching(false);
        options.ReplaceService<IModelCacheKeyFactory, GraphMigrationModelCacheKeyFactory>();
        var context = new GraphMigrationContext(options.Options, stage);

        // WHY: A zero relational command timeout means unlimited work. Applying it after provider registration
        // avoids the MySQL options builder's deliberate rejection of zero while preserving caller cancellation.
        context.Database.SetCommandTimeout(GraphTestExecutionPolicy.CommandTimeoutSeconds);

        return context;
    }

    /// <summary>Seeds host rows in physical constraint order without depending on Graph model metadata.</summary>
    /// <param name="cancellationToken">Cancels the actual host insert operation.</param>
    /// <returns>A task that completes after the seed transaction is saved.</returns>
    public async Task SeedAsync(
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(GraphMigrationStage.Baseline);
        await using var transaction = await context.Database.BeginTransactionAsync(cancellationToken);

        // WHY: The historical scalar model deliberately has no Graph relationships. Save principals before
        // dependents atomically even when another scenario has already installed physical Graph foreign keys.
        context.Instances.Add(new GraphMigrationInstance { Id = 1 });
        await context.SaveChangesAsync(cancellationToken);
        context.Nodes.AddRange(
            new GraphMigrationNode
            {
                Id = 10,
                GraphId = 1,
                Payload = "first",
            },
            new GraphMigrationNode
            {
                Id = 20,
                GraphId = 1,
                Payload = "second",
            });

        await context.SaveChangesAsync(cancellationToken);
        context.Edges.Add(
            new GraphMigrationEdge
            {
                Id = 30,
                GraphId = 1,
                Source = 10,
                Target = 20,
                Payload = "edge",
            });

        await context.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    /// <summary>Reads preserved host values through actual EF materialization.</summary>
    /// <param name="cancellationToken">Cancels host reads.</param>
    /// <returns>Ordered complete host-row signatures.</returns>
    public async Task<string[]> ReadDataAsync(
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(GraphMigrationStage.Baseline);
        var instances = await context
            .Instances
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var nodes = await context
            .Nodes
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToArrayAsync(cancellationToken);

        var edges = await context
            .Edges
            .AsNoTracking()
            .OrderBy(row => row.Id)
            .ToArrayAsync(cancellationToken);

        return instances
            .Select(row => FormattableString.Invariant($"instance:{row.Id}"))
            .Concat(nodes.Select(row => FormattableString.Invariant($"node:{row.Id}:{row.GraphId}:{row.Payload}")))
            .Concat(
                edges.Select(row => FormattableString.Invariant(
                    $"edge:{row.Id}:{row.GraphId}:{row.Source}:{row.Target}:{row.Payload}")))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    /// <summary>Reads the actual provider history repository rather than inferring applied migrations.</summary>
    /// <param name="cancellationToken">Cancels the history query.</param>
    /// <returns>The applied migration identifiers in provider history order.</returns>
    public async Task<string[]> ReadHistoryAsync(
        CancellationToken cancellationToken
    )
    {
        await using var context = CreateContext(GraphMigrationStage.Baseline);
        var rows = await context
            .GetService<IHistoryRepository>()
            .GetAppliedMigrationsAsync(cancellationToken);

        return rows
            .Select(row => row.MigrationId)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }
}
