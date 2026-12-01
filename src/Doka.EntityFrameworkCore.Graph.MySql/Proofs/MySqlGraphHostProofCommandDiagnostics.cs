namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Observes native command faults before the unchanged original logger and Host callbacks.</summary>
internal sealed partial class MySqlGraphHostProofCommandDiagnostics
    : MySqlGraphCommandDiagnosticsForwarder, IGraphHostProofCommandDiagnostics
{
    private readonly IServiceProvider _services;

    private MySqlGraphCommandExecutionObservation? _executionObservation;

    // WHY: This is an identity token whose owner type differs per caller; it is only compared by reference.
    private object? _observationGate;
    private long _observationVersion;

    public MySqlGraphHostProofCommandDiagnostics(
        IServiceProvider services
    )
    {
        _services = services;
    }

    /// <inheritdoc />
    protected override IRelationalCommandDiagnosticsLogger Inner => Original;

    /// <inheritdoc />
    protected override MySqlGraphCommandExecutionObservation? ExecutionObservation => Volatile.Read(
        ref _executionObservation);

    /// <inheritdoc />
    public IRelationalCommandDiagnosticsLogger Original => field ??=
        GraphHostProofServiceRegistration.Original<IRelationalCommandDiagnosticsLogger>(_services);

    /// <inheritdoc />
    public GraphHostProofScopeState State => _services.GetRequiredService<GraphHostProofScopeState>();

    /// <summary>Lends the actual held producer to EF without allocating a second native authority.</summary>
    internal ExecutionLoan ObserveEfCommands(
        MySqlGraphSessionLease lease
    ) => ObserveEfCommands(lease, lease.BeginCommandExecution());

    /// <summary>Aliases the same actual producer for a closed typed point projection.</summary>
    internal ExecutionLoan ObserveEfCommands(
        MySqlGraphSessionLease lease,
        MySqlGraphCommandExecutionObservation.Producer producer
    )
    {
        var observation = lease.ExecutionObservation;

        if (observation is null)
        {
            return new ExecutionLoan(null, null, 0, producer);
        }

        var gate = LazyInitializer.EnsureInitialized(ref _observationGate);

        lock (gate)
        {
            if (_executionObservation is { } existing)
            {
                // WHY: Shared scoped loggers can serve independent contexts. Ambiguous overlap
                // keeps their Host behavior but cannot replace another actual producer's alias.
                existing.Invalidate();
                observation.Invalidate();

                return new ExecutionLoan(null, null, 0, producer);
            }

            _observationVersion++;
            Volatile.Write(ref _executionObservation, observation);

            return new ExecutionLoan(this, observation, _observationVersion, producer);
        }
    }

    /// <inheritdoc />
    protected override void BeforeFault(
        DbCommand command,
        Guid commandId,
        Exception? exception
    )
    {
        // WHY: Fault callbacks run even when creation/execution events are suppressed. The actual
        // command connection also covers model-less commands and deliberately shared logger routes.
        MySqlGraphSessionLease.ObserveCommandFault(command, commandId, exception, this, ExecutionObservation);
    }

    private void EndObservation(
        MySqlGraphCommandExecutionObservation observation,
        long version
    )
    {
        var gate = _observationGate
            ?? throw new InvalidOperationException("The actual EF observation gate is unavailable.");

        lock (gate)
        {
            if (_observationVersion == version
                && ReferenceEquals(_executionObservation, observation))
            {
                Volatile.Write(ref _executionObservation, null);
            }
        }
    }

    // WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls):
    // a synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
    // allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
    /// <summary>Clears only its actual observer alias before ending the same producer lifetime.</summary>
    internal readonly struct ExecutionLoan : IDisposable
    {
        private readonly MySqlGraphHostProofCommandDiagnostics? _owner;
        private readonly MySqlGraphCommandExecutionObservation? _observation;
        private readonly long _version;
        private readonly MySqlGraphCommandExecutionObservation.Producer _producer;

        internal ExecutionLoan(
            MySqlGraphHostProofCommandDiagnostics? owner,
            MySqlGraphCommandExecutionObservation? observation,
            long version,
            MySqlGraphCommandExecutionObservation.Producer producer
        )
        {
            _owner = owner;
            _observation = observation;
            _version = version;
            _producer = producer;
        }

        /// <summary>Finishes the same producer before clearing its scoped logger alias.</summary>
        internal ValueTask<Exception?> FinishTypedAsync(
            Exception? primary,
            Exception? efCleanup
        ) => _producer.FinishTypedAsync(primary, efCleanup);

        internal void RecordTypedIteration(
            Exception primary
        ) => _producer.RecordTypedIteration(primary);

        internal void BeginTypedCleanup() => _producer.BeginTypedCleanup();

        /// <inheritdoc />
        public void Dispose()
        {
            if (_owner is not null
                && _observation is not null)
            {
                _owner.EndObservation(_observation, _version);
            }

            _producer.Dispose();
        }
    }
}
