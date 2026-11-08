using Doka.Graph.Providers.Tests;
using Doka.Graph.Testing;
using Doka.Graph.Testing.Containers;
using DotNet.Testcontainers.Configurations;
using Xunit.Sdk;
using Xunit.v3;

[assembly: AssemblyFixture(typeof(ProviderDatabaseFixture))]
[assembly: Parallelization(
    Mode = ParallelMode.All,
    Algorithm = ParallelAlgorithm.Conservative)]

namespace Doka.Graph.Providers.Tests;

/// <summary>
/// Owns native servers at assembly scope and allocates an independent database per public contract case.
/// </summary>
public sealed class ProviderDatabaseFixture : IAsyncLifetime, INotifyTestAssemblyLifecycle
{
    private readonly ConcurrentDictionary<string, ProviderDatabase> _databases = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Lazy<Task<ProviderServer>>> _servers = new(StringComparer.Ordinal);

    private CancellationTokenSource? _lifetimeCancellation;
    private CancellationToken _lifetimeToken;

    /// <inheritdoc />
    public ValueTask InitializeAsync()
    {
        // WHY: Configure defaults before parallel builders capture their module readiness strategies.
        TestcontainersSettings.WaitStrategyTimeout =
            GraphTestExecutionPolicy.ContainerWaitTimeout;

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // WHY: Pending shared startup ends with its owner even if every waiting case has canceled.
        _lifetimeCancellation?.Cancel();
        var failures = new List<Exception>();

        foreach (var database in _databases.Values)
        {
            try
            {
                await database.DisposeAsync();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        foreach (var lazy in _servers.Values.Where(value => value.IsValueCreated))
        {
            ProviderServer server;

            try
            {
                server = await lazy.Value;
            }
            catch
            {
                // WHY: Failed startup already owns and reports partial container cleanup.
                continue;
            }

            try
            {
                await server.Container.DisposeAsync();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        _lifetimeCancellation?.Dispose();

        if (failures.Count != 0)
        {
            throw new AggregateException("Native provider fixture cleanup failed.", failures);
        }
    }

    void INotifyTestAssemblyLifecycle.OnTestAssemblyStarting(
        IXunitTestAssembly testAssembly
    )
    {
        // WHY: xUnit replaces and disposes its initialization context before running cases.
        // Capture the live assembly-running token so cancellation still reaches shared startup.
        _lifetimeCancellation = CancellationTokenSource.CreateLinkedTokenSource(
            TestContext.Current.CancellationToken);

        _lifetimeToken = _lifetimeCancellation.Token;
    }

    void INotifyTestAssemblyLifecycle.OnTestAssemblyFinished(
        IXunitTestAssembly testAssembly
    ) { }

    internal async Task<ProviderDatabase> CreateAsync(
        string alias,
        CancellationToken cancellationToken,
        bool initializeSchema = true
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: Discovery owns selection; fixed engine-specific controls can request a known catalog
        // target independently. Reapplying selection here breaks those controls in provider-only lanes.
        var target = ProviderTarget.Resolve(alias);

        var name = "dg_provider_"
            + Guid
                .NewGuid()
                .ToString("N");

        ProviderDatabase database;

        if (target.IsSqlite)
        {
            database = await ProviderDatabase.CreateSqliteAsync(target, name, cancellationToken);
        }
        else
        {
            // WHY: Shared startup belongs to the assembly; each case only cancels its own wait.
            var server = await _servers
                .GetOrAdd(
                    target.Image!,
                    _ => new Lazy<Task<ProviderServer>>(
                        () => StartAsync(target, _lifetimeToken),
                        LazyThreadSafetyMode.ExecutionAndPublication))
                .Value
                .WaitAsync(cancellationToken);

            database = await ProviderDatabase.CreateServerAsync(target, server, name, cancellationToken);
        }

        if (!_databases.TryAdd(name, database))
        {
            await database.DisposeAsync();
            throw new InvalidOperationException("The newly allocated native database identity collided.");
        }

        try
        {
            if (initializeSchema)
            {
                await using var context = database.CreateContext();
                await context.Database.EnsureCreatedAsync(cancellationToken);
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
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    private static async Task<ProviderServer> StartAsync(
        ProviderTarget target,
        CancellationToken cancellationToken
    )
    {
        if (target.IsSqlServer
            && RuntimeInformation.OSArchitecture is not Architecture.X64)
        {
            throw new InvalidOperationException(
                "Native SQL Server qualification requires an x64 container host; ARM emulation is not qualification.");
        }

        var password = "Graph_"
            + Guid
                .NewGuid()
                .ToString("N")
            + "!aA1";

        GraphContainerPolicy.InitializeDocker();
        var builder = new ContainerBuilder(target.Image!)
            .WithDockerEndpoint(GraphContainerPolicy.DockerEndpoint);

        if (target.IsPostgres)
        {
            builder = builder
                .WithEnvironment("POSTGRES_USER", "graph_admin")
                .WithEnvironment("POSTGRES_PASSWORD", password)
                .WithEnvironment("POSTGRES_DB", "postgres")

                // WHY: Real generated coverage queries exceed PostgreSQL's 1kB activity-text
                // default. Retaining their full text enables test-only EXPLAIN diagnosis without
                // changing command timeouts, query semantics or product instrumentation.
                .WithCommand(GraphContainerPolicy.PostgresArguments)
                .WithPortBinding(5432, true)
                .WithWaitStrategy(
                    Wait
                        .ForUnixContainer()
                        .UntilCommandIsCompleted(
                            "pg_isready",
                            "-h",
                            "127.0.0.1",
                            "-U",
                            "graph_admin",
                            "-d",
                            "postgres"));
        }
        else
        {
            builder = builder
                .WithEnvironment("ACCEPT_EULA", "Y")
                .WithEnvironment("MSSQL_SA_PASSWORD", password)
                .WithEnvironment("MSSQL_MEMORY_LIMIT_MB", "2048")
                .WithPortBinding(1433, true)
                .WithWaitStrategy(
                    Wait
                        .ForUnixContainer()
                        .UntilMessageIsLogged(
                            "SQL Server is now ready for client connections"));
        }

        var port = target.IsPostgres
            ? "5432/tcp"
            : "1433/tcp";

        var container = builder
            .WithCreateParameterModifier(parameters =>
            {
                GraphContainerPolicy.ConfigureMemory(
                    parameters,
                    target.IsSqlServer
                        ? GraphContainerPolicy.SqlServerMemoryBytes
                        : GraphContainerPolicy.PostgresMemoryBytes);

                var bindings = parameters.HostConfig?.PortBindings
                    ?? throw new InvalidOperationException("The native server port was not published.");

                var portBindings = bindings[port];

                // WHY: Keep the native binding list indexed while updating only each existing binding's HostIP.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < portBindings.Count; index++)
                {
                    var binding = portBindings[index];

                    binding.HostIP = "127.0.0.1";
                }
            })
            .Build();

        try
        {
            await container.StartAsync(cancellationToken);
            var administration = target.IsPostgres
                ? new NpgsqlConnectionStringBuilder
                {
                    Host = container.Hostname,
                    Port = container.GetMappedPublicPort(5432),
                    Database = "postgres",
                    Username = "graph_admin",
                    Password = password,
                    Pooling = false,
                    CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds,
                    Timeout = 0,
                }.ConnectionString
                : new SqlConnectionStringBuilder
                {
                    DataSource = container.Hostname + "," + container.GetMappedPublicPort(1433),
                    InitialCatalog = "master",
                    UserID = "sa",
                    Password = password,
                    TrustServerCertificate = true,
                    Pooling = false,
                    MultipleActiveResultSets = false,
                    CommandTimeout = GraphTestExecutionPolicy.CommandTimeoutSeconds,
                    ConnectTimeout = 0,
                }.ConnectionString;

            return new ProviderServer(container, administration);
        }
        catch (Exception primary)
        {
            try
            {
                await container.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }
}

internal sealed record ProviderServer(
    IContainer Container,
    string Administration
);
