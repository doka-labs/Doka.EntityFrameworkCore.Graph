namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Checks native table facts under retained metadata protection and the Host mapping contract.</summary>
internal static class MySqlGraphNativeTableFacts
{
    /// <summary>Requires fresh actual InnoDB table facts after real protection reading and before its marker.</summary>
    internal static ValueTask RequireProtectedInnoDbTableAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationTable table,
        CancellationToken cancellationToken
    )
    {
        scope.Validate(cancellationToken);

        if (!ReferenceEquals(table.Metadata.Model, scope.Lease.Context.Model))
        {
            throw Unqualified("The protected table belongs to another actual mapped model.");
        }

        return scope
            .GetNativeTableFactsCache()
            .RequireInnoDbAsync(table, cancellationToken);
    }

    /// <summary>Checks actual object kind after the finite observer has acquired its retained metadata guard.</summary>
    internal static ValueTask RequirePermanentTableAsync(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        CancellationToken cancellationToken
    ) => owner.Scope is { } scope
        ? scope
            .GetNativeTableFactsCache()
            .RequirePermanentAsync(owner, table, cancellationToken)
        : RequirePermanentCoreAsync(owner, table, cancellationToken);

    private static async ValueTask RequirePermanentCoreAsync(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);
        owner.RequireTransaction();
        var facts = await owner
            .RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        RequireCatalogProfile(facts);
        var actual = await ReadCatalogAsync(owner, table, facts, cancellationToken)
            .ConfigureAwait(false);

        RequirePermanent(actual);
    }

    private static void RequirePermanent(
        Observation actual
    )
    {
        if ((actual.HasTemporaryStatusColumn
                ? actual.Temporary is not "N"
                : actual.Temporary is not null)
            || actual.Kind is not ("BASE TABLE" or "SYSTEM VERSIONED"))
        {
            throw Unsupported("The native catalog does not match the required permanent base-table mapping.");
        }
    }

    private static void RequireCatalogProfile(
        MySqlGraphRuntimeFacts facts
    )
    {
        // WHY: Native feature minima are shared with other readers; the test-image matrix
        // does not decide whether a later server can expose its actual catalog facts.
        if (!facts.Capabilities.HasSupportedBaseline)
        {
            throw Unqualified("Actual table-kind observation is not qualified for this native server profile.");
        }
    }

    private static async ValueTask<Observation> ReadCatalogAsync(
        MySqlGraphNativeMetadataReader owner,
        StoreObjectIdentifier table,
        MySqlGraphRuntimeFacts facts,
        CancellationToken cancellationToken
    )
    {
        owner.Validate(cancellationToken);
        owner.RequireTransaction();

        var relational = owner.Context.Model.GetRelationalModel();
        var mapped = relational.FindTable(table.Name, table.Schema);

        if (mapped is null
            && (table.Schema is null
                || StringComparer.Ordinal.Equals(table.Schema, facts.Database)))
        {
            mapped = relational.FindTable(table.Name, null);
        }

        if (mapped is null)
        {
            throw Unqualified("Native table qualification requires the actual closed mapped table.");
        }

        var mapping = owner
                .Context
                .GetService<IRelationalTypeMappingSource>()
                .FindMapping(typeof(string))
            ?? throw Unqualified("Native table qualification requires its existing text mapping.");

        var parameters = new[]
        {
            new MySqlGraphParameter("schema", mapping, table.Schema, true),
            new MySqlGraphParameter("table", mapping, table.Name, false),
        };

        Observation? actual = null;
        var count = 0;
        var nonbase = false;
        RelationalDataReader? reader = null;
        Exception? primary = null;

        try
        {
            // WHY: Filtering BASE TABLE or TEMPORARY first would hide a session shadow and
            // incorrectly certify its permanent namesake. Every matching catalog row is observed.
            // WHY: MySQL's catalog has no temporary-table inventory. NULL records that absent
            // capability explicitly; the Host physical-mapping prerequisite supplies shadow exclusion.
            // It is not a fabricated observation that the resolved object is permanent. See D-046.
            var temporary = facts.Capabilities.HasTemporaryStatusColumn
                ? "TEMPORARY"
                : "NULL AS TEMPORARY";

            var dispatched = await owner
                .ReadAsync(
                    $$"""
                    SELECT TABLE_SCHEMA, TABLE_NAME, TABLE_TYPE, {{temporary}}, ENGINE
                     FROM information_schema.TABLES WHERE TABLE_SCHEMA = COALESCE(@schema, DATABASE()) AND
                     TABLE_NAME = @table
                    """,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            reader = dispatched.Reader;
            var data = MySqlGraphNativeMetadataReader.RequireNativeProjection(dispatched.NativeReader);

            if (data.FieldCount != 5)
            {
                throw Unqualified("The actual table catalog returned an unexpected result shape.");
            }

            while (await data
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                owner.Validate(cancellationToken);
                var schema = data.GetString(0);
                var name = data.GetString(1);
                var kind = data.GetString(2);

                // WHY: The reader is not sequential, so ReadAsync has the row in memory and the synchronous getter does
                // not block; the async overload would only add a state machine per cell.
                // https://learn.microsoft.com/dotnet/api/system.data.common.dbdatareader.isdbnullasync
                var temporaryStatus = data.IsDBNull(3)
                    ? null
                    : data.GetString(3);

                var engine = data.IsDBNull(4)
                    ? null
                    : data.GetString(4);

                nonbase |= (facts.Capabilities.HasTemporaryStatusColumn
                        ? temporaryStatus is not "N"
                        : temporaryStatus is not null)
                    || kind is not ("BASE TABLE" or "SYSTEM VERSIONED");

                if (count < 2)
                {
                    count++;
                }

                if (count == 1)
                {
                    actual = new Observation(
                        StoreObjectIdentifier.Table(name, schema),
                        kind,
                        temporaryStatus,
                        facts.Capabilities.HasTemporaryStatusColumn,
                        engine);
                }
            }

            if (nonbase)
            {
                throw Unsupported("A same-address temporary or nonbase object prevents native table proof.");
            }

            if (count != 1
                || actual is null
                || await data
                    .NextResultAsync(cancellationToken)
                    .ConfigureAwait(false))
            {
                throw Unqualified("The actual native table is missing or has ambiguous same-address objects.");
            }

            owner.Validate(cancellationToken);
        }
        catch (Exception failure)
        {
            primary = failure;
        }

        primary = await owner
            .DisposeAsync(reader, primary)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(primary);
        owner.Validate(cancellationToken);

        return actual ?? throw Unqualified("The actual native table was not observed.");
    }

    private static GraphQueryException Unqualified(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);

    private sealed record Observation(
        StoreObjectIdentifier Address,
        string Kind,
        string? Temporary,
        bool HasTemporaryStatusColumn,
        string? Engine
    );

    /// <summary>Retains mapped table facts while the real forward scope owns their metadata locks.</summary>
    internal sealed class Cache
    {
        private readonly MySqlGraphMutationScope _scope;
        private Dictionary<string, string>? _characterSets;
        private bool _invalidated;
        private bool _nativeCatalogQualified;

        private Dictionary<StoreObjectIdentifier, Observation>? _tables;

        public Cache(
            MySqlGraphMutationScope scope
        )
        {
            _scope = scope;
        }

        /// <summary>Revokes every retained fact when the actual scope compensates, ends or loses its epoch.</summary>
        internal void Invalidate()
        {
            _invalidated = true;
            _tables?.Clear();
            _tables = null;
            _characterSets?.Clear();
            _characterSets = null;
        }

        /// <summary>Resolves the actual collation domain once within this live native operation.</summary>
        internal async ValueTask<string> GetCharacterSetAsync(
            string collation,
            CancellationToken cancellationToken
        )
        {
            _scope.Validate(cancellationToken);
            if (_invalidated)
            {
                throw Unqualified("The native collation observation no longer belongs to a forward scope.");
            }

            if (_characterSets is not null
                && _characterSets.TryGetValue(collation, out var cached))
            {
                return cached;
            }

            if (!_nativeCatalogQualified)
            {
                RequireCatalogProfile(
                    await _scope
                        .GetRuntimeFactsAsync(cancellationToken)
                        .ConfigureAwait(false));

                _nativeCatalogQualified = true;
            }

            using var observation = _scope.BeginNativeScalarObservation(cancellationToken);
            var mapping = _scope
                    .Lease
                    .Context
                    .GetService<IRelationalTypeMappingSource>()
                    .FindMapping(typeof(string))
                ?? throw Unqualified("A native collation observation requires the actual text mapping.");

            RelationalDataReader? reader = null;
            string? characterSet = null;
            Exception? failure = null;
            try
            {
                var result = await MySqlGraphCommand
                    .ReadProtectionAsync(
                        _scope.Lease,
                        _scope.Execution,
                        """
                        SELECT COLLATION_NAME, CHARACTER_SET_NAME FROM information_schema.COLLATIONS WHERE
                         COLLATION_NAME = @collation
                        """,
                        [
                            new MySqlGraphParameter(
                                "collation",
                                mapping,
                                collation,
                                false),
                        ],
                        cancellationToken)
                    .ConfigureAwait(false);

                reader = result.Reader;
                var native = MySqlGraphNativeMetadataReader.RequireNativeProjection(result.NativeReader);
                if (native.FieldCount != 2
                    || native.GetName(0) != "COLLATION_NAME"
                    || native.GetName(1) != "CHARACTER_SET_NAME"
                    || native.GetFieldType(0) != typeof(string)
                    || native.GetFieldType(1) != typeof(string)
                    || !await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unqualified("The native collation catalog did not supply its exact scalar domain.");
                }

                _scope.Execution.AcquireTransition();
                var actual = native.GetString(0);
                characterSet = native.GetString(1);
                if (!StringComparer.OrdinalIgnoreCase.Equals(actual, collation)
                    || characterSet.Length is < 1 or > 64
                    || characterSet.Any(character => character is not (>= 'a' and <= 'z'
                        or >= 'A' and <= 'Z'
                        or >= '0' and <= '9'
                        or '_'))
                    || await native
                        .ReadAsync(cancellationToken)
                        .ConfigureAwait(false))
                {
                    throw Unqualified("The actual collation has no unique qualified character-set identifier.");
                }

                observation.RequireScalarCurrent(_scope, cancellationToken);
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(_scope.Boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            observation.RequireScalarCurrent(_scope, cancellationToken);
            var completed = characterSet
                ?? throw Unqualified("The native collation observation did not complete.");

            (_characterSets ??= new Dictionary<string, string>(StringComparer.Ordinal)).Add(collation, completed);

            return completed;
        }

        internal string RequireCharacterSet(
            string collation
        )
        {
            _scope.Validate(CancellationToken.None);

            return !_invalidated && _characterSets is not null && _characterSets.TryGetValue(collation, out var value)
                ? value
                : throw Unqualified("Observe the actual collation domain before native comparison.");
        }

        internal async ValueTask RequireInnoDbAsync(
            MySqlGraphMutationTable table,
            CancellationToken cancellationToken
        )
        {
            var actual = await GetAsync(
                    new MySqlGraphNativeMetadataReader(_scope),
                    table.Store,
                    cancellationToken)
                .ConfigureAwait(false);

            RequirePermanent(actual);

            if (!StringComparer.OrdinalIgnoreCase.Equals(actual.Engine, "InnoDB"))
            {
                throw Unqualified("The actual protected permanent table is not transactional InnoDB.");
            }
        }

        internal async ValueTask RequirePermanentAsync(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table,
            CancellationToken cancellationToken
        )
        {
            if (!ReferenceEquals(owner.Scope, _scope))
            {
                throw Unqualified("The native table observation belongs to another actual scope.");
            }

            RequirePermanent(
                await GetAsync(owner, table, cancellationToken)
                    .ConfigureAwait(false));
        }

        private async ValueTask<Observation> GetAsync(
            MySqlGraphNativeMetadataReader owner,
            StoreObjectIdentifier table,
            CancellationToken cancellationToken
        )
        {
            // WHY: A cached schema result does not preserve the metadata lock after compensation.
            // Validate the real forward owner before every hit, independently of its table spelling.
            _scope.Validate(cancellationToken);

            if (_invalidated)
            {
                throw Unqualified("The original scope no longer owns its native table metadata qualification.");
            }

            var key = StoreObjectIdentifier.Table(table.Name, table.Schema ?? owner.NativeConnection.Database);

            if (_tables is not null
                && _tables.TryGetValue(key, out var cached))
            {
                return cached;
            }

            var facts = await owner
                .RuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            if (!_nativeCatalogQualified)
            {
                // WHY: The native runtime facts are immutable for this scope. Parse their
                // profile once while retaining table observations only after complete qualification.
                RequireCatalogProfile(facts);
                _nativeCatalogQualified = true;
            }

            var actual = await ReadCatalogAsync(owner, key, facts, cancellationToken)
                .ConfigureAwait(false);

            RequirePermanent(actual);
            _scope.Validate(cancellationToken);
            (_tables ??= []).Add(key, actual);

            // WHY: The server's resolved spelling is an observed alias, unlike a CLR case-fold.
            // Retain it alongside this exact mapped request without inventing identifier equality.
            _tables.TryAdd(actual.Address, actual);

            return actual;
        }
    }
}

/// <summary>Shares actual metadata transport and caller-specific cleanup without another owner.</summary>
internal readonly struct MySqlGraphNativeMetadataReader
{
    private readonly MySqlGraphSession? _session;

    internal MySqlGraphNativeMetadataReader(
        MySqlGraphSession session
    )
    {
        _session = session;
        RequiredLease = null;
        Scope = null;
        Execution = session.Execution;
    }

    internal MySqlGraphNativeMetadataReader(
        MySqlGraphSessionLease lease,
        GraphExecutionScope execution
    )
    {
        _session = null;
        RequiredLease = lease;
        Scope = null;
        Execution = execution;
    }

    internal MySqlGraphNativeMetadataReader(
        MySqlGraphMutationScope scope
    )
    {
        _session = null;
        RequiredLease = scope.Lease;
        Scope = scope;
        Execution = scope.Execution;
    }

    internal MySqlGraphMutationScope? Scope { get; }

    internal DbContext Context => _session?.Context ?? RequiredLease.Context;

    internal MySqlConnection NativeConnection => _session?.ReadScope.NativeConnection
        ?? RequiredLease.NativeConnection;

    internal GraphExecutionScope Execution { get; }

    /// <summary>Gets the same actual lease for closed native metadata scratch execution.</summary>
    internal MySqlGraphSessionLease NativeLease => _session?.ReadScope.Lease ?? RequiredLease;

    /// <summary>Borrows the actual metadata owner without inventing a graph binding or mutation permission.</summary>
    internal async ValueTask<MySqlGraphWorksetContext> WorksetContextAsync(
        string projection,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var facts = await RuntimeFactsAsync(cancellationToken)
            .ConfigureAwait(false);

        return MySqlGraphWorksetContext.ForMetadata(this, facts, projection, cancellationToken);
    }

    /// <summary>Obtains fresh transaction activity without changing Host transaction ownership.</summary>
    internal ValueTask<(bool Active, string? Database)> TransactionStateAsync(
        CancellationToken cancellationToken
    ) => MySqlGraphRuntimeFacts.ReadTransactionStateAsync(
        _session?.ReadScope.Lease ?? RequiredLease,
        Execution,
        cancellationToken);

    private MySqlGraphSessionLease RequiredLease => field
        ?? throw new InvalidOperationException("The native column reader has no borrowed session.");

    internal void RequireTransaction()
    {
        var hasTransaction = _session is { } session
            ? session.ReadScope.Transaction is not null
            : RequiredLease.NativeTransaction is not null;

        if (!hasTransaction)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.IncompatibleReadView,
                "Finite column qualification requires an existing compatible Host transaction.");
        }
    }

    internal ValueTask<MySqlGraphRuntimeFacts> RuntimeFactsAsync(
        CancellationToken cancellationToken
    ) => true switch
    {
        _ when _session is { } session => ValueTask.FromResult(session.RuntimeFacts),
        _ when Scope is { } scope => scope.GetRuntimeFactsAsync(cancellationToken),
        _ => MySqlGraphRuntimeFacts.ReadAsync(RequiredLease, Execution, cancellationToken),
    };

    /// <summary>Retains the Host cleanup owner alongside the separately observed original native reader.</summary>
    internal ValueTask<(RelationalDataReader Reader, MySqlDataReader? NativeReader)> ReadAsync(
        string sql,
        IReadOnlyList<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    ) => _session is { } session
        ? MySqlGraphCommand.ReadNativeMetadataAsync(session, sql, parameters, cancellationToken)
        : MySqlGraphCommand.ReadNativeMetadataAsync(RequiredLease, Execution, sql, parameters, cancellationToken);

    /// <summary>Requires actual native execution before any catalog value can supply qualification.</summary>

    // WHY: Host readers may suppress execution or fabricate their rows and getters.
    // Decode only the observed driver projection; its original EF owner still controls cleanup.
    internal static MySqlDataReader RequireNativeProjection(
        MySqlDataReader? reader
    ) => reader
        ?? throw new GraphQueryException(
            GraphQueryFailureReason.QualificationUndetermined,
            "Native metadata qualification requires its genuine original driver reader.");

    internal void Validate(
        CancellationToken cancellationToken
    )
    {
        if (Scope is { } scope)
        {
            scope.Validate(cancellationToken);
        }
        else if (_session is { } session)
        {
            session.Validate(cancellationToken);
        }
        else
        {
            RequiredLease.ValidateNativeTransaction();
            Execution.Checkpoint(cancellationToken);
        }
    }

    internal ValueTask<Exception?> DisposeAsync(
        IAsyncDisposable? owner,
        Exception? primary
    ) => Scope is { } scope
        ? MySqlGraphMutationCleanup.DisposeAsync(scope.Boundary, owner, primary)
        : GraphReadCleanup.CaptureAsync(owner, primary);
}
