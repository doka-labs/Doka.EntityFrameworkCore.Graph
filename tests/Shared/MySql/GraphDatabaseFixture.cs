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
        var selected = _configuredTargets is { } configured
            ? configured
            : MariaDbTarget.Selected();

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

        var failures = new List<Exception>();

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
    ) => ClaimDatabaseAsync(targetName, NativeGraphDefinitions.ConfigureScalar, false, false, cancellationToken);

    /// <summary>Keeps one unconditional creation and registration authority for both host schema paths.</summary>
    private async Task<NativeDatabase> ClaimDatabaseAsync(
        string targetName,
        Action<ModelBuilder> configure,
        bool hostFilters,
        bool accessRuleFilter,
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
                targetName,
                _ => new Lazy<Task<MariaDbGraphServer>>(
                    () => MariaDbGraphServer.StartAsync(target, _lifetimeToken),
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

/// <summary>Owns one database and only the contexts and connection pools created for that unique database.</summary>
internal sealed class NativeDatabase : IAsyncDisposable
{
    private readonly bool _accessRuleFilter;
    private readonly Action<ModelBuilder> _configure;
    private readonly List<DbContext> _contexts = [];
    private readonly Lock _gate = new();
    private readonly bool _hostFilters;
    private readonly HashSet<string> _pools = new(StringComparer.Ordinal);
    private readonly Action<NativeDatabase> _removed;
    private readonly MariaDbGraphServer _server;
    private readonly NativeServiceProviderOwner _serviceProviders;
    private int _disposed;

    internal NativeDatabase(
        MariaDbGraphServer server,
        string name,
        Action<ModelBuilder> configure,
        bool hostFilters,
        bool accessRuleFilter,
        Action<NativeDatabase> removed,
        NativeServiceProviderOwner serviceProviders
    )
    {
        _server = server;
        Name = name;
        _configure = configure;
        _hostFilters = hostFilters;
        _accessRuleFilter = accessRuleFilter;
        _removed = removed;
        _serviceProviders = serviceProviders;
    }

    internal string Name { get; }
    internal MariaDbTarget Target => _server.Target;
    internal NativeServerFacts ServerFacts => _server.Facts;
    internal SemaphoreSlim NativeLockObservationGate => _server.NativeLockObservationGate;
    internal NativeCommandProbe Probe { get; } = new();
    internal IReadOnlyList<NativeCommandObservation> SchemaCommands { get; set; } = [];

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        DbContext[] contexts;
        string[] pools;

        lock (_gate)
        {
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            contexts = _contexts.ToArray();
            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            pools = _pools.ToArray();
        }

        var failures = new List<Exception>();

        foreach (var context in contexts)
        {
            try
            {
                await context.DisposeAsync();
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        foreach (var pool in pools)
        {
            try
            {
                await using var connection = new MySqlConnection(pool);

                // WHY: This pool key contains the freshly claimed database; no unrelated host pool is cleared.
                await MySqlConnection.ClearPoolAsync(connection, CancellationToken.None);
            }
            catch (Exception error)
            {
                failures.Add(error);
            }
        }

        try
        {
            await using var connection = await _server.OpenAdministrationAsync(CancellationToken.None);
            await using var command = connection.CreateCommand();
            command.CommandText = $$"""DROP DATABASE `{{Name}}`""";
            await command.ExecuteNonQueryAsync(CancellationToken.None);
            _removed(this);
        }
        catch (Exception error)
        {
            failures.Add(error);
        }

        if (failures.Count != 0)
        {
            // WHY: The shared server is still owned here; its logs disappear when assembly teardown removes it.
            throw await _server.CaptureCleanupFailureAsync(failures);
        }
    }

    internal NativeContext CreateContext(
        long tenant = 0,
        bool pooling = false,
        bool reset = true,
        Action<GraphOptionsBuilder>? graphOptions = null,
        IModel? model = null,
        IInterceptor? interceptor = null
    )
    {
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var builder = new DbContextOptionsBuilder<NativeContext>();
        ConfigureOptions(builder, pooling, reset, graphOptions, ownedServices: true);

        if (interceptor is not null and not ISingletonInterceptor)
        {
            builder.AddInterceptors(interceptor);
        }

        if (model is not null)
        {
            builder.UseModel(model);
        }

        // WHY: EF's explicit-root contract requires singleton interceptors in DI, while its immutable
        // options comparison still provides the exact native/Graph profile identity for root reuse.
        var profile = new DbContextOptionsBuilder<NativeContext>(builder.Options)
            .AddInterceptors(NativeCommandProbe.SharedMaterialization, NativeCommandProbe.SharedCompilation);

        if (interceptor is ISingletonInterceptor)
        {
            profile.AddInterceptors(interceptor);
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            builder.UseInternalServiceProvider(_serviceProviders.GetOrCreate(profile.Options));
            var context = new NativeContext(builder.Options)
            {
                Configuration = _configure,
                UseHostFilters = _hostFilters,
                UseAccessRuleFilter = _accessRuleFilter,
                TenantId = tenant,
                EngineVersion = Target.ServerVersion,
            };

            _contexts.Add(context);

            return context;
        }
    }

    /// <summary>Seeds one flat physical Host row using its actual scalar mappings, without claiming coverage.</summary>
    internal static async Task InsertMappedFixtureRowAsync(
        NativeContext context,
        object row,
        CancellationToken cancellationToken
    )
    {
        var entity = context.Model.FindEntityType(row.GetType())
            ?? throw new InvalidOperationException("The fixture row must have an actual mapped CLR entity type.");

        if (entity
                .GetTableMappings()
                .Count()
            != 1)
        {
            throw new InvalidOperationException("This fixture seed supports exactly one physical table.");
        }

        var values = new Dictionary<string, object?>();

        foreach (var property in entity.GetProperties())
        {
            var member = property.PropertyInfo
                ?? throw new InvalidOperationException("Fixture rows must explicitly supply every scalar property.");

            values.Add(property.Name, member.GetValue(row));
        }

        await InsertMappedFixtureValuesAsync(context, entity, values, cancellationToken);
    }

    /// <summary>Seeds explicit private-table oracle values and optionally returns its actual native identity.</summary>
    internal static async Task InsertMappedFixtureRowAsync(
        NativeContext context,
        string entityName,
        Dictionary<string, object> row,
        CancellationToken cancellationToken,
        string? generatedProperty = null
    )
    {
        var entity = context.Model.FindEntityType(entityName)!;

        // WHY: Missing values deliberately use the installed DDL defaults. No coverage or
        // generated identity is inferred from the test's insertion order.
        var values = row.ToDictionary(pair => pair.Key, pair => (object?)pair.Value, StringComparer.Ordinal);
        var generated = await InsertMappedFixtureValuesAsync(
            context,
            entity,
            values,
            cancellationToken,
            generatedProperty);

        if (generated is { } actual)
        {
            row.Add(generatedProperty!, actual);
        }
    }

    private static async Task<ulong?> InsertMappedFixtureValuesAsync(
        NativeContext context,
        IEntityType entity,
        IReadOnlyDictionary<string, object?> row,
        CancellationToken cancellationToken,
        string? generatedProperty = null
    )
    {
        var table = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
        var helper = context.GetService<ISqlGenerationHelper>();
        var columns = new List<string>();
        var values = new List<string>();
        ulong? generated = null;
        await context.Database.OpenConnectionAsync(cancellationToken);

        try
        {
            await using var command = context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = context.Database.CurrentTransaction?.GetDbTransaction();

            foreach (var (propertyName, value) in row)
            {
                var property = entity.FindProperty(propertyName)
                    ?? throw new InvalidOperationException("The fixture supplied an unmapped scalar property.");

                var column = property.GetColumnName(table)
                    ?? throw new InvalidOperationException("Every fixture scalar must belong to its physical table.");

                var name = "fixture" + values.Count.ToString(CultureInfo.InvariantCulture);
                columns.Add(helper.DelimitIdentifier(column));
                values.Add("@" + name);
                command.Parameters.Add(
                    property
                        .GetRelationalTypeMapping()
                        .CreateParameter(
                            command,
                            name,
                            value,
                            property.IsNullable));
            }

            // WHY: Initial/adversarial rows precede the independently constructed coverage oracle.
            // Ordinary EF saves intentionally cannot establish or alter that private relation.
            command.CommandText = $$"""
                INSERT INTO {{helper.DelimitIdentifier(table.Name, table.Schema)}} ({{string.Join(", ", columns)}})
                VALUES ({{string.Join(", ", values)}})
                """;

            if (await command.ExecuteNonQueryAsync(cancellationToken) != 1)
            {
                throw new InvalidOperationException("The fixture insert must persist exactly its supplied row.");
            }

            if (generatedProperty is not null)
            {
                var property = entity.FindProperty(generatedProperty)
                    ?? throw new InvalidOperationException("The fixture identity property must be mapped.");

                if (property.ClrType != typeof(ulong)
                    || property.ValueGenerated is not ValueGenerated.OnAdd)
                {
                    throw new InvalidOperationException(
                        "The fixture identity must be its declared unsigned native ID.");
                }

                command.Parameters.Clear();
                command.CommandText = "SELECT LAST_INSERT_ID()";
                generated = Convert.ToUInt64(
                    await command.ExecuteScalarAsync(cancellationToken),
                    CultureInfo.InvariantCulture);

                if (generated is 0)
                {
                    throw new InvalidOperationException("The native fixture did not generate its actual identity.");
                }
            }
        }
        finally
        {
            await context.Database.CloseConnectionAsync();
        }

        return generated;
    }

    /// <summary>Includes a custom host context in this same database owner's eventual cleanup.</summary>
    internal void TrackContext(
        DbContext context
    )
    {
        ArgumentNullException.ThrowIfNull(context);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);

        lock (_gate)
        {
            // WHY: Disposal can snapshot ownership while this registration is waiting for the gate.
            // Recheck under that same gate so a newly accepted context cannot escape its snapshot.
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) is not 0, this);
            _contexts.Add(context);
        }
    }

    internal void ConfigureOptions(
        DbContextOptionsBuilder options,
        bool pooling,
        bool reset,
        Action<GraphOptionsBuilder>? graphOptions = null,
        Action<IServiceCollection>? configureServices = null,
        bool observeSingletons = true
    )
    {
        ConfigureOptions(options, pooling, reset, graphOptions, ownedServices: true);
        UseOwnedServices(options, configureServices, observeSingletons);
    }

    /// <summary>Retains actual EF replacement APIs and fresh-cache controls in tests of their behavior.</summary>
    internal void ConfigureAutomaticOptions(
        DbContextOptionsBuilder options,
        bool pooling,
        bool reset
    ) => ConfigureOptions(options, pooling, reset, graphOptions: null, ownedServices: false);

    /// <summary>Owns native services without rewriting options or parsing EF replacement metadata.</summary>
    internal void UseOwnedServices(
        DbContextOptionsBuilder options,
        Action<IServiceCollection>? configureServices = null,
        bool observeSingletons = true
    )
    {
        var profile = new DbContextOptionsBuilder(options.Options);

        if (observeSingletons)
        {
            profile.AddInterceptors(NativeCommandProbe.SharedMaterialization, NativeCommandProbe.SharedCompilation);
        }

        lock (_gate)
        {
            ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
            options.UseInternalServiceProvider(_serviceProviders.GetOrCreate(profile.Options, configureServices));
        }
    }

    /// <summary>Keeps ordinary owned services separate from caller-controlled replacement profiles.</summary>
    private void ConfigureOptions(
        DbContextOptionsBuilder options,
        bool pooling,
        bool reset,
        Action<GraphOptionsBuilder>? graphOptions,
        bool ownedServices
    )
    {
        ConfigureNativeOptions(
            options,
            pooling,
            reset,
            provider =>
            {
                if (graphOptions is null)
                {
                    provider.UseGraphs();
                }
                else
                {
                    provider.UseGraphs(graphOptions);
                }
            },
            ownedServices);
    }

    /// <summary>Configures the owned transport while the caller selects the real native extension order.</summary>
    internal void ConfigureNativeOptions(
        DbContextOptionsBuilder options,
        bool pooling,
        bool reset,
        Action<MySqlDbContextOptionsBuilder> configureProvider,
        Action<IServiceCollection>? configureServices = null,
        bool observeSingletons = true
    )
    {
        ConfigureNativeOptions(options, pooling, reset, configureProvider, ownedServices: true);
        UseOwnedServices(options, configureServices, observeSingletons);
    }

    /// <summary>Configures native transport while explicit roots receive their own singleton services.</summary>
    private void ConfigureNativeOptions(
        DbContextOptionsBuilder options,
        bool pooling,
        bool reset,
        Action<MySqlDbContextOptionsBuilder> configureProvider,
        bool ownedServices
    )
    {
        ArgumentNullException.ThrowIfNull(configureProvider);
        ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) != 0, this);
        var connectionString = _server.ConnectionString(Name, pooling, reset);

        if (pooling)
        {
            lock (_gate)
            {
                // WHY: A pool key becomes owned only before disposal takes its protected snapshot.
                ObjectDisposedException.ThrowIf(Volatile.Read(ref _disposed) is not 0, this);
                _pools.Add(connectionString);
            }
        }

        options
            .UseMySql(connectionString, Target.NativeVersion, configureProvider)
            .AddInterceptors(Probe);

        if (ownedServices)
        {
            return;
        }

        options.ReplaceService<IModelCacheKeyFactory, NativeModelCacheKeyFactory>();

        var replacements = options.Options.FindExtension<CoreOptionsExtension>()
            ?.ReplacedServices;

        // WHY: This explicit Host profile disables every aggregate. Unreachable singleton observers
        // would retain a second equivalent service container beside the ordinary no-callback profile.
        if (replacements is null
            || !replacements.TryGetValue((typeof(IInterceptors), null), out var selected)
            || selected != typeof(NativeNullInterceptors))
        {
            options.AddInterceptors(NativeCommandProbe.SharedMaterialization, NativeCommandProbe.SharedCompilation);
        }
    }
}
