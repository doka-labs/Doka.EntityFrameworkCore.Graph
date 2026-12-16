namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphJournalLease
{
    private MySqlGraphTemporaryWorkspace? _events;

    /// <summary>Releases only this operation's native table, including after a failed Host callback.</summary>
    public async ValueTask DisposeAsync()
    {
        if (_events is not { } events)
        {
            return;
        }

        _events = null;
        try
        {
            // WHY: Savepoint rollback cannot remove a temporary table. Cleanup must survive cancellation.
            await events
                .CleanupAsync(CancellationToken.None)
                .ConfigureAwait(false);
        }
        catch
        {
            var state = new GraphQueryException(
                GraphQueryFailureReason.CleanupRequiresHostAbort,
                "The journal event workspace is uncertain. Abort the Host transaction and discard the session.")
            {
                Data =
                {
                    ["RequiresHostAbort"] = true,
                    ["RequiresSessionDiscard"] = true,
                },
            };

            // WHY: Restoring the savepoint does not establish that the session is reusable.
            // Retain cleanup independently even when the failed DROP is the primary exception.
            _frame.Boundary.RecordCleanup(state);

            throw;
        }
    }

    /// <summary>Reads the exact count proved by a MariaDB statement before its diagnostics expire.</summary>
    internal Task<int> ReadCountAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    ) => ReadScalarAsync(sql, static row => checked((int)row.GetInt64(0)), parameters, 1, cancellationToken);

    /// <summary>Classifies all observed events in the same command that establishes the roots.</summary>
    internal Task<MySqlGraphJournalSeed> SeedAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    ) => ReadScalarAsync(
        sql,
        static row => new MySqlGraphJournalSeed(
            checked((int)row.GetInt64(0)),
            row.GetInt64(1),
            row.GetInt32(2),
            row.GetInt32(3)),
        parameters,
        4,
        cancellationToken);

    /// <summary>Reads one scalar row under this lease; parameterized reads first prove the write boundary.</summary>
    private Task<T?> ReadScalarAsync<T>(
        string sql,
        Func<MySqlDataReader, T> read,
        IReadOnlyList<MySqlGraphParameter>? parameters,
        int expectedColumns,
        CancellationToken cancellationToken
    )
    {
        if (parameters is not null)
        {
            Validate(_frame);
        }

        return MySqlGraphNativeReceipt.ReadAsync(
            _frame,
            sql,
            read,
            parameters,
            expectedColumns,
            false,
            cancellationToken);
    }

    /// <summary>Registers a connection-local capture after the group rollback marker is established.</summary>
    internal async Task StartAsync(
        CancellationToken cancellationToken
    )
    {
        // WHY: The installation remains qualified and the instance barrier stays exclusive.
        // Triggers resolve this connection's private role while other sessions keep their own target.
        await OpenEventsAsync(cancellationToken)
            .ConfigureAwait(false);

        var mapping = _node.GraphKey!
            .Properties[0]
            .Metadata
            .GetRelationalTypeMapping();

        const string sql = """
            INSERT INTO doka_graph_capture (owner_id, inventory)
            VALUES (CONNECTION_ID(), @graph)
            """;

        var count = await MySqlGraphCommand
            .ExecuteWorkspaceAsync(
                _frame,
                sql,
                [new MySqlGraphParameter("graph", mapping, GraphKey, false)],
                null,
                cancellationToken)
            .ConfigureAwait(false);

        if (count != 1)
        {
            throw Invalid("The native graph capture was not established.");
        }
    }

    private async Task OpenEventsAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(_frame);
        var context = await MySqlGraphWorksetContext
            .BorrowAsync(_frame, _frame.Binding, cancellationToken)
            .ConfigureAwait(false);

        _events = new MySqlGraphTemporaryWorkspace(context);
        await _events
            .CreateJournalEventsAsync(_frame, this, cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Closes a successful capture inside the group. Failure rolls back the registration and events.</summary>
    internal async Task CompleteAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(_frame);
        if (_events is null)
        {
            throw Invalid("The journal no longer owns its private event workspace.");
        }

        await DisposeAsync()
            .ConfigureAwait(false);

        if (IsSaved)
        {
            return;
        }

        // WHY: Only after the private role has been dropped can the persistent events be checked.
        // Refuse to cascade away any misrouted event before the result is handed to the caller.
        const string sql = """
            DELETE FROM doka_graph_capture
            WHERE owner_id = CONNECTION_ID() AND @@session.foreign_key_checks = 1 AND @@session.unique_checks = 1
                AND NOT EXISTS (SELECT 1 FROM doka_graph_changes WHERE owner_id = CONNECTION_ID())
            """;

        if (await MySqlGraphCommand
                .ExecuteWorkspaceAsync(_frame, sql, null, null, cancellationToken)
                .ConfigureAwait(false)
            != 1)
        {
            throw Invalid("The journal registration or the private event route could not be verified.");
        }
    }
}
