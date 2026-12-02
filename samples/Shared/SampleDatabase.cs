namespace Doka.Graph.Samples;

// WHY: Releasing it runs database I/O (dropping the sample database), which this code performs only through
// asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Owns a new isolated schema and, by default, its disposable MariaDB server.</summary>
internal sealed class SampleDatabase : IAsyncDisposable
{
    private readonly string _administration;
    private readonly MariaDbContainer? _container;
    private readonly string _name;
    private bool _created;

    private SampleDatabase(
        MariaDbContainer? container,
        string administration,
        string name,
        MySqlServerVersion version
    )
    {
        _container = container;
        _administration = administration;
        _name = name;
        Version = version;
        ConnectionString = new MySqlConnectionStringBuilder(administration) { Database = name }.ConnectionString;
    }

    internal string ConnectionString { get; }
    internal MySqlServerVersion Version { get; }

    /// <summary>Finishes owned cleanup independently of canceled demonstration work.</summary>
    public async ValueTask DisposeAsync()
    {
        try
        {
            if (_created && _container is null)
            {
                // WHY: Only our successfully created random schema is eligible, never a caller's database.
                await using var connection = new MySqlConnection(_administration);
                await connection.OpenAsync(CancellationToken.None);
                await using var command = connection.CreateCommand();
                command.CommandText = $"DROP DATABASE `{_name}`";
                await command.ExecuteNonQueryAsync(CancellationToken.None);
            }
        }
        finally
        {
            if (_container is not null)
            {
                await _container.DisposeAsync();
            }
        }
    }

    internal static async Task<SampleDatabase> StartAsync(
        CancellationToken cancellationToken
    )
    {
        var external = Environment.GetEnvironmentVariable("DOKA_GRAPH_SAMPLE_CONNECTION");
        var container = string.IsNullOrWhiteSpace(external)
            ? CreateContainer()
            : null;

        SampleDatabase? database = null;

        try
        {
            if (container is not null)
            {
                await container.StartAsync(cancellationToken);
                external = container.GetConnectionString();
            }

            // WHY: Never use the externally supplied database as the demo's schema or cleanup target.
            var administration = new MySqlConnectionStringBuilder(
                external ?? throw new InvalidOperationException("The sample has no database connection."))
            {
                Database = "mysql",
                Pooling = false,
                DefaultCommandTimeout = 0,
                ConnectionTimeout = 0,
            };

            var name = "doka_graph_sample_"
                + Guid
                    .NewGuid()
                    .ToString("N");

            await using var connection = new MySqlConnection(administration.ConnectionString);
            await connection.OpenAsync(cancellationToken);
            await using var command = connection.CreateCommand();
            command.CommandText = "SELECT VERSION()";
            var version = await command.ExecuteScalarAsync(cancellationToken) as string
                ?? throw new InvalidOperationException("The database returned no server version.");

            database = new SampleDatabase(
                container,
                administration.ConnectionString,
                name,
                MySqlServerVersion.Parse(version));

            command.CommandText = $"CREATE DATABASE `{name}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci";
            cancellationToken.ThrowIfCancellationRequested();

            // WHY: Finish schema acquisition and record ownership before observing cancellation again.
            await command.ExecuteNonQueryAsync(CancellationToken.None);
            database._created = true;
            cancellationToken.ThrowIfCancellationRequested();
            Console.WriteLine($"MariaDB/MySQL {version}; database {name}.");

            return database;
        }
        catch (Exception original)
        {
            try
            {
                if (database is not null)
                {
                    await database.DisposeAsync();
                }
                else if (container is not null)
                {
                    await container.DisposeAsync();
                }
            }
            catch (Exception cleanup)
            {
                throw new AggregateException("Sample startup and owned cleanup both failed.", original, cleanup);
            }

            throw;
        }
    }

    private static MariaDbContainer CreateContainer()
    {
        Console.WriteLine("Starting an isolated MariaDB 12.3 container...");

        // WHY: Interactive runs have no hidden readiness deadline; Ctrl+C cancels startup instead.
        TestcontainersSettings.WaitStrategyTimeout = Timeout.InfiniteTimeSpan;
        GraphContainerPolicy.InitializeDocker();
        return new MariaDbBuilder(GraphDatabaseImages.Resolve("mariadb123"))
            .WithDockerEndpoint(GraphContainerPolicy.DockerEndpoint)
            .WithCommand(GraphContainerPolicy.MySqlArguments(mariaDb: true))
            .WithEnvironment("MALLOC_ARENA_MAX", GraphContainerPolicy.NativeAllocatorArenaLimit)
            .WithDatabase("sample_bootstrap")
            .WithUsername("root")
            .WithPassword(Convert.ToHexString(RandomNumberGenerator.GetBytes(32)))
            .WithLabel("io.doka.graph.sample", "interactive")
            .WithCreateParameterModifier(parameters =>
            {
                GraphContainerPolicy.ConfigureMemory(parameters, GraphContainerPolicy.NativeMemoryBytes);
                GraphContainerPolicy.ConfigureNativeLimits(parameters);
                var ports = parameters.HostConfig?.PortBindings
                    ?? throw new InvalidOperationException("The sample database port was not published.");

                var bindings = ports["3306/tcp"];

                // WHY: Update the existing indexed binding records before publishing this owned server.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < bindings.Count; index++)
                {
                    bindings[index].HostIP = "127.0.0.1";
                }
            })
            .Build();
    }
}
