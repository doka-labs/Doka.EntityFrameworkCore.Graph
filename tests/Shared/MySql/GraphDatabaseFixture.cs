namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Shares owned servers across the assembly while every native case receives its own database.</summary>
public sealed class GraphDatabaseFixture : IAsyncLifetime, INotifyTestAssemblyLifecycle
{
    private readonly MariaDbTarget[]? _configuredTargets;
    private readonly ConcurrentDictionary<string, NativeDatabase> _databases = new(StringComparer.Ordinal);

    private readonly ConcurrentDictionary<string, Lazy<Task<MariaDbGraphServer>>> _servers = new(
        StringComparer.Ordinal);

    private readonly NativeServiceProviderOwner _serviceProviders = new();
    private int _disposed;

    private CancellationTokenSource? _lifetimeCancellation;
    private CancellationToken _lifetimeToken;
    private Dictionary<string, MariaDbTarget>? _targets;

    /// <summary>Uses the ordinary runner-selected native catalog.</summary>
    public GraphDatabaseFixture() { }

    /// <summary>Captures explicit catalog targets for another test assembly's independent fixture lifetime.</summary>
    internal GraphDatabaseFixture(
        IReadOnlyList<string> targetAliases
    )
    {
        var targets = new MariaDbTarget[targetAliases.Count];

        // WHY: Resolve and copy the caller's ordered selection once; later caller mutations cannot change admission.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < targetAliases.Count; index++)
        {
            targets[index] = MariaDbTarget.Resolve(targetAliases[index]);
        }

        _configuredTargets = targets;
    }

    /// <inheritdoc />
    public ValueTask InitializeAsync()
    {
        MariaDbGraphServer.ConfigureWaitPolicy();
        var selected = _configuredTargets ?? MariaDbTarget.Selected();

        _targets = selected
            .ToDictionary(target => target.Alias, StringComparer.Ordinal);

        return ValueTask.CompletedTask;
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        // WHY: Pending shared startup ends with its owner even if every waiting case has canceled.
        if (_lifetimeCancellation is { } lifetimeCancellation)
        {
            await lifetimeCancellation.CancelAsync();
        }

        List<Exception> failures = [];

        foreach (var database in _databases.Values.ToArray())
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

        // WHY: Compatible roots span isolated databases, and must outlive every database's contexts.
        try
        {
            await _serviceProviders.DisposeAsync();
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        foreach (var pending in _servers.Values.Where(server => server.IsValueCreated))
        {
            MariaDbGraphServer server;

            try
            {
                server = await pending.Value;
            }
            catch
            {
                // WHY: StartAsync already attempted partial cleanup and reported both failures to its caller.
                // Joining that failed startup is not another disposal failure of a successfully acquired server.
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
            throw new AggregateException("Owned native fixture cleanup failed.", failures);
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

    internal async Task<NativeDatabase> CreateDatabaseAsync(
        string targetName,
        Action<ModelBuilder>? configure,
        bool hostFilters,
        bool accessRuleFilter,
        CancellationToken cancellationToken
    )
    {
        var database = await ClaimDatabaseAsync(
            targetName,
            configure ?? NativeGraphDefinitions.ConfigureScalar,
            hostFilters,
            accessRuleFilter,
            false,
            cancellationToken);

        try
        {
            await using var context = database.CreateContext();
            await context.Database.EnsureCreatedAsync(cancellationToken);
            database.SchemaCommands = database.Probe.Commands;

            return database;
        }
        catch (Exception original)
        {
            try
            {
                await database.DisposeAsync();
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(
                    "Native schema setup and owned database cleanup failed.",
                    original,
                    cleanup);
            }

            throw;
        }
    }

    /// <summary>Claims an empty database without preinstalling provider extensions or creating a host model.</summary>
    internal Task<NativeDatabase> CreateEmptyDatabaseAsync(
        string targetName,
        CancellationToken cancellationToken
    ) => ClaimDatabaseAsync(targetName, NativeGraphDefinitions.ConfigureScalar, false, false, false, cancellationToken);

    /// <summary>Shares a server with native default foreign keys across the SQL-layer cases.</summary>
    internal Task<NativeDatabase> CreateSqlLayerDatabaseAsync(
        string targetName,
        CancellationToken cancellationToken
    ) => ClaimDatabaseAsync(targetName, NativeGraphDefinitions.ConfigureScalar, false, false, true, cancellationToken);

    /// <summary>Keeps one unconditional creation and registration authority for both host schema paths.</summary>
    private async Task<NativeDatabase> ClaimDatabaseAsync(
        string targetName,
        Action<ModelBuilder> configure,
        bool hostFilters,
        bool accessRuleFilter,
        bool sqlLayer,
        CancellationToken cancellationToken
    )
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        var targets = _targets
            ?? throw new InvalidOperationException("The native test fixture has not initialized its target catalog.");

        if (!targets.TryGetValue(targetName, out var target))
        {
            throw new InvalidOperationException("The requested native profile is not selected for this test run.");
        }

        cancellationToken.ThrowIfCancellationRequested();

        // WHY: A canceled case stops waiting without canceling the assembly-owned shared startup.
        var server = await _servers
            .GetOrAdd(
                sqlLayer
                    ? targetName + ":sql"
                    : targetName,
                _ => new Lazy<Task<MariaDbGraphServer>>(
                    () => MariaDbGraphServer.StartAsync(
                        target,
                        !sqlLayer && target.HasSqlLayerForeignKeys,
                        _lifetimeToken),
                    LazyThreadSafetyMode.ExecutionAndPublication))
            .Value
            .WaitAsync(cancellationToken);

        var name = "dg_native_"
            + Guid
                .NewGuid()
                .ToString("N");

        await using (var connection = await server.OpenAdministrationAsync(cancellationToken))
        await using (var command = connection.CreateCommand())
        {
            // WHY: Unconditional CREATE success is the database ownership claim; existing databases are never adopted.
            command.CommandText = $$"""
                CREATE DATABASE `{{name}}` CHARACTER SET utf8mb4 COLLATE utf8mb4_unicode_ci
                """;

            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        var database = new NativeDatabase(
            server,
            name,
            configure,
            hostFilters,
            accessRuleFilter,
            RemoveDatabase,
            _serviceProviders);

        if (!_databases.TryAdd(name, database))
        {
            await database.DisposeAsync();
            throw new InvalidOperationException("A newly claimed native database collided with another fixture.");
        }

        return database;
    }

    private void RemoveDatabase(
        NativeDatabase database
    ) => ((ICollection<KeyValuePair<string, NativeDatabase>>)_databases)
        .Remove(new KeyValuePair<string, NativeDatabase>(database.Name, database));
}
