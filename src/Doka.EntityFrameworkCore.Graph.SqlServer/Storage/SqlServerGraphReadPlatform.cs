namespace Doka.EntityFrameworkCore.Graph.SqlServer;

/// <summary>Supplies bounded secondary-provider session facts without changing primary-provider behavior.</summary>
internal sealed partial class SqlServerGraphReadPlatform : GraphRelationalReadPlatform
{
    internal static readonly SqlServerGraphReadPlatform Instance = new();

    internal override GraphRelationalWorkspaceDialect WorkspaceDialect => SqlServerGraphWorkspaceDialect.Instance;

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
            .OpenAsync<SqlConnection>(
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
        private readonly Guid _connectionId;
        private readonly SqlConnection _native;
        private readonly int _processId;

        public Identity(
            SqlConnection native
        )
        {
            _native = native;
            _connectionId = native.ClientConnectionId;
            _processId = native.ServerProcessId;
        }

        internal override void Validate()
        {
            if (_native.State is not ConnectionState.Open
                || _native.ClientConnectionId != _connectionId
                || _native.ServerProcessId != _processId)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The actual SQL Server physical session changed during graph execution.");
            }
        }
    }

    private sealed partial class Session : GraphRelationalOwnedReadSession
    {
        public Session(
            GraphRelationalSessionLease lease
        )
            : base(lease) { }

        internal async ValueTask RequireNativeDatabaseAsync(
            CancellationToken cancellationToken
        )
        {
            var command = Lease.CreateCommand(
                "SELECT @@SPID, DB_NAME(), CONVERT(int, SERVERPROPERTY('ProductMajorVersion'))",
                cancellationToken);

            await using var commandDisposal = command.ConfigureAwait(false);

            var reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            await using var readerDisposal = reader.ConfigureAwait(false);

            if (!await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture)
                != ((SqlConnection)Lease.NativeConnection).ServerProcessId
                || !StringComparer.Ordinal.Equals(reader.GetString(1), Lease.NativeConnection.Database)
                || reader.GetInt32(2) < 15)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The actual SQL Server session or supported server version could not be qualified.");
            }

            Validate(Lease.Execution, cancellationToken);
        }

        internal override async ValueTask RequireReadViewAsync(
            IReadOnlyList<IEntityType> consumedEntities,
            CancellationToken cancellationToken
        )
        {
            Validate(Lease.Execution, cancellationToken);

            if (Lease.NativeTransaction is not SqlTransaction
                {
                    IsolationLevel: IsolationLevel.Snapshot or IsolationLevel.Serializable,
                })
            {
                throw Incompatible();
            }

            // WHY: SQL Server repeatable-read permits phantoms and RCSI is statement-scoped.
            // Read the actual current-session isolation and transaction state instead of inferring
            // a multi-statement snapshot from either its EF setting or the database's RCSI flag.
            const string sql = """
                SELECT XACT_STATE(), @@TRANCOUNT, transaction_isolation_level
                FROM sys.dm_exec_sessions
                WHERE session_id = @@SPID
                """;

            var command = Lease.CreateCommand(sql, cancellationToken);
            await using (command.ConfigureAwait(false))
            {
                var reader = await command
                    .ExecuteReaderAsync(cancellationToken)
                    .ConfigureAwait(false);

                await using (reader.ConfigureAwait(false))
                {
                    if (!await reader
                            .ReadAsync(cancellationToken)
                            .ConfigureAwait(false)
                        || Convert.ToInt32(reader.GetValue(0), CultureInfo.InvariantCulture) != 1
                        || reader.GetInt32(1) < 1
                        || Convert.ToInt32(reader.GetValue(2), CultureInfo.InvariantCulture) is not (4 or 5))
                    {
                        throw Incompatible();
                    }
                }
            }

            await RequireTablesAsync(consumedEntities, cancellationToken)
                .ConfigureAwait(false);

            Validate(Lease.Execution, cancellationToken);
        }

        private static GraphQueryException Incompatible() => new(
            GraphQueryFailureReason.IncompatibleReadView,
            "Multi-step SQL Server graph reads require an active committable snapshot or serializable transaction.");
    }
}
