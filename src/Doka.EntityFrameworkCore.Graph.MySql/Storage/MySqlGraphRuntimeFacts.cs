namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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

    /// <summary>Shares a single positive width between result roles on the same native operation.</summary>
    internal (GraphNativePropertyFacts? Source, int Width) LookupWidth { get; set; }

    internal string VersionText { get; }
    internal string? Database { get; }
    internal long PageSize { get; }
    internal bool IsMariaDb => Capabilities.IsMariaDb;

    /// <summary>Gets feature baselines derived once from these operation-local native server facts.</summary>
    internal MySqlGraphServerCapabilities Capabilities { get; }

    /// <summary>Gets whether the SQL layer, not InnoDB, performs foreign key checks and cascades.</summary>
    private bool SqlLayerCascades { get; set; }

    /// <summary>Rejects adjacency where SQL-layer foreign key handling can leave rows of a cascading delete behind.</summary>

    // WHY: Measured on MySQL 9.7.4 with innodb_native_foreign_keys=OFF: deleting a parent whose child has two
    // ON DELETE CASCADE keys to it, while a grandchild cascades from that child, removed only one of the two child
    // rows and left the other referencing the deleted parent. Adjacency owners are such a grandchild of Host edges.
    // The same statements remove both rows on MySQL 8.4 and on MySQL 9.7.4 with innodb_native_foreign_keys=ON.
    internal void RequireCompleteCascades()
    {
        if (SqlLayerCascades)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "Graph adjacency on MySQL 9.6 and later requires the server option innodb_native_foreign_keys=ON; "
                + "SQL-layer foreign key handling can leave rows of a cascading delete behind.");
        }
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

        var facts = result
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native runtime facts were not captured.");

        if (facts.Capabilities.HasSqlLayerForeignKeys)
        {
            facts.SqlLayerCascades = !await ReadNativeForeignKeysAsync(access, cancellationToken)
                .ConfigureAwait(false);
        }

        return facts;
    }

    // WHY: The variable exists only from MySQL 9.6; reading it in the shared facts query would fail on every older
    // server and on MariaDB.
    private static async ValueTask<bool> ReadNativeForeignKeysAsync(
        Access access,
        CancellationToken cancellationToken
    )
    {
        bool? native = null;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            var dispatched = await access
                .ReadAsync("SELECT @@innodb_native_foreign_keys", [], cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (!await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native server did not report its foreign key handling.");
            }

            var integer = access
                    .Context
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(long))
                ?? throw new GraphQueryException(
                    GraphQueryFailureReason.QualificationUndetermined,
                    "The native provider has no integer reader mapping.");

            native = (long)MySqlGraphValueReader.ReadValue(data, 0, integer)! != 0;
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

        return native
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The native foreign key handling was not captured.");
    }

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
