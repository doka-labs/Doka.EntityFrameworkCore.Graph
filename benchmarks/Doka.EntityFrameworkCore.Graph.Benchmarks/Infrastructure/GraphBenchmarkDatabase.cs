using Docker.DotNet.Models;
using Doka.Graph.Providers.Tests;
using Doka.Graph.Testing.Containers;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

/// <summary>Owns one benchmark-case engine and isolated database outside the measured operation.</summary>
internal sealed class GraphBenchmarkDatabase : IAsyncDisposable
{
    private readonly Action<ModelBuilder> _configure;
    private readonly string _engine;

    private readonly string _name = "dg_bench_"
        + Guid
            .NewGuid()
            .ToString("N");

    private string _connection = string.Empty;
    private MariaDbGraphServer? _mysql;
    private IContainer? _postgres;
    private SqliteConnection? _sqlite;

    private GraphBenchmarkDatabase(
        string engine,
        Action<ModelBuilder> configure
    )
    {
        _engine = engine;
        _configure = configure;
    }

    internal bool IsPostgres => _engine.StartsWith("postgres", StringComparison.Ordinal);
    internal bool IsSqlite => _engine.StartsWith("sqlite", StringComparison.Ordinal);
    internal bool IsMySql => !IsPostgres && !IsSqlite;

    internal IsolationLevel Isolation => IsMySql
        ? IsolationLevel.RepeatableRead
        : IsolationLevel.Serializable;

    /// <summary>Exposes explicit benchmark inputs without reading test-discovery selection variables.</summary>
    internal static IReadOnlyList<string> Engines
    {
        get
        {
            var targets = (Environment.GetEnvironmentVariable("DOKA_GRAPH_BENCHMARK_PROVIDER") ?? "mariadb123")
                .Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

            if (targets.Length == 0)
            {
                throw new ArgumentException("At least one explicit benchmark provider must be selected.");
            }

            foreach (var target in targets)
            {
                ValidateEngine(target);
            }

            return targets;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_sqlite is not null)
        {
            await _sqlite.DisposeAsync();

            if (_engine == "sqlite")
            {
                File.Delete(Path.Combine(Path.GetTempPath(), _name + ".db"));
            }
        }

        if (_mysql is not null)
        {
            await _mysql.DisposeAsync();
        }

        if (_postgres is not null)
        {
            await _postgres.DisposeAsync();
        }
    }

    internal static async Task<GraphBenchmarkDatabase> OpenAsync(
        string engine,
        Action<ModelBuilder> configure,
        CancellationToken cancellationToken
    )
    {
        ValidateEngine(engine);
        var database = new GraphBenchmarkDatabase(engine, configure);

        try
        {
            if (!database.IsSqlite)
            {
                // WHY: Both engine branches must inherit the same explicitly configured readiness policy.
                MariaDbGraphServer.ConfigureWaitPolicy();
            }

            if (database.IsSqlite)
            {
                _ = ProviderTarget.Resolve(engine);
                database._connection = engine == "sqlite-memory"
                    ? "Data Source=:memory:"
                    : "Data Source=" + Path.Combine(Path.GetTempPath(), database._name + ".db");

                database._sqlite = new SqliteConnection(database._connection);
                await database._sqlite.OpenAsync(cancellationToken);
            }
            else if (database.IsPostgres)
            {
                var target = ProviderTarget.Resolve(engine);
                var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
                GraphContainerPolicy.InitializeDocker();
                database._postgres = new ContainerBuilder(target.Image!)
                    .WithDockerEndpoint(GraphContainerPolicy.DockerEndpoint)
                    .WithCommand(GraphContainerPolicy.PostgresArguments)
                    .WithEnvironment("POSTGRES_USER", "graph")
                    .WithEnvironment("POSTGRES_PASSWORD", password)
                    .WithEnvironment("POSTGRES_DB", "graph_bootstrap")
                    .WithPortBinding(5432, true)
                    .WithCreateParameterModifier(parameters =>
                    {
                        GraphContainerPolicy.ConfigureMemory(parameters, GraphContainerPolicy.PostgresMemoryBytes);
                        Loopback(parameters.HostConfig?.PortBindings, "5432/tcp");
                    })
                    .WithWaitStrategy(
                        Wait
                            .ForUnixContainer()
                            .UntilMessageIsLogged("database system is ready to accept connections")
                            .UntilInternalTcpPortIsAvailable(5432))
                    .Build();

                await database._postgres.StartAsync(ct: cancellationToken);
                var connection = new NpgsqlConnectionStringBuilder
                {
                    Host = database._postgres.Hostname,
                    Port = database._postgres.GetMappedPublicPort(5432),
                    Username = "graph",
                    Password = password,
                    Database = "graph_bootstrap",
                    Pooling = false,
                    Timeout = 0,
                    CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds,
                };

                await using (var administration = new NpgsqlConnection(connection.ConnectionString))
                {
                    await administration.OpenAsync(cancellationToken);
                    await using var command = new NpgsqlCommand(
                        $$"""
                        CREATE DATABASE "{{database._name}}"
                        """,
                        administration);

                    command.CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds;
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                connection.Database = database._name;
                database._connection = connection.ConnectionString;
            }
            else
            {
                database._mysql = await MariaDbGraphServer.StartAsync(MariaDbTarget.Resolve(engine), cancellationToken);

                await using (var administration = await database._mysql.OpenAdministrationAsync(cancellationToken))
                await using (var command = administration.CreateCommand())
                {
                    command.CommandText = $$"""
                        CREATE DATABASE `{{database._name}}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci
                        """;

                    command.CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds;
                    await command.ExecuteNonQueryAsync(cancellationToken);
                }

                database._connection = database._mysql.ConnectionString(database._name, pooling: false, reset: true);
            }

            return database;
        }
        catch (Exception primary)
        {
            try
            {
                await database.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException("Benchmark setup and owned cleanup both failed.", primary, cleanup);
            }

            throw;
        }
    }

    private static void ValidateEngine(
        string engine
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(engine);

        if (engine.StartsWith("sqlserver", StringComparison.Ordinal))
        {
            throw new NotSupportedException(
                "Native SQL Server benchmark qualification requires a supported x64 environment.");
        }

        if (engine.StartsWith("postgres", StringComparison.Ordinal)
            || engine.StartsWith("sqlite", StringComparison.Ordinal))
        {
            _ = ProviderTarget.Resolve(engine);
        }
        else
        {
            _ = MariaDbTarget.Resolve(engine);
        }
    }

    /// <summary>Creates an ordinary Host context without test command observers or collectors.</summary>
    internal GraphBenchmarkContext CreateContext()
    {
        var options = new DbContextOptionsBuilder<GraphBenchmarkContext>();
        Configure(options);
        options.ReplaceService<IModelCacheKeyFactory, GraphBenchmarkModelCacheKey>();

        return ApplyCommandTimeout(
            new GraphBenchmarkContext(options.Options, _configure),
            GraphTestExecutionPolicy.CommandTimeoutSeconds);
    }

    /// <summary>Uses the actual shared native-study Host mapping instead of a second study implementation.</summary>
    internal NativeContext CreateNativeStudyContext()
    {
        if (!IsMySql)
        {
            throw new InvalidOperationException("The retained native dynamic study qualifies MySQL/MariaDB only.");
        }

        var options = new DbContextOptionsBuilder<NativeContext>();
        Configure(options);
        options.ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>();

        return ApplyCommandTimeout(
            new NativeContext(options.Options)
            {
                Configuration = NativeStudyModel.ConfigureScalar,
                EngineVersion = MariaDbTarget.Resolve(_engine)
                    .ServerVersion,
            },
            GraphTestExecutionPolicy.CommandTimeoutSeconds);
    }

    internal TContext CreateContext<TContext>(
        Func<DbContextOptions<TContext>, TContext> create
    )
        where TContext : DbContext
    {
        var options = new DbContextOptionsBuilder<TContext>();
        Configure(options);

        return ApplyCommandTimeout(create(options.Options), GraphTestExecutionPolicy.CommandTimeoutSeconds);
    }

    private void Configure(
        DbContextOptionsBuilder options
    ) => ConfigureOptions(
        options,
        _engine,
        _connection,
        _sqlite,
        GraphTestExecutionPolicy.CommandTimeoutSeconds);

    /// <summary>Configures native options without passing zero to Doka's positive-only builder.</summary>
    internal static void ConfigureOptions(
        DbContextOptionsBuilder options,
        string engine,
        string connection,
        SqliteConnection? sqlite,
        int commandTimeout
    )
    {
        ArgumentOutOfRangeException.ThrowIfNegative(commandTimeout);

        if (engine.StartsWith("postgres", StringComparison.Ordinal))
        {
            options.UseNpgsql(
                connection,
                native =>
                {
                    native.UseGraphs();

                    if (commandTimeout > 0)
                    {
                        native.CommandTimeout(commandTimeout);
                    }
                });
        }
        else if (engine.StartsWith("sqlite", StringComparison.Ordinal))
        {
            options.UseSqlite(
                sqlite ?? throw new ArgumentNullException(nameof(sqlite)),
                native =>
                {
                    native.UseGraphs();

                    if (commandTimeout > 0)
                    {
                        native.CommandTimeout(commandTimeout);
                    }
                });
        }
        else
        {
            options.UseMySql(
                connection,
                MariaDbTarget.Resolve(engine)
                    .NativeVersion,
                native =>
                {
                    native.UseGraphs();

                    if (commandTimeout > 0)
                    {
                        native.CommandTimeout(commandTimeout);
                    }
                });
        }
    }

    /// <summary>Applies the explicit policy through EF's public zero-aware runtime contract.</summary>
    internal static TContext ApplyCommandTimeout<TContext>(
        TContext context,
        int commandTimeout
    )
        where TContext : DbContext
    {
        ArgumentOutOfRangeException.ThrowIfNegative(commandTimeout);

        // WHY: Doka's integer options builder rejects zero; the inherited relational runtime
        // contract accepts it as unlimited. Apply it before setup or any measured native work.
        context.Database.SetCommandTimeout(commandTimeout);

        return context;
    }

    private static void Loopback(
        IDictionary<string, IList<PortBinding>>? ports,
        string port
    )
    {
        if (ports is null
            || !ports.TryGetValue(port, out var bindings))
        {
            throw new InvalidOperationException("The owned benchmark container did not publish its native port.");
        }

        // WHY: Update the existing indexed port-binding records without replacing their collection.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < bindings.Count; index++)
        {
            bindings[index].HostIP = "127.0.0.1";
        }
    }
}

/// <summary>Binds one benchmark-case model using the ordinary provider service path.</summary>
public sealed class GraphBenchmarkContext : DbContext
{
    private readonly Action<ModelBuilder> _configure;

    /// <summary>Creates a benchmark Host over its case-owned options and model configuration.</summary>
    public GraphBenchmarkContext(
        DbContextOptions<GraphBenchmarkContext> options,
        Action<ModelBuilder> configure
    )
        : base(options)
    {
        _configure = configure;
    }

    internal object ConfigurationIdentity => _configure;

    /// <inheritdoc />
    protected override void OnModelCreating(
        ModelBuilder modelBuilder
    )
    {
        _configure(modelBuilder);

        if (Database.ProviderName is "Doka.EntityFrameworkCore.MySql")
        {
            // WHY: These owned native fixtures use transactional InnoDB tables. Declare that
            // physical contract on each principal before Graph qualifies original/endpoint witnesses.
            foreach (var entity in modelBuilder.Model.GetEntityTypes())
            {
                var builder = entity.HasSharedClrType
                    ? modelBuilder.SharedTypeEntity(entity.Name, entity.ClrType)
                    : modelBuilder.Entity(entity.ClrType);

                builder.UseStorageEngine("InnoDB");
            }
        }
    }
}

/// <summary>Keeps intentional representation profiles distinct within an ordinary EF service root.</summary>
public sealed class GraphBenchmarkModelCacheKey : IModelCacheKeyFactory
{
    /// <inheritdoc />
    public object Create(
        DbContext context,
        bool designTime
    ) => context is GraphBenchmarkContext graph
        ? (context.GetType(), graph.ConfigurationIdentity, designTime)
        : (context.GetType(), designTime);
}
