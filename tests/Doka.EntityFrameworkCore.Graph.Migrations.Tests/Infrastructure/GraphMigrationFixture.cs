namespace Doka.EntityFrameworkCore.Graph.Migrations.Tests;

/// <summary>Shares the existing native fixtures while migration scenarios claim empty isolated databases.</summary>
public sealed class GraphMigrationFixture : IAsyncLifetime, INotifyTestAssemblyLifecycle
{
    private readonly NativeMigrationFixture _native = new(
        GraphMigrationTargets
            .Selected()
            .Where(GraphMigrationTargets.IsMySql)
            .ToArray());

    private readonly PortableMigrationFixture _portable = new();

    /// <inheritdoc />
    public async ValueTask InitializeAsync()
    {
        await _native.InitializeAsync();
        await _portable.InitializeAsync();
    }

    /// <inheritdoc />
    public async ValueTask DisposeAsync()
    {
        List<Exception>? failures = null;

        try
        {
            await _native.DisposeAsync();
        }
        catch (Exception error)
        {
            failures = [error];
        }

        try
        {
            await _portable.DisposeAsync();
        }
        catch (Exception error)
        {
            (failures ??= []).Add(error);
        }

        if (failures is not null)
        {
            throw new AggregateException("Migration fixture cleanup failed.", failures);
        }
    }

    void INotifyTestAssemblyLifecycle.OnTestAssemblyStarting(
        IXunitTestAssembly testAssembly
    )
    {
        // WHY: Shared server startup belongs to the running assembly, not a short-lived initialization context.
        ((INotifyTestAssemblyLifecycle)_native).OnTestAssemblyStarting(testAssembly);
        ((INotifyTestAssemblyLifecycle)_portable).OnTestAssemblyStarting(testAssembly);
    }

    void INotifyTestAssemblyLifecycle.OnTestAssemblyFinished(
        IXunitTestAssembly testAssembly
    )
    {
        ((INotifyTestAssemblyLifecycle)_native).OnTestAssemblyFinished(testAssembly);
        ((INotifyTestAssemblyLifecycle)_portable).OnTestAssemblyFinished(testAssembly);
    }

    /// <summary>Claims an empty database whose schema is created only by generated migrations.</summary>
    /// <param name="target">An existing native or portable target alias.</param>
    /// <param name="cancellationToken">Cancels acquisition without interrupting owned cleanup.</param>
    /// <param name="configureOptions">Optional integration registered through its actual public entry point.</param>
    /// <param name="configureDesignServices">Optional design services discovered by the consuming assembly.</param>
    /// <param name="configureBeforeGraph">Whether the optional runtime integration is registered before Graph.</param>
    /// <returns>An independently owned database for an actual migration chain.</returns>
    public async Task<GraphMigrationDatabase> CreateAsync(
        string target,
        CancellationToken cancellationToken,
        Action<DbContextOptionsBuilder>? configureOptions = null,
        Action<IServiceCollection, DbContext>? configureDesignServices = null,
        bool configureBeforeGraph = false
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        IAsyncDisposable owner;
        string connection;

        if (GraphMigrationTargets.IsMySql(target))
        {
            var database = await _native.CreateEmptyDatabaseAsync(target, cancellationToken);
            owner = database;

            try
            {
                await using var context = database.CreateContext();
                connection = context.Database.GetConnectionString()
                    ?? throw new InvalidOperationException("The native migration database has no connection string.");
            }
            catch (Exception primary)
            {
                await ReleaseFailedAcquisitionAsync(owner, primary);

                throw;
            }
        }
        else
        {
            var database = await _portable.CreateAsync(target, cancellationToken, initializeSchema: false);
            owner = database;

            try
            {
                await using var context = database.CreateContext();
                connection = context.Database.GetConnectionString()
                    ?? throw new InvalidOperationException("The portable migration database has no connection string.");
            }
            catch (Exception primary)
            {
                await ReleaseFailedAcquisitionAsync(owner, primary);

                throw;
            }
        }

        return new GraphMigrationDatabase(
            target,
            connection,
            owner,
            configureOptions,
            configureDesignServices,
            configureBeforeGraph);
    }

    private static async Task ReleaseFailedAcquisitionAsync(
        IAsyncDisposable owner,
        Exception primary
    )
    {
        try
        {
            // WHY: Finish disposal of the already claimed database even if forward acquisition was canceled.
            await owner.DisposeAsync();
        }
        catch (Exception cleanup)
        {
            throw new AggregateException("Migration database acquisition and cleanup both failed.", primary, cleanup);
        }
    }
}

/// <summary>Selects a bounded migration lane without changing other test processes' native catalogs.</summary>
public static class GraphMigrationTargets
{
    /// <summary>Gets the explicitly selected aliases, or the native suite's MariaDB-default selection.</summary>
    /// <returns>The selected aliases in discovery order with duplicates removed.</returns>
    public static IReadOnlyList<string> Selected()
    {
        var configured = Environment.GetEnvironmentVariable("DOKA_GRAPH_MIGRATION_TARGET");

        if (string.IsNullOrWhiteSpace(configured))
        {
            return NativeMigrationTarget
                .Selected()
                .Select(target => target.Alias)
                .Concat(["sqlite", "sqlite-memory", "postgres18"])
                .ToArray();
        }

        var targets = configured.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

        if (targets.Length is 0)
        {
            throw new InvalidOperationException("At least one Graph migration target must be selected.");
        }

        var selected = new List<string>();

        foreach (var target in targets)
        {
            if (target == "all")
            {
                // WHY: Expand the full primary qualification matrix independently of another suite's selection.
                // The existing catalog still resolves every native alias and owns its image/version facts.
                selected.AddRange(
                [
                    "mariadb1011", "mariadb114", "mariadb118", "mariadb123", "mysql84", "mysql97",
                    "sqlite", "sqlite-memory", "postgres15", "postgres16", "postgres17", "postgres18", "postgres19",
                ]);

                continue;
            }

            selected.Add(target);
        }

        foreach (var target in selected)
        {
            if (IsMySql(target))
            {
                _ = NativeMigrationTarget.Resolve(target);
            }
            else
            {
                _ = PortableMigrationTarget.Resolve(target);
            }
        }

        return selected
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    /// <summary>Identifies the joint MySQL/MariaDB provider family from its catalog alias.</summary>
    /// <param name="target">The selected target alias.</param>
    /// <returns>Whether the native joint-provider fixture owns this target.</returns>
    public static bool IsMySql(
        string target
    ) => target.StartsWith("mariadb", StringComparison.Ordinal) || target.StartsWith("mysql", StringComparison.Ordinal);
}
