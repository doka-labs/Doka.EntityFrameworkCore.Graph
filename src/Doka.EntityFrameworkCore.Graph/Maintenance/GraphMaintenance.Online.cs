using System.Transactions;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reports current online recovery needs without exporting a resumable job or changing state.</summary>
public sealed class GraphOnlineRebuildStatus
{
    internal GraphOnlineRebuildStatus(
        GraphRebuildActivationState activation,
        GraphRecoveryRequirement recovery,
        GraphRebuildPhaseKind? requiredPhase
    )
    {
        Activation = activation;
        Recovery = recovery;
        RequiredPhase = requiredPhase;
    }

    /// <summary>Gets the qualified committed replacement activation state.</summary>
    public GraphRebuildActivationState Activation { get; }

    /// <summary>Gets the independently observed need for remaining recovery.</summary>
    public GraphRecoveryRequirement Recovery { get; }

    /// <summary>Gets the explicit recovery phase, or null when no safe phase was established.</summary>
    public GraphRebuildPhaseKind? RequiredPhase { get; }
}

public sealed partial class GraphMaintenance<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Rebuilds through bounded, explicitly committed Host capture and publication phases.</summary>
    /// <param name="runHostPhase">The Host runner awaiting phases and explicitly completing transactions.</param>
    /// <param name="cancellationToken">Cancels forward work without defeating required recovery.</param>
    /// <returns>A receipt only after committed activation and cleanup have been observed.</returns>
    /// <remarks>
    /// The invoking binding must be outside a Host transaction so commit verification uses current
    /// observations. Phase bindings may reuse that context after completing each transaction. There
    /// is no implicit commit, retry, SaveChanges, scheduler or write-paused fallback.
    /// </remarks>
    public Task<GraphRebuildReceipt<TGraphKey>> RebuildOnlineAsync(
        GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey> runHostPhase,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runHostPhase);
        var executor = PrepareOnline(cancellationToken);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.MaintenanceOnline,
            Binding.Descriptor.ProviderName,
            (Owner: this, Executor: executor, Runner: runHostPhase),
            static (state, operationCancellationToken) =>
                state.Owner.RebuildOnlineCoreAsync(
                    state.Executor,
                    state.Runner,
                    operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Reads committed online maintenance needs without activating, cleaning or repairing state.</summary>
    /// <param name="cancellationToken">The token controlling the current observation.</param>
    /// <returns>Current activation and recovery facts without a durable public job handle.</returns>
    public Task<GraphOnlineRebuildStatus> InspectOnlineRebuildAsync(
        CancellationToken cancellationToken
    ) => GraphOperationDiagnostics.RunAsync(
        GraphTelemetryOperation.MaintenanceOnlineInspect,
        Binding.Descriptor.ProviderName,
        this,
        static (state, operationCancellationToken) =>
            state.InspectOnlineCoreAsync(operationCancellationToken),
        null,
        cancellationToken);

    private async Task<GraphOnlineRebuildStatus> InspectOnlineCoreAsync(
        CancellationToken cancellationToken
    )
    {
        var executor = PrepareOnline(cancellationToken);
        var observed = await executor
            .ObserveOnlineRebuildAsync(Binding, null, cancellationToken)
            .ConfigureAwait(false);

        return Status(observed);
    }

    /// <summary>Explicitly recovers an interrupted capture or finishes cleanup after committed activation.</summary>
    /// <param name="runHostPhase">The Host runner that awaits and commits the selected recovery phase.</param>
    /// <param name="cancellationToken">The token appropriate to this explicit recovery request.</param>
    /// <returns>The freshly observed recovery status after the Host has completed its phase.</returns>
    /// <remarks>Recovery adopts only the current durable ownership tuple; it never replays activation.</remarks>
    public Task<GraphOnlineRebuildStatus> RecoverOnlineRebuildAsync(
        GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey> runHostPhase,
        CancellationToken cancellationToken
    )
    {
        ArgumentNullException.ThrowIfNull(runHostPhase);

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.MaintenanceOnlineRecover,
            Binding.Descriptor.ProviderName,
            (Owner: this, Runner: runHostPhase),
            static (state, operationCancellationToken) =>
                state.Owner.RecoverOnlineCoreAsync(state.Runner, operationCancellationToken),
            null,
            cancellationToken);
    }

    private async Task<GraphOnlineRebuildStatus> RecoverOnlineCoreAsync(
        GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey> runHostPhase,
        CancellationToken cancellationToken
    )
    {
        var executor = PrepareOnline(cancellationToken);
        var observed = await executor
            .ObserveOnlineRebuildAsync(Binding, null, cancellationToken)
            .ConfigureAwait(false);

        var status = Status(observed);

        if (status.Recovery is GraphRecoveryRequirement.NotRequired)
        {
            return status;
        }

        if (status.RequiredPhase is not { } phase
            || observed.Token is not { Length: 32 } ownership)
        {
            throw new InvalidOperationException("No qualified current online recovery transition was established.");
        }

        var operation = new GraphOnlineRebuildOperation(ownership)
        {
            Generation = observed.Generation,
            PreviousGeneration = observed.PreviousGeneration,
            Execution = new GraphExecutionScope(Binding.Options, cancellationToken),
        };

        try
        {
            do
            {
                observed = await RunOnlinePhaseAsync(executor, runHostPhase, operation, phase, cancellationToken)
                    .ConfigureAwait(false);
            } while (phase is GraphRebuildPhaseKind.Cleanup
                && observed.Stage is GraphOnlineRebuildStage.Cleaning);

            observed = await executor
                .ObserveOnlineRebuildAsync(Binding, operation, cancellationToken)
                .ConfigureAwait(false);

            return Status(observed);
        }
        catch (Exception primary)
        {
            await CompleteOnlineFailureAsync(executor, runHostPhase, operation, phase, primary, false)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    private IGraphOnlineRebuildExecutor PrepareOnline(
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();
        Binding.HostBinding.ValidateReferenceAddress();

        if (Binding.Context.Database.CurrentTransaction is not null
            || Transaction.Current is not null)
        {
            throw new InvalidOperationException("Invoke online maintenance outside a Host transaction.");
        }

        var executor = Binding.ResolveExecutor() as IGraphOnlineRebuildExecutor
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The selected native executor does not provide the online rebuilding protocol.");

        GraphQueryQualification.EnsureExecutable(
            executor.InspectOnlineRebuildSupport<TGraphKey, TNodeKey, TEdgeKey>(Binding));

        return executor;
    }

    private async Task<GraphRebuildReceipt<TGraphKey>> RebuildOnlineCoreAsync(
        IGraphOnlineRebuildExecutor executor,
        GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey> runner,
        CancellationToken cancellationToken
    )
    {
        var operation = new GraphOnlineRebuildOperation
        {
            Execution = new GraphExecutionScope(Binding.Options, cancellationToken),
        };

        GraphRebuildPhaseKind? failedPhase = null;

        try
        {
            failedPhase = GraphRebuildPhaseKind.PrepareCapture;
            var state = await RunOnlinePhaseAsync(executor, runner, operation, failedPhase.Value, cancellationToken)
                .ConfigureAwait(false);

            operation.Generation = state.Generation;
            operation.PreviousGeneration = state.PreviousGeneration;
            failedPhase = GraphRebuildPhaseKind.Build;

            do
            {
                state = await RunOnlinePhaseAsync(executor, runner, operation, failedPhase.Value, cancellationToken)
                    .ConfigureAwait(false);
            } while (state.Stage is GraphOnlineRebuildStage.Capturing);

            failedPhase = GraphRebuildPhaseKind.Activate;
            _ = await RunOnlinePhaseAsync(executor, runner, operation, failedPhase.Value, cancellationToken)
                .ConfigureAwait(false);

            failedPhase = GraphRebuildPhaseKind.Cleanup;

            do
            {
                state = await RunOnlinePhaseAsync(executor, runner, operation, failedPhase.Value, cancellationToken)
                    .ConfigureAwait(false);
            } while (state.Stage is GraphOnlineRebuildStage.Cleaning);

            return new GraphRebuildReceipt<TGraphKey>(
                Binding.Graph,
                GraphRebuildMode.Online,
                [new GraphDerivedStructure(Binding.Descriptor.Identity)]);
        }
        catch (Exception primary)
        {
            await CompleteOnlineFailureAsync(executor, runner, operation, failedPhase, primary, true)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(primary);

            throw;
        }
    }

    private async Task CompleteOnlineFailureAsync(
        IGraphOnlineRebuildExecutor executor,
        GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey> runner,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind? failedPhase,
        Exception primary,
        bool recoverCapture
    )
    {
        var failures = operation.PhaseFailures ??= [];
        GraphOnlineRebuildObservation observed;
        var phaseBoundary = ReferenceEquals(primary, operation.NativeFailure)
            ? operation.NativeFailureInfo
            : null;

        var attemptedRecovery = false;

        try
        {
            if (operation.HasUnfinishedPhaseTransaction)
            {
                // WHY: A foreign phase context can still hold the header barrier. Starting fresh
                // recovery against that Host-owned transaction can block on our own unfinished phase.
                GraphFailures.AttachOnlineBoundary(
                    primary,
                    new GraphOnlineRebuildFailure(
                        failedPhase,
                        GraphRebuildActivationState.Unknown,
                        GraphRecoveryRequirement.Required),
                    failures,
                    phaseBoundary);

                GraphOperationDiagnostics.RecordCompletedBoundary(primary);

                return;
            }

            observed = await executor
                .ObserveOnlineRebuildAsync(Binding, operation, CancellationToken.None)
                .ConfigureAwait(false);

            if (recoverCapture
                && observed is
                {
                    MatchesOperation: true,
                    Activation: GraphRebuildActivationState.NoReplacementActive,
                    Recovery: GraphRecoveryRequirement.Required,
                })
            {
                // WHY: Recovery has its own token. An expired forward token cannot suppress
                // aborting a proved committed capture, and unknown activation is never deleted.
                attemptedRecovery = true;
                _ = await RunOnlinePhaseAsync(
                        executor,
                        runner,
                        operation,
                        GraphRebuildPhaseKind.Abort,
                        CancellationToken.None)
                    .ConfigureAwait(false);

                observed = await executor
                    .ObserveOnlineRebuildAsync(Binding, operation, CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception recoveryFailure)
        {
            failures.Add(recoveryFailure);
            observed = default;

            if (attemptedRecovery)
            {
                try
                {
                    if (!operation.HasUnfinishedPhaseTransaction)
                    {
                        // WHY: Abort may have committed before the Host lost its acknowledgement.
                        // The pre-Abort observation is no longer evidence of the final recovery state.
                        observed = await executor
                            .ObserveOnlineRebuildAsync(
                                Binding,
                                operation,
                                CancellationToken.None)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception observationFailure)
                {
                    failures.Add(observationFailure);
                }
            }
        }

        GraphFailures.AttachOnlineBoundary(
            primary,
            new GraphOnlineRebuildFailure(
                failedPhase,
                observed.Activation,
                observed.Recovery),
            failures,
            phaseBoundary);

        GraphOperationDiagnostics.RecordCompletedBoundary(primary);
    }

    private async Task<GraphOnlineRebuildObservation> RunOnlinePhaseAsync(
        IGraphOnlineRebuildExecutor executor,
        GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey> runner,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind kind,
        CancellationToken cancellationToken
    )
    {
        cancellationToken.ThrowIfCancellationRequested();

        if (kind is not GraphRebuildPhaseKind.Abort)
        {
            operation.Execution?.Checkpoint(cancellationToken);
        }

        var phase = new GraphRebuildPhase<TGraphKey, TNodeKey, TEdgeKey>(Binding, operation, kind);

        try
        {
            await runner(phase, cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            try
            {
                await phase
                    .QuiesceAsync()
                    .ConfigureAwait(false);
            }
            catch (Exception pendingFailure)
            {
                if (!ReferenceEquals(primary, pendingFailure))
                {
                    (operation.PhaseFailures ??= []).Add(pendingFailure);
                }
            }

            GraphReadCleanup.Throw(primary);

            throw;
        }

        await phase
            .RequireCompletedAsync()
            .ConfigureAwait(false);

        phase.RequireTransactionCompleted();

        // WHY: A successful ExecuteAsync and callback return are not native commit evidence. Only
        // a new current observation outside that Host transaction may authorize dependent work.
        if (Binding.Context.Database.CurrentTransaction is not null
            || Transaction.Current is not null)
        {
            throw new InvalidOperationException("The Host phase transaction is still active after runner completion.");
        }

        var observed = await executor
            .ObserveOnlineRebuildAsync(Binding, operation, cancellationToken)
            .ConfigureAwait(false);

        if (kind is not GraphRebuildPhaseKind.Abort)
        {
            operation.Execution?.Checkpoint(cancellationToken);
        }

        if (!observed.MatchesOperation
            || !observed.IsCoherent
            || !phase.Result.IsCoherent
            || observed.Generation != phase.Result.Generation
            || observed.PreviousGeneration != phase.Result.PreviousGeneration
            || observed.Stage != phase.Result.Stage
            || observed.ActiveGeneration != phase.Result.ActiveGeneration
            || observed.TargetGeneration != phase.Result.TargetGeneration
            || observed.Revision != phase.Result.Revision)
        {
            throw new InvalidOperationException("The Host did not prove the phase's complete committed transition.");
        }

        return observed;
    }

    private static GraphOnlineRebuildStatus Status(
        GraphOnlineRebuildObservation observed
    )
    {
        var required = observed.Recovery is not GraphRecoveryRequirement.Required
            ? null
            : observed.Activation switch
            {
                GraphRebuildActivationState.NoReplacementActive => (GraphRebuildPhaseKind?)GraphRebuildPhaseKind.Abort,
                GraphRebuildActivationState.ReplacementActive => GraphRebuildPhaseKind.Cleanup,
                _ => null,
            };

        return new GraphOnlineRebuildStatus(observed.Activation, observed.Recovery, required);
    }
}
