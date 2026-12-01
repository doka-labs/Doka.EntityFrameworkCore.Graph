namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphSessionLease
{
    /// <summary>Gets only this actual opted-in producer's optional origin observer.</summary>
    internal MySqlGraphCommandExecutionObservation? ExecutionObservation => _executionObservation
        is { IsActive: true } observer
        ? observer
        : null;

    /// <summary>Preserves the scoped logger and adds optional correlation for this actual mutation owner.</summary>
    internal IRelationalCommandDiagnosticsLogger CommandDiagnostics
    {
        get
        {
            var inner = Context.GetService<IRelationalCommandDiagnosticsLogger>();
            var authority = HostProofAuthority;
            var authorityBoundary = authority?.BoundaryFor(this);
            var boundary = MutationBoundary ?? authorityBoundary;

            if (boundary is null
                && ExecutionObservation is null)
            {
                return inner;
            }

            // WHY: Actual mutation units need ADO-origin evidence even without Host proofs.
            // Ordinary read leases retain the original logger; authoritative catalog producers opt in.
            var selectedAuthority = authorityBoundary is not null && ReferenceEquals(authorityBoundary, boundary)
                ? authority
                : null;

            return _commandDiagnostics ??= new MySqlGraphCommandDiagnostics(inner, this, selectedAuthority, boundary);
        }
    }

    /// <summary>Binds actual mutation failure ownership to the already held physical-connection entry.</summary>
    internal void BindMutationBoundary(
        MySqlGraphMutationBoundary boundary
    )
    {
        ValidateOwnership();

        if (MutationBoundary is not null
            && !ReferenceEquals(MutationBoundary, boundary))
        {
            throw new InvalidOperationException("The native lease already belongs to another mutation boundary.");
        }

        _connectionLease.BindActive(this);
        MutationBoundary = boundary;
    }

    /// <summary>Begins actual Graph or lent EF execution without creating a Host-proof authority.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginCommandExecution(
        bool cleanup = false,
        string? protectionSql = null,
        MySqlGraphNativeParameter[]? protectionParameters = null
    )
    {
        if (MutationBoundary is not { } boundary)
        {
            return default;
        }

        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, boundary);

        return _executionObservation.Begin(
            protectionSql is null
                ? MySqlGraphCommandExecutionObservation.Envelope.Command(cleanup)
                : MySqlGraphCommandExecutionObservation.Envelope.Protection(
                    cleanup,
                    protectionSql,
                    protectionParameters));
    }

    /// <summary>Observes an explicit authoritative catalog reader without inventing a mutation owner.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginNativeMetadataRead(
        string sql,
        MySqlGraphNativeParameter[] parameters,
        bool cleanup = false
    )
    {
        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);

        return _executionObservation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Metadata(cleanup, sql, parameters));
    }

    /// <summary>Opts scratch dispatch into the same native observer without fabricating a mutation frame.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginNativeWorkspaceExecution(
        bool cleanup,
        string sql,
        MySqlGraphNativeParameter[] inputs,
        MySqlGraphNativeReadDependency actualInputs = default
    )
    {
        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);

        return _executionObservation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Workspace(
                cleanup,
                sql,
                inputs,
                actualInputs));
    }

    /// <summary>Observes one closed ordinary source envelope with its genuine prepared native inputs.</summary>
    internal MySqlGraphCommandExecutionObservation.Producer BeginNativeOrdinaryRead(
        string sql,
        int commandTimeout,
        MySqlGraphNativeParameter[] parameters,
        MySqlGraphDirectQuery? sourceOwner = null,
        MySqlGraphDirectQuery.PointRelation? pointOwner = null
    )
    {
        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);

        return _executionObservation.Begin(
            MySqlGraphCommandExecutionObservation.Envelope.Ordinary(
                sql,
                commandTimeout,
                parameters,
                sourceOwner,
                pointOwner));
    }

    /// <summary>Lends one actual EF scalar-query execution to the same optional scoped observer.</summary>
    internal MySqlGraphHostProofCommandDiagnostics.ExecutionLoan ObserveEfQueryExecution()
    {
        var logger = Context.GetService<IRelationalCommandDiagnosticsLogger>();

        return logger is MySqlGraphHostProofCommandDiagnostics preserving
            ? preserving.ObserveEfCommands(this)
            : new MySqlGraphHostProofCommandDiagnostics.ExecutionLoan(null, null, 0, BeginCommandExecution());
    }

    /// <summary>Lends one genuine current native dependency to the existing EF observer.</summary>
    internal MySqlGraphHostProofCommandDiagnostics.ExecutionLoan ObserveTypedEfQuery(
        MySqlGraphNativeReadDependency dependency
    )
    {
        ValidateOwnership();
        dependency.RequireCurrent();

        if (!ReferenceEquals(dependency.Frame.Lease, this)
            || Context.GetService<IRelationalCommandDiagnosticsLogger>()
                is not MySqlGraphHostProofCommandDiagnostics preserving)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The typed point relation has no exact current native EF diagnostics owner.");
        }

        _executionObservation ??= new MySqlGraphCommandExecutionObservation(this, MutationBoundary);
        var producer = _executionObservation.Begin(MySqlGraphCommandExecutionObservation.Envelope.Typed(dependency));

        try
        {
            return preserving.ObserveEfCommands(this, producer);
        }
        catch
        {
            producer.Dispose();

            throw;
        }
    }

    /// <summary>Gets only an already observed optional payload, without allocating a connection entry.</summary>
    internal static MySqlGraphHostProofAuthority? PeekAuthority(
        DbConnection connection
    ) => s_connectionLeases.TryGetValue(connection, out var lease)
        ? lease.Authority
        : null;

    /// <summary>
    /// Routes actual fault objects through the existing held connection entry before Host error callbacks.
    /// </summary>
    internal static void ObserveCommandFault(
        DbCommand command,
        Guid commandId,
        Exception? exception,
        object decorator,
        MySqlGraphCommandExecutionObservation? observation
    )
    {
        if (command.Connection is not { } connection
            || !s_connectionLeases.TryGetValue(connection, out var owner))
        {
            return;
        }

        if (observation is not null
            && ReferenceEquals(owner.ActiveSession?.ExecutionObservation, observation))
        {
            observation.ObserveFault(decorator, command, commandId, exception);
        }

        owner.Authority?.CommandFailed(command, commandId);
    }

    /// <summary>Publishes an observed native epoch on the same entry that owns physical-operation exclusion.</summary>
    internal static void ObserveAuthority(
        MySqlConnection connection,
        DbTransaction transaction,
        bool observedEfBirth
    )
    {
        if (connection.State is not ConnectionState.Open
            || !ReferenceEquals(transaction.Connection, connection))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.SessionChanged,
                "Native epoch observation requires its actual open connection and transaction.");
        }

        s_connectionLeases
            .GetValue(connection, static _ => new Lease())
            .PublishObservedAuthority(connection, transaction, observedEfBirth);
    }
}
