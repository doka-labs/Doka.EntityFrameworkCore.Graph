namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal sealed partial class MySqlGraphRuntimeFacts
{
    /// <summary>Samples native activity on the original session under the forward execution clock.</summary>
    internal static async ValueTask<(bool Active, string? Database)> ReadTransactionStateAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        CancellationToken cancellationToken,
        Action<MySqlGraphRuntimeFacts>? onMariaDbEntry = null
    )
    {
        var access = new Access(lease, execution);
        access.Validate(cancellationToken);
        (bool Active, string? Database) state = default;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            var dispatched = onMariaDbEntry is null
                ? await ReadTransactionMetadataAsync(lease, execution, cancellationToken)
                    .ConfigureAwait(false)
                : await MySqlGraphCommand
                    .ReadNativeMetadataAsync(
                        lease,
                        execution,
                        $"{MariaDbTransactionStateSql}, VERSION(), @@innodb_page_size",
                        [],
                        cancellationToken)
                    .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            state = await ReadTransactionStateRowAsync(data, cancellationToken, onMariaDbEntry)
                .ConfigureAwait(false);

            access.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await access
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        access.Validate(cancellationToken);

        return state;
    }

    /// <summary>Records each actual compensation-probe failure without replacing the mutation primary.</summary>
    internal static async ValueTask<(bool Active, string? Database)?> TryReadCleanupTransactionStateAsync(
        MySqlGraphSessionLease lease,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cleanupCancellationToken
    )
    {
        var previous = boundary.CleanupFailures.Count;
        (bool Active, string? Database) state = default;
        RelationalDataReader? reader = null;

        try
        {
            RequireCleanupBoundary(lease, boundary);
            var dispatched = await ReadTransactionMetadataAsync(lease, null, cleanupCancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            state = await ReadTransactionStateRowAsync(reader.DbDataReader, cleanupCancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            boundary.RecordCleanup(failure);
        }

        await DisposeCleanupAsync(boundary, reader)
            .ConfigureAwait(false);

        try
        {
            lease.ValidateNativeTransaction();
        }
        catch (Exception failure)
        {
            boundary.RecordCleanup(failure);
        }

        return previous == boundary.CleanupFailures.Count
            ? state
            : null;
    }

    /// <summary>Observes final activity and routing on the original open native lease after failure.</summary>
    internal static async ValueTask<(bool Active, string? Database)?> TryReadFinalCleanupTransactionStateAsync(
        MySqlGraphSessionLease lease,
        MySqlGraphMutationBoundary boundary,
        CancellationToken cleanupCancellationToken
    )
    {
        DbCommand? command = null;

        try
        {
            RequireCleanupBoundary(lease, boundary);
            lease.ValidateCleanupIdentity();
            var timeout = lease.Connection.CommandTimeout;
            command = lease.NativeConnection.CreateCommand();
            command.Transaction = lease.NativeTransaction;
            command.CommandText = TransactionStateSql(lease);

            if (timeout is { } configuredTimeout)
            {
                command.CommandTimeout = configuredTimeout;
            }
        }
        catch (Exception failure)
        {
            boundary.RecordCleanup(failure);
            await DisposeCleanupAsync(boundary, command)
                .ConfigureAwait(false);

            return null;
        }

        // WHY: A wrong DATABASE() is a fact to sample before address classification. This
        // constant native command cannot reopen EF or invoke arbitrary Host command callbacks.
        return await TryReadFinalCleanupTransactionStateAsync(lease, boundary, command, cleanupCancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Owns the exact native probe and appends original failures in actual cleanup attempt order.</summary>
    internal static async ValueTask<(bool Active, string? Database)?> TryReadFinalCleanupTransactionStateAsync(
        MySqlGraphSessionLease lease,
        MySqlGraphMutationBoundary boundary,
        DbCommand command,
        CancellationToken cleanupCancellationToken
    )
    {
        var previous = boundary.CleanupFailures.Count;
        (bool Active, string? Database) state = default;
        DbDataReader? reader = null;

        try
        {
            RequireCleanupBoundary(lease, boundary);
            lease.ValidateCleanupIdentity();

            if (!ReferenceEquals(command.Connection, lease.NativeConnection)
                || !ReferenceEquals(command.Transaction, lease.NativeTransaction)
                || command.CommandType is not CommandType.Text
                || !string.Equals(command.CommandText, TransactionStateSql(lease), StringComparison.Ordinal))
            {
                throw new InvalidOperationException("The final native health command changed its original owner.");
            }

            try
            {
                reader = await command
                    .ExecuteReaderAsync(cleanupCancellationToken)
                    .ConfigureAwait(false);
            }
            catch (MySqlException failure) when (command is MySqlCommand && MissingHealthMarker(lease, failure))
            {
                // WHY: This exact native private batch has no persistent savepoint outside an active
                // transaction. Its missing-marker response is a health result, not a Host-abort receipt.
                // A supplied DbCommand decorator cannot supply this native execution-origin witness.
                var timeout = command.CommandTimeout;
                await DisposeCleanupAsync(boundary, command)
                    .ConfigureAwait(false);

                command = lease.NativeConnection.CreateCommand();
                command.Transaction = lease.NativeTransaction;
                command.CommandText = MySqlInactiveTransactionStateSql;
                command.CommandTimeout = timeout;
                lease.ValidateCleanupIdentity();
                reader = await command
                    .ExecuteReaderAsync(cleanupCancellationToken)
                    .ConfigureAwait(false);
            }

            state = await ReadTransactionStateRowAsync(reader, cleanupCancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure)
        {
            boundary.RecordCleanup(failure);
        }

        await DisposeCleanupAsync(boundary, reader)
            .ConfigureAwait(false);

        await DisposeCleanupAsync(boundary, command)
            .ConfigureAwait(false);

        try
        {
            lease.ValidateCleanupIdentity();
        }
        catch (Exception failure)
        {
            boundary.RecordCleanup(failure);
        }

        return previous == boundary.CleanupFailures.Count
            ? state
            : null;
    }

    private static async ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)>
        ReadTransactionMetadataAsync(
            MySqlGraphSessionLease lease,
            GraphExecutionScope? execution,
            CancellationToken cancellationToken
        )
    {
        MySqlGraphNativeCommandFailure? nativeFailure = null;

        try
        {
            return await ReadMetadataCommandAsync(
                    TransactionStateSql(lease),
                    failure => nativeFailure = failure,
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception failure) when (nativeFailure is { } observed
            && observed.BelongsTo(lease)
            && ReferenceEquals(observed.Exception, failure)
            && MissingHealthMarker(lease, failure))
        {
            // WHY: Only the sealed metadata producer's actual ADO error can qualify the missing
            // private marker. An Executing/Error callback throwing or replacing 1305 remains a failure.
            return await ReadMetadataCommandAsync(
                    MySqlInactiveTransactionStateSql,
                    null,
                    operationCancellationToken: cancellationToken)
                .ConfigureAwait(false);
        }

        ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadMetadataCommandAsync(
            string sql,
            Action<MySqlGraphNativeCommandFailure>? failed,
            CancellationToken operationCancellationToken
        ) => execution is null
            ? MySqlGraphCommand.ReadNativeMetadataCleanupAsync(lease, sql, operationCancellationToken, failed)
            : MySqlGraphCommand.ReadNativeMetadataAsync(lease, execution, sql, [], operationCancellationToken, failed);
    }

    private static bool MissingHealthMarker(
        MySqlGraphSessionLease lease,
        Exception failure
    ) => !lease.NativeConnection.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase)
        && failure is MySqlException { Number: 1305 };

    /// <summary>Uses the actual handshake family without asking MySQL for a MariaDB-only system variable.</summary>
    private static string TransactionStateSql(
        MySqlGraphSessionLease lease
    )
    {
        if (lease.NativeConnection.ServerVersion.Contains("MariaDB", StringComparison.OrdinalIgnoreCase))
        {
            return MariaDbTransactionStateSql;
        }

        // WHY: MySQL has no @@in_transaction. With autocommit=1, releasing a private savepoint
        // proves a multi-statement transaction. Autocommit=0 permits savepoints from transaction MODE
        // alone; return unknown there rather than certifying activity. No Host data/marker is changed.
        var marker = $$"""`{{lease.NativeHealthSavepoint}}`""";

        return $$"""
            SAVEPOINT {{marker}}; RELEASE SAVEPOINT {{marker}}; SELECT CASE WHEN @@autocommit = 1 THEN TRUE
             ELSE NULL END, DATABASE()
            """;
    }

    private static void RequireCleanupBoundary(
        MySqlGraphSessionLease lease,
        MySqlGraphMutationBoundary boundary
    )
    {
        if (!ReferenceEquals(lease.MutationBoundary, boundary))
        {
            throw new InvalidOperationException("The native health probe must use its actual mutation boundary.");
        }
    }

    private static async Task DisposeCleanupAsync(
        MySqlGraphMutationBoundary boundary,
        IAsyncDisposable? owner
    )
    {
        // WHY: With no supplied primary this helper returns the actual cleanup object. Mutation
        // observations never synthesize an aggregate around independently attempted Graph cleanup.
        var failure = await GraphReadCleanup
            .CaptureAsync(owner, null)
            .ConfigureAwait(false);

        if (failure is not null)
        {
            boundary.RecordCleanup(failure);
        }
    }

    /// <summary>Validates one native activity result, including the absence of a second row.</summary>
    internal static async ValueTask<(bool Active, string? Database)> ReadTransactionStateRowAsync(
        DbDataReader reader,
        CancellationToken cleanupCancellationToken,
        Action<MySqlGraphRuntimeFacts>? onMariaDbEntry = null
    )
    {
        if (!await reader
            .ReadAsync(cleanupCancellationToken)
            .ConfigureAwait(false))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native server did not return its transaction activity.");
        }

        // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does not
        // block; the async overload would only add a state machine per cell.
        // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
        if (reader.IsDBNull(0))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native transaction profile does not provide a qualified activity witness.");
        }

        var active = reader.GetBoolean(0);
        var database = reader.IsDBNull(1)
            ? null
            : reader.GetString(1);

        if (active && onMariaDbEntry is not null)
        {
            var facts = new MySqlGraphRuntimeFacts(reader.GetString(2), database, reader.GetInt64(3));

            if (!facts.IsMariaDb)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native entry profile disagrees with the server handshake.");
            }

            onMariaDbEntry(facts);
        }

        if (await reader
            .ReadAsync(cleanupCancellationToken)
            .ConfigureAwait(false))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native transaction activity returned more than one row.");
        }

        return (active, database);
    }
}
