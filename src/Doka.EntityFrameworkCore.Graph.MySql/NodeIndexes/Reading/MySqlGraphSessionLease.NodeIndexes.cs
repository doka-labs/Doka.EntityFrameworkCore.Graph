namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSessionLease
{
    private static int s_nodeIndexReadScopes;
    private GraphExecutionScope? _nodeIndexReadExecution;
    private int _nodeIndexReadScopes;

    /// <summary>Gets the owning index operation retained across nested readers on this same native lease.</summary>
    internal GraphExecutionScope NodeIndexReadExecution => _nodeIndexReadExecution
        ?? throw new InvalidOperationException("The index read execution is not active.");

    /// <summary>Gets whether this original lease currently lends native index reader preparation.</summary>
    internal bool HasNodeIndexReadScope => Volatile.Read(ref _nodeIndexReadScopes) > 0;

    /// <summary>Provides the allocation-free ordinary Host logger fast path.</summary>
    internal static bool HasAnyNodeIndexReadScope => Volatile.Read(ref s_nodeIndexReadScopes) > 0;

    /// <summary>Finds only the existing original lease; an ordinary Host command creates no registry entry.</summary>
    internal static MySqlGraphSessionLease? NodeIndexReadLease(
        DbContext context
    ) => s_connectionLeases.TryGetValue(context.Database.GetDbConnection(), out var entry)
        && entry.ActiveSession is { HasNodeIndexReadScope: true } session
        && ReferenceEquals(session.Context, context)
            ? session
            : null;

    /// <summary>Lends preparation only while a selected index operation retains this actual native lease.</summary>
    internal IDisposable ObserveNodeIndexReads(
        GraphExecutionScope execution
    )
    {
        ValidateNativeTransaction();

        // WHY: Read-only leases have no mutation boundary, but the preserving EF logger still needs their identity.
        _connectionLease.BindActive(this);
        var observation = new NodeIndexReadScope(this);
        if (Interlocked.Increment(ref _nodeIndexReadScopes) is 1)
        {
            _nodeIndexReadExecution = execution;
        }

        Interlocked.Increment(ref s_nodeIndexReadScopes);

        return observation;
    }

    private sealed class NodeIndexReadScope : IDisposable
    {
        private MySqlGraphSessionLease? _owner;

        internal NodeIndexReadScope(
            MySqlGraphSessionLease owner
        )
        {
            _owner = owner;
        }

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _owner, null) is { } owner)
            {
                if (Interlocked.Decrement(ref owner._nodeIndexReadScopes) is 0)
                {
                    owner._nodeIndexReadExecution = null;
                }

                Interlocked.Decrement(ref s_nodeIndexReadScopes);
            }
        }
    }
}
