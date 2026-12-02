namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains actual ADO execution-origin evidence without claiming server-packet provenance.</summary>
/// <remarks>No context, command payload or reusable forward permission is retained.</remarks>
internal sealed class MySqlGraphNativeCommandFailure
{
    private readonly MySqlConnection _connection;
    private readonly int _serverThread;
    private readonly DbTransaction? _transaction;

    private MySqlGraphNativeCommandFailure(
        MySqlGraphSessionLease lease,
        Guid commandId,
        Exception exception
    )
    {
        _connection = lease.NativeConnection;
        _transaction = lease.NativeTransaction;
        _serverThread = _connection.ServerThread;
        CommandId = commandId;
        Exception = exception;
    }

    /// <summary>Gets the unchanged exception raised within the observed actual ADO execution boundary.</summary>
    internal Exception Exception { get; }

    /// <summary>Gets EF's actual command identity for that execution.</summary>
    internal Guid CommandId { get; }

    /// <summary>
    /// Checks the same actual connection, transaction and native session before consuming this evidence.
    /// </summary>
    internal bool BelongsTo(
        MySqlGraphSessionLease lease
    ) => ReferenceEquals(_connection, lease.NativeConnection)
        && ReferenceEquals(_transaction, lease.NativeTransaction)
        && ReferenceEquals(_transaction, lease.Connection.CurrentTransaction?.GetDbTransaction())
        && (_transaction is null || ReferenceEquals(_transaction.Connection, _connection))
        && _connection.State is ConnectionState.Open
        && _connection.ServerThread == _serverThread;

    /// <summary>Constructs evidence only after the same-lease callback observer establishes execution origin.</summary>
    internal static MySqlGraphNativeCommandFailure? Capture(
        MySqlGraphSessionLease lease,
        Guid commandId,
        Exception exception
    )
    {
        if (lease.NativeConnection.State is not ConnectionState.Open)
        {
            return null;
        }

        try
        {
            return new MySqlGraphNativeCommandFailure(lease, commandId, exception);
        }
        catch (InvalidOperationException)
        {
            // WHY: An unavailable session supplies no stronger origin witness. Observation must
            // not replace the actual failure already being delivered to the original logger.
            return null;
        }
    }
}
