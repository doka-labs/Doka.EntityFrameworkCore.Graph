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
        catch (Exception)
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
    internal ValueTask<int> ReadCountAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    ) => ReadScalarAsync(sql, static row => checked((int)row.GetInt64(0)), cancellationToken, parameters);

    private async ValueTask<T?> ReadScalarAsync<T>(
        string sql,
        Func<MySqlDataReader, T> read,
        CancellationToken cancellationToken,
        IReadOnlyList<MySqlGraphParameter>? parameters = null
    )
    {
        if (parameters is not null)
        {
            // WHY: Prove the write boundary before reserving the scalar reader. Its reservation
            // excludes further effects, including reentrant commands during disposal.
            Validate(_frame);
            _frame.RequireEffectBoundary();
        }

        using var observation = _frame.BeginNativeScalarObservation(cancellationToken);
        RelationalDataReader? reader = null;
        Exception? failure = null;
        T? value = default;

        try
        {
            // WHY: Admission reads immutable catalog text. The write phase must also bind typed
            // graph keys and operation values once, under the active effect boundary.
            var result = parameters is null
                ? await MySqlGraphCommand
                    .ReadNativeMetadataAsync(_frame.Lease, _frame.Execution, sql, [], cancellationToken)
                    .ConfigureAwait(false)
                : await MySqlGraphCommand
                    .ReadProtectionAsync(_frame.Lease, _frame.Execution, sql, parameters, cancellationToken)
                    .ConfigureAwait(false);

            reader = result.Reader;
            if (result.NativeReader is not { } native
                || !await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || native.FieldCount != 1)
            {
                throw Invalid("No native journal qualification result was available.");
            }

            value = read(native);
            if (await native
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || await native
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Invalid("The journal proof returned multiple rows.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await GraphReadCleanup
                .CaptureAsync(reader, failure)
                .ConfigureAwait(false));

        _frame.Validate(cancellationToken);

        return value;
    }

    /// <summary>Registers a connection-local capture after the group rollback marker is established.</summary>
    internal async Task StartAsync(
        CancellationToken cancellationToken
    )
    {
        Validate(_frame);

        // WHY: The installation remains qualified and the instance barrier stays exclusive.
        // Triggers resolve this connection's private role while other sessions keep their own target.
        var context = await MySqlGraphWorksetContext
            .BorrowAsync(_frame, _frame.Binding, cancellationToken)
            .ConfigureAwait(false);

        _events = new MySqlGraphTemporaryWorkspace(context);
        await _events
            .CreateJournalEventsAsync(_frame, this, cancellationToken)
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
