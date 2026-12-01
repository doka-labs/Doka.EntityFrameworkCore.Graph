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

        List<Exception> failures = [];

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
