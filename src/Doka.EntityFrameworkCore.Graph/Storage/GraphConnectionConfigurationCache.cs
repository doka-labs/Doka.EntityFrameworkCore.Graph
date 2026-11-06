namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Memoizes an allowlisted projection of one immutable configured string without retaining credentials.
/// </summary>
/// <typeparam name="TProjection">The nonsecret configured-route facts; never a builder or native authority.</typeparam>
internal sealed class GraphConnectionConfigurationCache<TProjection>
    where TProjection : notnull
{
    private readonly ConditionalWeakTable<DbConnection, Entry> _connections;

    private readonly Func<string, TProjection> _project;

    public GraphConnectionConfigurationCache(
        Func<string, TProjection> project
    )
    {
        _project = project ?? throw new ArgumentNullException(nameof(project));
        _connections = new ConditionalWeakTable<DbConnection, Entry>();
    }

    /// <summary>Reuses parsing only for the same connection and the same immutable configuration object.</summary>
    internal TProjection Get(
        DbConnection connection,
        string configuration
    )
    {
        ArgumentNullException.ThrowIfNull(connection);
        ArgumentNullException.ThrowIfNull(configuration);
        var entry = _connections.GetValue(connection, static _ => new Entry());

        return entry.Get(configuration, _project);
    }

    private sealed class Entry
    {
        private readonly Lock _gate = new();
        private Captured? _captured;

        internal TProjection Get(
            string configuration,
            Func<string, TProjection> project
        )
        {
            lock (_gate)
            {
                if (_captured is { } captured
                    && captured.Configuration.TryGetTarget(out var previous)
                    && ReferenceEquals(previous, configuration))
                {
                    return captured.Projection;
                }

                // WHY: Content-equivalent replacement strings can identify distinct private SQLite
                // stores. The weak reference preserves that identity without extending secret lifetime.
                var projection = project(configuration);
                _captured = new Captured(new WeakReference<string>(configuration), projection);

                return projection;
            }
        }
    }

    private sealed record Captured(
        WeakReference<string> Configuration,
        TProjection Projection
    );
}
