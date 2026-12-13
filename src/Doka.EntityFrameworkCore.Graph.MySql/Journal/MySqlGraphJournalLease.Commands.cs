namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphJournalLease
{
    private async ValueTask<T?> ReadScalarAsync<T>(
        string sql,
        Func<MySqlDataReader, T> read,
        CancellationToken cancellationToken
    )
    {
        using var observation = _frame.BeginNativeScalarObservation(cancellationToken);
        RelationalDataReader? reader = null;
        Exception? failure = null;
        T? value = default;

        try
        {
            var result = await MySqlGraphCommand.ReadNativeMetadataAsync(
                    _frame.Lease, _frame.Execution, sql, [], cancellationToken)
                .ConfigureAwait(false);

            reader = result.Reader;
            if (result.NativeReader is not { } native
                || !await native.ReadAsync(cancellationToken).ConfigureAwait(false)
                || native.FieldCount != 1)
            {
                throw Invalid("No native journal qualification result was available.");
            }

            value = read(native);
            if (await native.ReadAsync(cancellationToken).ConfigureAwait(false)
                || await native.NextResultAsync(cancellationToken).ConfigureAwait(false))
            {
                throw Invalid("The journal proof returned multiple rows.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(await GraphReadCleanup.CaptureAsync(reader, failure).ConfigureAwait(false));
        _frame.Validate(cancellationToken);

        return value;
    }

    /// <summary>Registers a connection-local capture after the group rollback marker is established.</summary>
    internal async Task StartAsync(CancellationToken cancellationToken)
    {
        Validate(_frame);
        var mapping = _node.GraphKey!.Properties[0].Metadata.GetRelationalTypeMapping();
        const string sql = """
            INSERT INTO doka_graph_capture (owner_id, inventory)
            VALUES (CONNECTION_ID(), @graph)
            """;

        var count = await MySqlGraphCommand.ExecuteWorkspaceAsync(
                _frame, sql,
                [new MySqlGraphParameter("graph", mapping, GraphKey, false)], null, cancellationToken)
            .ConfigureAwait(false);

        if (count != 1)
        {
            throw Invalid("The native graph capture was not established.");
        }
    }

    /// <summary>Closes a successful capture inside the group. Failure rolls back the registration and events.</summary>
    internal async Task CompleteAsync(CancellationToken cancellationToken)
    {
        Validate(_frame);
        // WHY: The verified cascading FK removes only this connection's events with the marker.
        const string marker = """
            DELETE FROM doka_graph_capture
            WHERE owner_id = CONNECTION_ID() AND @@session.foreign_key_checks = 1 AND @@session.unique_checks = 1
            """;

        if (await MySqlGraphCommand.ExecuteWorkspaceAsync(_frame, marker, null, null, cancellationToken)
                .ConfigureAwait(false) != 1)
        {
            throw Invalid("The journal registration was lost before publication.");
        }
    }
}
