using System.Data.Common;
using System.IO;
using System.Runtime.CompilerServices;
using Microsoft.Data.Sqlite;

namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Names file and memory routes without confusing independent temporary SQLite stores.</summary>
internal sealed class SqliteGraphReferenceProvider : GraphRelationalReferenceProvider
{
    private static readonly ConditionalWeakTable<
        SqliteConnection,
        ConditionalWeakTable<string, ConnectionAddress>> s_connections = new();

    private static readonly string s_processMemoryNamespace = Guid
        .NewGuid()
        .ToString("N");

    private readonly GraphConnectionConfigurationCache<ConfiguredRoute> _configurations = new(ProjectConfiguration);

    /// <summary>Creates the EF provider service and its weak configured-route cache.</summary>
    public SqliteGraphReferenceProvider() { }

    internal override string ProviderName => "Microsoft.EntityFrameworkCore.Sqlite";

    internal override GraphStoreAddress CaptureAddress(
        DbContext context
    ) =>
        CaptureAddress(
            context.GetService<IRelationalConnection>()
                .DbConnection);

    internal override void ValidateExecutionAddress(
        GraphStoreAddress captured,
        DbConnection actualConnection,
        string? actualDatabase
    )
    {
        RequireSameAddress(captured, CaptureAddress(actualConnection));

        if (!StringComparer.Ordinal.Equals(actualDatabase, "main"))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "The native SQLite database differs from the configured main graph store.");
        }
    }

    private GraphStoreAddress CaptureAddress(
        DbConnection connection
    )
    {
        if (connection is not SqliteConnection native)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.ProviderMismatch,
                "The SQLite graph adapter requires its actual native connection.");
        }

        var configuration = native.ConnectionString;
        var route = _configurations.Get(native, configuration);

        if (route.Kind is ConfiguredRouteKind.Connection)
        {
            // WHY: Empty/private-memory stores belong to one connection. URI mode/cache/VFS parameters
            // are SQLite's grammar and may contain secrets; no guessed parser or raw URI enters a reference.
            // WHY: The versioned native getter returns its immutable configured string object.
            // A configuration replacement receives a different opaque route without retaining that
            // string or URI parameters in the reference, or strongly retaining them in a cache.
            var routes = s_connections.GetValue(
                native,
                static _ => new ConditionalWeakTable<string, ConnectionAddress>());

            var address = routes.GetValue(configuration, static _ => new ConnectionAddress());

            return new GraphStoreAddress(1, ProviderName, "CONNECTION", address.Identity, null, "main");
        }

        if (route.Kind is ConfiguredRouteKind.SharedMemory)
        {
            // WHY: Named shared-memory databases are shared only inside the current process.
            return new GraphStoreAddress(
                1,
                ProviderName,
                "SHARED-MEMORY",
                s_processMemoryNamespace + "/" + route.DataSource,
                null,
                "main");
        }

        // WHY: Relative paths and DataDirectory depend on current Host environment, not just
        // the immutable configuration. Only their source spelling is memoized, never resolution.
        var name = route.DataSource ?? throw new InvalidOperationException("A file route requires its data source.");
        const string dataDirectory = "|DataDirectory|";

        if (name.StartsWith(dataDirectory, StringComparison.OrdinalIgnoreCase))
        {
            var directory = AppDomain.CurrentDomain.GetData("DataDirectory") as string;
            name = Path.Combine(directory ?? string.Empty, name[dataDirectory.Length..]);
        }

        var path = Path.GetFullPath(name);

        return new GraphStoreAddress(1, ProviderName, "FILE", path, null, "main");
    }

    private static ConfiguredRoute ProjectConfiguration(
        string configuration
    )
    {
        var options = new SqliteConnectionStringBuilder(configuration);
        var name = options.DataSource;

        if (name.Length == 0
            || name == ":memory:"
            || name.StartsWith("file:", StringComparison.Ordinal)
            || (options.Mode is SqliteOpenMode.Memory
                && options.Cache is not SqliteCacheMode.Shared))
        {
            // WHY: URI parameters and private-memory names are not an allowlisted reference
            // projection. Their identity stays in the existing opaque connection-address owner.
            return new ConfiguredRoute(ConfiguredRouteKind.Connection, null);
        }

        return new ConfiguredRoute(
            options.Mode is SqliteOpenMode.Memory
                ? ConfiguredRouteKind.SharedMemory
                : ConfiguredRouteKind.File,
            name);
    }

    private enum ConfiguredRouteKind { Connection, SharedMemory, File }

    private readonly record struct ConfiguredRoute(
        ConfiguredRouteKind Kind,
        string? DataSource
    );

    private sealed class ConnectionAddress
    {
        internal string Identity { get; } = Guid
            .NewGuid()
            .ToString("N");
    }
}
