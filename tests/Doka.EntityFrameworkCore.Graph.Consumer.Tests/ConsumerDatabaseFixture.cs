namespace Doka.Graph.Consumer.Tests;

/// <summary>Shares pinned servers while isolating every public consumer case in its own database.</summary>
public sealed class ConsumerDatabaseFixture : IAsyncLifetime, INotifyTestAssemblyLifecycle
{
    private readonly ConcurrentDictionary<string, Lazy<Task<MariaDbGraphServer>>>
        _servers = new(StringComparer.Ordinal);

    private CancellationTokenSource? _lifetimeCancellation;
    private CancellationToken _lifetimeToken;

    /// <inheritdoc />
    public ValueTask InitializeAsync()
    {
        MariaDbGraphServer.ConfigureWaitPolicy();

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        // WHY: Pending shared startup ends with its owner even if every waiting case has canceled.
        if (_lifetimeCancellation is { } lifetimeCancellation)
        {
            await lifetimeCancellation.CancelAsync();
        }

        var failures = new List<Exception>();

        foreach (var pending in _servers.Values.Where(value => value.IsValueCreated))
        {
            MariaDbGraphServer server;

            try
            {
                server = await pending.Value;
            }
            catch
            {
                // WHY: Startup already cleaned its partial resource; continue draining acquired servers.
                continue;
            }

            try
            {
                await server.DisposeAsync();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        _lifetimeCancellation?.Dispose();

        if (failures.Count != 0)
        {
            throw new AggregateException("Owned consumer fixture cleanup failed.", failures);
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

    internal async Task<ConsumerDatabase> CreateAsync(
        string alias,
        CancellationToken cancellationToken,
        bool initializeScim = true
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        var target = MariaDbTarget
            .Selected()
            .Single(item => item.Alias == alias);

        // WHY: Shared startup belongs to the assembly; each case only cancels its own wait.
        var server = await _servers
            .GetOrAdd(
                alias,
                _ => new Lazy<Task<MariaDbGraphServer>>(
                    () => MariaDbGraphServer.StartAsync(target, _lifetimeToken),
                    LazyThreadSafetyMode.ExecutionAndPublication))
            .Value
            .WaitAsync(cancellationToken);

        var name = "dg_consumer_"
            + Guid
                .NewGuid()
                .ToString("N");

        var connectionString = server.ConnectionString(name, pooling: false, reset: true);
        var administration = server.ConnectionString("mysql", pooling: false, reset: true);
        await using var admin = await server.OpenAdministrationAsync(cancellationToken);
        await using var command = admin.CreateCommand();
        command.CommandText = $$"""CREATE DATABASE `{{name}}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci""";
        await command.ExecuteNonQueryAsync(cancellationToken);
        var database = new ConsumerDatabase(connectionString, administration, name, target.NativeVersion);

        try
        {
            if (initializeScim)
            {
                await using var context = database.CreateContext();
                await context.Database.EnsureCreatedAsync(cancellationToken);
            }

            return database;
        }
        catch
        {
            await database.DisposeAsync();

            throw;
        }
    }
}

/// <summary>Owns one fixture-created schema; all contexts must be disposed before its database.</summary>
internal sealed class ConsumerDatabase
    : IAsyncDisposable
{
    private readonly string _administration;
    private readonly string _connectionString;
    private readonly string _name;
    private readonly MySqlServerVersion _version;

    public ConsumerDatabase(
        string connectionString,
        string administration,
        string name,
        MySqlServerVersion version
    )
    {
        _connectionString = connectionString;
        _administration = administration;
        _name = name;
        _version = version;
    }

    /// <summary>Gets this case's isolated connection string without allocating another context.</summary>
    internal string ConnectionString => _connectionString;

    /// <summary>Gets the actual server version selected by the shared engine fixture.</summary>
    internal MySqlServerVersion Version => _version;

    public async ValueTask DisposeAsync()
    {
        await using var connection = new MySqlConnection(_administration);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();

        // WHY: Only the freshly created, fixture-generated name is eligible for this cleanup.
        command.CommandText = $$"""DROP DATABASE `{{_name}}`""";
        await command.ExecuteNonQueryAsync();
    }

    internal ScimGraphContext CreateContext() => new(
        new DbContextOptionsBuilder<ScimGraphContext>()
            .UseMySql(_connectionString, _version, provider => provider.UseGraphs())
            .Options);

    internal TContext CreateContext<TContext>(
        Func<DbContextOptions<TContext>, TContext> factory
    )
        where TContext : DbContext => factory(
        new DbContextOptionsBuilder<TContext>()
            .UseMySql(_connectionString, _version, provider => provider.UseGraphs())
            .Options);
}
