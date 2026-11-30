namespace Doka.EntityFrameworkCore.Graph.Sqlite;

/// <summary>Qualifies the loaded SQLite library, actual handle and native transaction state.</summary>
internal sealed partial class SqliteGraphReadPlatform : GraphRelationalReadPlatform
{
    internal static readonly SqliteGraphReadPlatform Instance = new();

    internal override GraphRelationalWorkspaceDialect WorkspaceDialect => SqliteGraphWorkspaceDialect.Instance;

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
            .OpenAsync<SqliteConnection>(
                binding,
                execution,
                static native => new Identity(native),
                cancellationToken)
            .ConfigureAwait(false);

        try
        {
            var session = new Session(lease);
            await session
                .RequireNativeLibraryAsync(cancellationToken)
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
        private readonly sqlite3? _handle;
        private readonly SqliteConnection _native;

        public Identity(
            SqliteConnection native
        )
        {
            _native = native;
            _handle = native.Handle;
        }

        internal override void Validate()
        {
            if (_native.State is not ConnectionState.Open
                || _handle is null
                || !ReferenceEquals(_native.Handle, _handle))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.SessionChanged,
                    "The actual SQLite handle changed during graph execution.");
            }
        }
    }

    private sealed partial class Session : GraphRelationalOwnedReadSession
    {
        public Session(
            GraphRelationalSessionLease lease
        )
            : base(lease) { }

        internal async ValueTask RequireNativeLibraryAsync(
            CancellationToken cancellationToken
        )
        {
            var command = Lease.CreateCommand(
                "SELECT sqlite_version(), sqlite_source_id()",
                cancellationToken);

            await using var commandDisposal = command.ConfigureAwait(false);

            var reader = await command
                .ExecuteReaderAsync(cancellationToken)
                .ConfigureAwait(false);

            await using var readerDisposal = reader.ConfigureAwait(false);

            if (!await reader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || !Version.TryParse(reader.GetString(0), out var version)
                || version < new Version(3, 46, 1)
                || string.IsNullOrWhiteSpace(reader.GetString(1)))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The actual loaded SQLite library must be version 3.46.1 or later.");
            }

            Validate(Lease.Execution, cancellationToken);
        }

        internal override void Validate(
            GraphExecutionScope execution,
            CancellationToken cancellationToken
        )
        {
            base.Validate(execution, cancellationToken);

            if (Lease.NativeTransaction is not null)
            {
                RequireActiveTransaction();
            }
        }

        internal override async ValueTask RequireReadViewAsync(
            IReadOnlyList<IEntityType> consumedEntities,
            CancellationToken cancellationToken
        )
        {
            Validate(Lease.Execution, cancellationToken);

            if (Lease.NativeTransaction is not SqliteTransaction { IsolationLevel: IsolationLevel.Serializable })
            {
                throw Incompatible();
            }

            RequireActiveTransaction();
            var command = Lease.CreateCommand("PRAGMA read_uncommitted", cancellationToken);
            await using var commandDisposal = command.ConfigureAwait(false);
            var uncommitted = await command
                .ExecuteScalarAsync(cancellationToken)
                .ConfigureAwait(false);

            if (Convert.ToInt64(uncommitted, CultureInfo.InvariantCulture) != 0)
            {
                throw Incompatible();
            }

            // WHY: SQLite serializes writers or retains a WAL snapshot while this explicit transaction
            // stays active. Shared-cache dirty reads are excluded by the observed pragma, not its default.
            await RequireTablesAsync(consumedEntities, cancellationToken)
                .ConfigureAwait(false);

            Validate(Lease.Execution, cancellationToken);
        }

        private void RequireActiveTransaction()
        {
            var native = (SqliteConnection)Lease.NativeConnection;

            if (native.Handle is not { } handle
                || raw.sqlite3_get_autocommit(handle) != 0)
            {
                throw Incompatible();
            }
        }

        private static GraphQueryException Incompatible() => new(
            GraphQueryFailureReason.IncompatibleReadView,
            "Multi-step SQLite graph reads require an active serializable Host transaction without dirty reads.");
    }
}
