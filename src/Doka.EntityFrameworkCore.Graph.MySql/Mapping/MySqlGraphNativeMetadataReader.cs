namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
