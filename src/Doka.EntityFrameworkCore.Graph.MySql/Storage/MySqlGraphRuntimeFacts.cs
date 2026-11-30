namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>
/// Retains operation-local server and consumed-table facts, never connection credentials or host rows.
/// </summary>
internal sealed partial class MySqlGraphRuntimeFacts
{
    private const string MariaDbTransactionStateSql = "SELECT @@in_transaction, DATABASE()";

    private const string MySqlInactiveTransactionStateSql =
        "SELECT CASE WHEN @@autocommit = 1 THEN FALSE ELSE NULL END, DATABASE()";

    private readonly HashSet<(string? Schema, string Table)> _transactionalTables = [];

    private MySqlGraphRuntimeFacts(
        string version,
        string? database,
        long pageSize
    )
    {
        VersionText = version;
        Database = database;
        PageSize = pageSize;
        Capabilities = MySqlGraphServerCapabilities.FromVersion(version);
    }

    internal string VersionText { get; }
    internal string? Database { get; }
    internal long PageSize { get; }
    internal bool IsMariaDb => Capabilities.IsMariaDb;

    /// <summary>Gets feature baselines derived once from these operation-local native server facts.</summary>
    internal MySqlGraphServerCapabilities Capabilities { get; }

    /// <summary>Samples native activity on the original session under the forward execution clock.</summary>
    internal static async ValueTask<(bool Active, string? Database)> ReadTransactionStateAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var access = new Access(lease, execution);
        access.Validate(cancellationToken);
        (bool Active, string? Database) state = default;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            var dispatched = await ReadTransactionMetadataAsync(lease, execution, cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);
            state = await ReadTransactionStateRowAsync(data, cancellationToken)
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

    private static async ValueTask DisposeCleanupAsync(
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

    private static async ValueTask<(bool Active, string? Database)> ReadTransactionStateRowAsync(
        DbDataReader reader,
        CancellationToken cleanupCancellationToken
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

    /// <summary>Reads native facts in the same session and clock as the logical graph answer.</summary>
    internal static ValueTask<MySqlGraphRuntimeFacts> ReadAsync(
        MySqlGraphSession session,
        CancellationToken cancellationToken
    ) => ReadAsync(new Access(session), cancellationToken);

    /// <summary>Reads the same native execution facts on an existing mutation lease and clock.</summary>
    internal static ValueTask<MySqlGraphRuntimeFacts> ReadAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    ) => ReadAsync(new Access(lease, execution), cancellationToken);

    private static async ValueTask<MySqlGraphRuntimeFacts> ReadAsync(
        Access access,
        CancellationToken cancellationToken
    )
    {
        MySqlGraphRuntimeFacts? result = null;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            var dispatched = await access
                .ReadAsync(
                    "SELECT VERSION(), DATABASE(), @@innodb_page_size",
                    [],
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (!await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native server did not return its graph execution facts.");
            }

            var mappings = access.Context.GetService<IRelationalTypeMappingSource>();
            var text = mappings.FindMapping(typeof(string))
                ?? throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native provider has no string reader mapping.");

            var integer = mappings.FindMapping(typeof(long))
                ?? throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native provider has no integer reader mapping.");

            result = new MySqlGraphRuntimeFacts(
                (string)MySqlGraphValueReader.ReadValue(data, 0, text)!,
                (string?)MySqlGraphValueReader.ReadValue(data, 1, text),
                (long)MySqlGraphValueReader.ReadValue(data, 2, integer)!);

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

        return result
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native runtime facts were not captured.");
    }

    /// <summary>
    /// Checks only actually consumed host tables before a multistep answer relies on InnoDB isolation.
    /// </summary>
    internal ValueTask EnsureTransactionalAsync(
        MySqlGraphSession session,
        IEnumerable<IEntityType> entities,
        CancellationToken cancellationToken
    ) => EnsureTransactionalAsync(new Access(session), entities, cancellationToken);

    /// <summary>Qualifies mutation-consumed tables through the same batch parser and operation-local cache.</summary>
    internal ValueTask EnsureTransactionalAsync(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution,
        IEnumerable<IEntityType> entities,
        CancellationToken cancellationToken
    )
    {
        var access = new Access(lease, execution);
        access.Validate(cancellationToken);

        return EnsureTransactionalAsync(access, entities, cancellationToken);
    }

    private async ValueTask EnsureTransactionalAsync(
        Access access,
        IEnumerable<IEntityType> entities,
        CancellationToken cancellationToken
    )
    {
        List<(string? Schema, string Table)>? requested = null;
        HashSet<(string? Schema, string Table)>? distinct = null;

        foreach (var entity in entities)
        {
            foreach (var mapping in entity.GetTableMappings())
            {
                var table = mapping.Table;
                var address = (table.Schema ?? Database, table.Name);

                if (!_transactionalTables.Contains(address)
                    && (distinct ??= []).Add(address))
                {
                    (requested ??= []).Add(address);
                }
            }
        }

        if (requested is null)
        {
            return;
        }

        var text = access
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native provider has no text mapping for schema qualification.");

        // WHY: Qualification cost follows bounded table batches, rather than another round trip
        // for every source. The ordinal proves every requested table returned exactly once.
        for (var offset = 0; offset < requested.Count;)
        {
            var count = Math.Min(128, requested.Count - offset);
            var sql = new StringBuilder("SELECT requested.Ordinal, actual.ENGINE FROM (");
            var parameters = new MySqlGraphParameter[count * 2];

            for (var index = 0; index < count; index++)
            {
                var suffix = index.ToString(CultureInfo.InvariantCulture);
                var address = requested[offset + index];

                if (index != 0)
                {
                    sql.Append(" UNION ALL ");
                }

                sql
                    .Append("SELECT ")
                    .Append(suffix)
                    .Append(" AS Ordinal, @s")
                    .Append(suffix)
                    .Append(" AS RequestedSchema, @t")
                    .Append(suffix)
                    .Append(" AS RequestedTable");

                parameters[index * 2] = new MySqlGraphParameter("s" + suffix, text, address.Schema, true);
                parameters[index * 2 + 1] = new MySqlGraphParameter("t" + suffix, text, address.Table, false);
            }

            sql.Append(
                """
                ) AS requested LEFT JOIN information_schema.TABLES AS actual ON actual.TABLE_SCHEMA =
                 COALESCE(requested.RequestedSchema, DATABASE()) AND actual.TABLE_NAME =
                 requested.RequestedTable ORDER BY requested.Ordinal
                """);

            var observed = 0;

            RelationalDataReader? reader = null;
            Exception? primary = null;

            try
            {
                var dispatched = await access
                    .ReadAsync(sql.ToString(), parameters, cancellationToken)
                    .ConfigureAwait(false);

                reader = dispatched.Reader;
                var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

                while (await data
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false))
                {
                    // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter
                    // does not block; the async overload would only add a state machine per cell.
                    // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                    if (observed >= count
                        || data.GetInt32(0) != observed
                        || data.IsDBNull(1)
                        || !string.Equals(
                            data.GetString(1),
                            "InnoDB",
                            StringComparison.OrdinalIgnoreCase))
                    {
                        throw UnqualifiedTable();
                    }

                    observed++;
                }

                if (observed != count)
                {
                    throw UnqualifiedTable();
                }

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

            for (var index = 0; index < count; index++)
            {
                _transactionalTables.Add(requested[offset + index]);
            }

            offset += count;
        }
    }

    private static GraphQueryException UnqualifiedTable() => new(
        GraphQueryFailureReason.IncompatibleReadView,
        "A consumed graph table has no qualified transactional InnoDB read view.");

    /// <summary>Adapts the borrowed native owner without another SQL builder, closure or lifetime.</summary>
    private readonly struct Access
    {
        private readonly MySqlGraphSession? _session;
        private readonly MySqlGraphSessionLease? _lease;
        private readonly GraphExecutionScope _execution;

        internal Access(
            MySqlGraphSession session
        )
        {
            _session = session;
            _lease = null;
            _execution = session.Execution;
        }

        internal Access(
            MySqlGraphSessionLease lease,
            GraphExecutionScope execution
        )
        {
            _session = null;
            _lease = lease;
            _execution = execution;
        }

        internal DbContext Context => _session?.Context ?? _lease!.Context;

        internal ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadAsync(
            string sql,
            IReadOnlyList<MySqlGraphParameter> parameters,
            CancellationToken cancellationToken
        ) => _session is { } session
            ? MySqlGraphCommand.ReadNativeMetadataAsync(session, sql, parameters, cancellationToken)
            : MySqlGraphCommand.ReadNativeMetadataAsync(_lease!, _execution, sql, parameters, cancellationToken);

        internal ValueTask<Exception?> DisposeAsync(
            IAsyncDisposable? owner,
            Exception? primary
        ) => _lease?.MutationBoundary is { } boundary
            ? MySqlGraphMutationCleanup.DisposeAsync(boundary, owner, primary)
            : GraphReadCleanup.CaptureAsync(owner, primary);

        internal void Validate(
            CancellationToken cancellationToken
        )
        {
            if (_session is { } session)
            {
                session.Validate(cancellationToken);

                return;
            }

            _lease!.ValidateNativeTransaction();
            _execution.Checkpoint(cancellationToken);
        }
    }
}
