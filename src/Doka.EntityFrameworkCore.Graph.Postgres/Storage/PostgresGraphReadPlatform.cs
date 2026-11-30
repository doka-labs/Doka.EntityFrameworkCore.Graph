namespace Doka.EntityFrameworkCore.Graph.Postgres;

/// <summary>Provides PostgreSQL's actual session and repeatable native read-view facts.</summary>
internal sealed partial class PostgresGraphReadPlatform : GraphRelationalReadPlatform
{
    internal static readonly PostgresGraphReadPlatform Instance = new();

    internal override GraphRelationalWorkspaceDialect WorkspaceDialect => PostgresGraphWorkspaceDialect.Instance;

    /// <summary>Reads the existing native session owner's observed complete-index capacity facts.</summary>
    internal static PostgresGraphLookupLimits GetLookupLimits(
        GraphRelationalReadSession session
    )
    {
        session.Validate(session.Execution, CancellationToken.None);

        return session is Session { LookupLimits: { } limits }
            ? limits
            : throw GraphRelationalLookupInventory.Invalid();
    }

    // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them as
    // object.
    internal override IQueryable SeekAfter(
        DbContext context,
        IQueryable root,
        GraphSourceDescriptor source,
        IReadOnlyList<IProperty> locator,
        IReadOnlyList<object?> last
    ) => GraphRelationalSeek.After(root, source, locator, last, context);

    internal override IEqualityComparer<T> CanonicalComparer<T>(
        GraphKeyDescriptor key
    ) => GraphRelationalCanonicalComparer<T>.Get(key);

    internal override async ValueTask<GraphRelationalReadSession> OpenSessionAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        CancellationToken cancellationToken
    )
    {
        var lease = await GraphRelationalSessionLease
            .OpenAsync<NpgsqlConnection>(
                binding,
                execution,
                static native => new Identity(native),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var session = new Session(lease);
            await session
                .RequireNativeDatabaseAsync(cancellationToken)
                .ConfigureAwait(false);

            return session;
        }
        catch (Exception primary)
        {
            try
            {
                await lease
                    .DisposeAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception cleanup)
            {
                throw new AggregateException(primary, cleanup);
            }

            throw;
        }
    }

    private sealed class Identity : GraphRelationalSessionIdentity
    {
        private readonly NpgsqlConnection _native;

        private readonly int _processId;

        public Identity(
            NpgsqlConnection native
        )
        {
            _native = native;
            _processId = native.ProcessID;
        }

        internal override void Validate()
        {
            if (_native.State is not ConnectionState.Open
                || _native.ProcessID != _processId)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The actual PostgreSQL backend changed during graph execution.");
            }
        }
    }

    private sealed partial class Session : GraphRelationalOwnedReadSession
    {
        public Session(
            GraphRelationalSessionLease lease
        )
            : base(lease) { }

        internal PostgresGraphLookupLimits? LookupLimits { get; private set; }

        internal async ValueTask RequireNativeDatabaseAsync(
            CancellationToken cancellationToken
        )
        {
            var command = Lease.CreateCommand(
                """
                SELECT pg_backend_pid(), current_database(), current_setting('server_version_num'),
                current_setting('block_size')::integer, current_setting('max_index_keys')::integer,
                pg_catalog.pg_encoding_max_length(pg_catalog.pg_char_to_encoding(current_setting(
                'server_encoding')))
                """,
                cancellationToken);

            await using var commandDisposal = command.ConfigureAwait(false);

            var reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            await using var readerDisposal = reader.ConfigureAwait(false);

            if (!await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.GetInt32(0) != ((NpgsqlConnection)Lease.NativeConnection).ProcessID
                || !StringComparer.Ordinal.Equals(reader.GetString(1), Lease.NativeConnection.Database)
                || !int.TryParse(reader.GetString(2), NumberStyles.None, CultureInfo.InvariantCulture, out var version)
                || version < 150000)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The native PostgreSQL session or supported server version could not be qualified.");
            }

            var blockSize = reader.GetInt32(3);
            var maximumKeys = reader.GetInt32(4);
            var maximumCharacterBytes = reader.GetInt32(5);

            if (blockSize is < 1024 or > 32768
                || (blockSize & (blockSize - 1)) != 0
                || maximumKeys is < 1 or > 1600
                || maximumCharacterBytes is < 1 or > 6)
            {
                throw GraphRelationalLookupInventory.Invalid();
            }

            LookupLimits = new PostgresGraphLookupLimits(blockSize, maximumKeys, maximumCharacterBytes);
            Validate(Lease.Execution, cancellationToken);
        }

        internal override void Validate(
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            base.Validate(execution, cancellationToken);

            if (Lease.NativeTransaction is NpgsqlTransaction transaction)
            {
                try
                {
                    // WHY: Native wire transaction completion can precede EF wrapper disposal.
                    // This versioned Npgsql getter checks actual connector transaction status.
                    _ = transaction.IsolationLevel;
                }
                catch (InvalidOperationException failure)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.SessionChanged,
                        "The captured native PostgreSQL transaction is no longer active.",
                        failure);
                }
            }
        }

        internal override async ValueTask RequireReadViewAsync(
            IReadOnlyList<IEntityType> consumedEntities,
            CancellationToken cancellationToken
        )
        {
            Validate(Lease.Execution, cancellationToken);

            if (Lease.NativeTransaction is not NpgsqlTransaction
                {
                    IsolationLevel: IsolationLevel.RepeatableRead
                    or IsolationLevel.Serializable
                    or IsolationLevel.Snapshot,
                })
            {
                throw Incompatible();
            }

            // WHY: Npgsql's public IsolationLevel getter rejects the connector's completed native
            // transaction. SHOW additionally observes the actual current isolation without creating
            // a savepoint, changing isolation or leaving a marker behind after cancellation.
            var command = Lease.CreateCommand("SHOW transaction_isolation", cancellationToken);
            await using (command.ConfigureAwait(false))
            {
                var isolation = await command
                    .ExecuteScalarAsync(cancellationToken)
                    .ConfigureAwait(false);

                if (isolation is not ("repeatable read" or "serializable"))
                {
                    throw Incompatible();
                }
            }

            await RequireTablesAsync(consumedEntities, cancellationToken)
                .ConfigureAwait(false);

            Validate(Lease.Execution, cancellationToken);
        }

        private static GraphQueryException Incompatible() => new(
            GraphQueryFailureReason.IncompatibleReadView,
            "Multi-step PostgreSQL graph reads require an active repeatable-read or serializable Host transaction.");
    }
}

/// <summary>Retains actual preset PostgreSQL index limits for precisely one owned native session.</summary>
internal sealed record PostgresGraphLookupLimits(
    int BlockSize,
    int MaximumKeys,
    int MaximumCharacterBytes
);
