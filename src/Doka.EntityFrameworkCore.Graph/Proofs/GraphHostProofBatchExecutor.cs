namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Captures declared outputs after the real inner execution, before relational reset and acceptance.</summary>
internal sealed class GraphHostProofBatchExecutor : IBatchExecutor
{
    public GraphHostProofBatchExecutor(
        GraphHostProofScopeState state
    )
    {
        State = state;
    }

    /// <summary>Gets the lazily resolved original from the same actual EF scope.</summary>
    internal IBatchExecutor Inner => field ??=
        GraphHostProofServiceRegistration.Original<IBatchExecutor>(State.Services);

    /// <summary>Gets the actual shared rental state for final topology verification.</summary>
    internal GraphHostProofScopeState State { get; }

    /// <inheritdoc />
    public int Execute(
        IEnumerable<ModificationCommandBatch> commandBatches,
        IRelationalConnection connection
    )
    {
        if (State.Index.IsEmpty)
        {
            return Inner.Execute(commandBatches, connection);
        }

        var attempt = State.CurrentAttempt;

        if (attempt is null)
        {
            RequireOrdinary(commandBatches);

            return Inner.Execute(commandBatches, connection);
        }

        try
        {
            attempt.BeforeExecute(connection);
            var result = Inner.Execute(commandBatches, connection);
            attempt.CaptureOutputs();
            Finish(attempt);

            return result;
        }
        catch (Exception primary)
        {
            attempt.RecordPrimary(primary);
            Finish(attempt);
            attempt.RethrowPrimary();

            throw;
        }
    }

    /// <inheritdoc />
    public Task<int> ExecuteAsync(
        IEnumerable<ModificationCommandBatch> commandBatches,
        IRelationalConnection connection,
        CancellationToken cancellationToken
    )
    {
        if (State.Index.IsEmpty)
        {
            return Inner.ExecuteAsync(commandBatches, connection, cancellationToken);
        }

        var attempt = State.CurrentAttempt;

        if (attempt is null)
        {
            RequireOrdinary(commandBatches);

            return Inner.ExecuteAsync(commandBatches, connection, cancellationToken);
        }

        return ExecuteSelectedAsync(attempt, commandBatches, connection, cancellationToken);
    }

    private void RequireOrdinary(
        [NoEnumeration] IEnumerable<ModificationCommandBatch> batches
    )
    {
        // WHY: Admission checks only the carrier's identity and ownership; the inner executor is its sole consumer.
        if (!GraphHostProofCommandBatchPreparer.TryBindOrdinary(batches, State))
        {
            throw GraphHostProofScopeState.MissingAttempt();
        }
    }

    private async Task<int> ExecuteSelectedAsync(
        GraphHostProofSaveAttempt attempt,
        IEnumerable<ModificationCommandBatch> batches,
        IRelationalConnection connection,
        CancellationToken cancellationToken
    )
    {
        try
        {
            attempt.Execution.Checkpoint(cancellationToken);
            attempt.BeforeExecute(connection);
            var result = await Inner
                .ExecuteAsync(batches, connection, cancellationToken)
                .ConfigureAwait(false);

            attempt.Execution.Checkpoint(cancellationToken);
            attempt.CaptureOutputs();
            Finish(attempt);

            return result;
        }
        catch (Exception primary)
        {
            attempt.RecordPrimary(primary);
            Finish(attempt);
            attempt.RethrowPrimary();

            throw;
        }
    }

    private static void Finish(
        GraphHostProofSaveAttempt attempt
    )
    {
        try
        {
            attempt.EndExecution();
        }
        catch (Exception cleanup)
        {
            if (attempt.PrimaryFailure is not null)
            {
                attempt.RecordCleanup(cleanup);

                return;
            }

            attempt.RecordPrimary(cleanup);

            throw;
        }
    }
}
