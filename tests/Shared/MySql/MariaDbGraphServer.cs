using Version = System.Version;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

// WHY: Releasing it removes the database container, which Testcontainers exposes only as DisposeAsync.
/// <summary>Owns one assembly-shared native MySQL/MariaDB container and its observed server facts.</summary>
internal sealed class MariaDbGraphServer : IAsyncDisposable
{
    private readonly IContainer _container;
    private readonly string _password;
    private int _disposed;

    private MariaDbGraphServer(
        MariaDbTarget target,
        IContainer container,
        string password
    )
    {
        Target = target;
        _container = container;
        _password = password;
    }

    internal MariaDbTarget Target { get; }
    internal NativeServerFacts Facts { get; private set; } = null!;

    /// <summary>Coordinates the shared InnoDB diagnostic cache independently of data operations.</summary>
    internal SemaphoreSlim NativeLockObservationGate { get; } = new(1, 1);

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            try
            {
                await _container.DisposeAsync();
            }
            finally
            {
                NativeLockObservationGate.Dispose();
            }
        }
    }

    /// <summary>Configures readiness once before this assembly can construct parallel server builders.</summary>
    internal static void ConfigureWaitPolicy()
    {
        // WHY: Preserve the module's authenticated readiness check; replacing its wait strategy would omit it.
        TestcontainersSettings.WaitStrategyTimeout = GraphTestExecutionPolicy.ContainerWaitTimeout;
    }

    internal static Task<MariaDbGraphServer> StartAsync(
        MariaDbTarget target,
        CancellationToken cancellationToken
    ) => StartAsync(target, target.HasSqlLayerForeignKeys, cancellationToken);

    /// <summary>Starts a server whose InnoDB foreign key handling is selected explicitly on MySQL 9.6 and later.</summary>
    internal static async Task<MariaDbGraphServer> StartAsync(
        MariaDbTarget target,
        bool nativeForeignKeys,
        CancellationToken cancellationToken
    )
    {
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var owner = Guid
            .NewGuid()
            .ToString("N");

        GraphContainerPolicy.InitializeDocker();

        // WHY: Keep the existing MariaDB module and its native readiness. MySQL uses the
        // already approved generic Testcontainers core rather than another module dependency.
        var container = target.IsMariaDb
            ? new MariaDbBuilder(target.Image)
                .WithDockerEndpoint(GraphContainerPolicy.DockerEndpoint)
                .WithCommand(GraphContainerPolicy.MySqlArguments(mariaDb: true))
                .WithEnvironment("MALLOC_ARENA_MAX", GraphContainerPolicy.NativeAllocatorArenaLimit)
                .WithDatabase("graph_bootstrap")
                .WithUsername("root")
                .WithPassword(password)
                .WithLabel("io.doka.graph.native.suite", "structural")
                .WithLabel("io.doka.graph.native.owner", owner)
                .WithCreateParameterModifier(parameters =>
                {
                    GraphContainerPolicy.ConfigureMemory(parameters, GraphContainerPolicy.NativeMemoryBytes);
                    GraphContainerPolicy.ConfigureNativeLimits(parameters);
                    RestrictLoopback(parameters.HostConfig?.PortBindings);
                })
                .Build()
            : new ContainerBuilder(target.Image)
                .WithDockerEndpoint(GraphContainerPolicy.DockerEndpoint)
                .WithCommand(
                    GraphContainerPolicy.MySqlArguments(
                        mariaDb: false,
                        nativeForeignKeys && target.HasSqlLayerForeignKeys))
                .WithEnvironment("MALLOC_ARENA_MAX", GraphContainerPolicy.NativeAllocatorArenaLimit)
                .WithEnvironment("MYSQL_DATABASE", "graph_bootstrap")
                .WithEnvironment("MYSQL_ROOT_PASSWORD", password)
                .WithEnvironment("MYSQL_ROOT_HOST", "%")
                .WithPortBinding(3306, true)
                .WithLabel("io.doka.graph.native.suite", "structural")
                .WithLabel("io.doka.graph.native.owner", owner)
                .WithCreateParameterModifier(parameters =>
                {
                    GraphContainerPolicy.ConfigureMemory(parameters, GraphContainerPolicy.NativeMemoryBytes);
                    GraphContainerPolicy.ConfigureNativeLimits(parameters);
                    RestrictLoopback(parameters.HostConfig?.PortBindings);
                })
                .WithWaitStrategy(
                    Wait
                        .ForUnixContainer()
                        .UntilMessageIsLogged("port: 3306")
                        .UntilInternalTcpPortIsAvailable(3306))
                .Build();

        var server = new MariaDbGraphServer(target, container, password);
        using var startup = GraphTestExecutionPolicy.CreateWatchdog(cancellationToken);

        try
        {
            // WHY: Native readiness precedes authenticated version/fact checks. Testcontainers owns
            // random ports and Resource Reaper cleanup for both server families.
            await container.StartAsync(startup.Token);
            server.Facts = await server.ReadFactsAsync(startup.Token);

            return server;
        }
        catch (Exception original)
        {
            try
            {
                await server.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException("Native server startup and owned cleanup both failed.", original, cleanup);
            }

            throw;
        }
    }

    /// <summary>Preserves random native ports while restricting their published interface to local callers.</summary>
    private static void RestrictLoopback(
        IDictionary<string, IList<PortBinding>>? ports
    )
    {
        if (ports is null
            || !ports.TryGetValue("3306/tcp", out var bindings)
            || bindings.Count == 0)
        {
            throw new InvalidOperationException("The native fixture did not publish its database port.");
        }

        // WHY: Update the existing indexed bindings in place without replacing the native port configuration.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < bindings.Count; index++)
        {
            bindings[index].HostIP = "127.0.0.1";
        }
    }

    // WHY: Normal correctness cases have no implicit fixture stopwatch. Operators may configure
    // command limits explicitly; cancellation and native timeout-behavior cases retain their own contracts.
    internal string ConnectionString(
        string database,
        bool pooling,
        bool reset
    ) => new MySqlConnectionStringBuilder
    {
        Server = _container.Hostname,
        Port = _container.GetMappedPublicPort(3306),
        UserID = "root",
        Password = _password,
        Database = database,
        Pooling = pooling,
        ConnectionReset = reset,
        DefaultCommandTimeout = (uint)GraphTestExecutionPolicy.CommandTimeoutSeconds,
        ConnectionTimeout = 0,
        AllowUserVariables = true,
        SslMode = MySqlSslMode.None,

        // WHY: This freshly owned loopback fixture uses MySQL's caching_sha2_password without TLS.
        // The production provider's authentication and TLS settings are not changed by the tests.
        AllowPublicKeyRetrieval = !Target.IsMariaDb,
    }.ConnectionString;

    internal async Task<MySqlConnection> OpenAdministrationAsync(
        CancellationToken cancellationToken
    )
    {
        var connection = new MySqlConnection(ConnectionString("mysql", pooling: false, reset: true));

        try
        {
            await connection.OpenAsync(cancellationToken);

            return connection;
        }
        catch
        {
            await connection.DisposeAsync();

            throw;
        }
    }

    /// <summary>Reports whether a schema directory holds only trigger backups that the server left behind.</summary>
    /// <remarks>
    /// MariaDB 12.3.4 can keep the backup file "table.TRG-" of a concurrent CREATE TRIGGER, and DROP DATABASE then
    /// cannot remove the directory. Plain SQL without Graph reproduces it in about 0.5 % of parallel runs.
    /// </remarks>
    internal async Task<bool> HasOnlyTriggerBackupsAsync(
        string database
    )
    {
        if (!Target.IsMariaDb
            || Target.ServerVersion != new Version(12, 3, 4))
        {
            return false;
        }

        var listing = await _container.ExecAsync(["ls", "-A", $"/var/lib/mysql/{database}"], CancellationToken.None);
        var files = listing.Stdout.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

        return listing.ExitCode == 0
            && files.Length != 0
            && files.All(file => file.EndsWith(".TRG-", StringComparison.Ordinal));
    }

    /// <summary>Preserves server evidence before teardown, independently of canceled test operations.</summary>
    internal Task<AggregateException> CaptureCleanupFailureAsync(
        IReadOnlyList<Exception> failures
    )
    {
        var directory = Path.Combine(
            AppContext.BaseDirectory,
            "TestResults",
            "container-cleanup",
            Target.Alias,
            _container.Id,
            Guid
                .NewGuid()
                .ToString("N"));

        // WHY: Capture runs only after a cleanup failure; successful tests do no extra Docker or file I/O.
        return NativeCleanupDiagnostics.CaptureAsync(
            failures,
            directory,
            _password,
            () => _container.GetLogsAsync(timestampsEnabled: true, ct: CancellationToken.None));
    }

    private async Task<NativeServerFacts> ReadFactsAsync(
        CancellationToken cancellationToken
    )
    {
        await using var connection = await OpenAdministrationAsync(cancellationToken);
        await using var command = connection.CreateCommand();

        // WHY: MariaDB 12 exposes read_only as an enum; preserve its actual mode across older boolean servers too.
        command.CommandText = $$"""
            SELECT VERSION(), @@innodb_page_size, @@innodb_default_row_format,
                @@character_set_server, @@collation_server,
                {{(Target.IsMariaDb ? "@@session.tx_isolation" : "@@session.transaction_isolation")}},
                @@session.sql_mode, CAST(@@global.read_only AS CHAR),
                @@global.connect_timeout, @@session.innodb_lock_wait_timeout, @@session.lock_wait_timeout,
                @@session.net_read_timeout, @@session.net_write_timeout, @@global.innodb_buffer_pool_size,
                @@global.innodb_log_buffer_size, @@global.max_connections,
                @@global.table_open_cache, @@global.table_definition_cache, @@global.open_files_limit
            """;

        await using var reader = await command.ExecuteReaderAsync(cancellationToken);

        if (!await reader.ReadAsync(cancellationToken))
        {
            throw new InvalidOperationException("The native target returned no server facts.");
        }

        var version = reader.GetString(0);

        if (!Version.TryParse(
                version
                    .Split('-')[0],
                out var actual)
            || actual != Target.ServerVersion
            || version.Contains("MariaDB", StringComparison.OrdinalIgnoreCase) != Target.IsMariaDb)
        {
            throw new InvalidOperationException("The native container started a different engine/version.");
        }

        GraphContainerPolicy.ValidateMySqlFacts(
            Target.IsMariaDb,
            Enumerable
                .Range(8, 11)
                .Select(reader.GetInt64)
                .ToArray());

        return new NativeServerFacts(
            version,
            reader.GetInt32(1),
            reader.GetString(2),
            reader.GetString(3),
            reader.GetString(4),
            reader.GetString(5),
            reader.GetString(6),
            reader.GetString(7));
    }
}
