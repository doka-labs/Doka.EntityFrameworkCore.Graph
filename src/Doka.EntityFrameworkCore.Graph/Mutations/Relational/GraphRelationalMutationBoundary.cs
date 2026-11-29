namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains ordered completion evidence without declaring the Host transaction usable.</summary>
internal abstract class GraphRelationalMutationBoundary
{
    private List<Exception>? _cleanup;

    [UsedImplicitly]
    private List<Action>? _processRollbacks;

    /// <summary>Gets the unchanged originating failure.</summary>
    internal Exception? PrimaryFailure { get; private set; }

    /// <summary>Gets independent cleanup failures in attempt order.</summary>

    // WHY: With '??' the empty collection would take the List<Exception> type and allocate per call;
    // the pattern keeps the shared empty array.
    // ReSharper disable once ReplaceConditionalExpressionWithNullCoalescing
    internal IReadOnlyList<Exception> CleanupFailures => _cleanup is { } failures
        ? failures
        : Array.Empty<Exception>();

    /// <summary>Gets or sets whether the actual native transaction was active at entry.</summary>
    internal bool? EntryTransactionActive { get; set; }

    /// <summary>Gets or sets the actual wrapper's local-marker capability.</summary>
    internal bool? SupportsSavepoints { get; set; }

    /// <summary>Gets whether the native producer established this scope's protected rollback marker.</summary>
    internal abstract bool HasQualifiedRollbackMarker { get; }

    /// <summary>Gets whether creation was attempted before callbacks or native marker work.</summary>
    internal abstract bool MarkerCreationAttempted { get; }

    /// <summary>Gets or sets whether creation of the actual marker completed.</summary>
    internal bool MarkerCreated { get; set; }

    /// <summary>Gets or sets whether rollback to the actual marker completed.</summary>
    internal bool MarkerRolledBack { get; set; }

    /// <summary>Gets or sets whether release of the actual marker completed.</summary>
    internal bool MarkerReleased { get; set; }

    /// <summary>Gets or sets whether successful completion validated the native transaction and close.</summary>
    internal bool CompletionValidated { get; set; }

    /// <summary>Gets or sets whether the owned open reference was closed successfully.</summary>
    internal bool CloseCompleted { get; set; }

    /// <summary>Gets or sets whether final disposal released the original session and context gates.</summary>
    internal bool GatesReleased { get; set; }

    /// <summary>Gets whether a native producer may have dispatched an effect before failure.</summary>
    internal abstract bool EffectsMayHaveDispatched { get; }

    /// <summary>Retains context-local before images until every completion and cleanup check has succeeded.</summary>
    internal void RegisterProcessPublication(
        Action rollback
    )
    {
        ArgumentNullException.ThrowIfNull(rollback);
        (_processRollbacks ??= []).Add(rollback);
    }

    /// <summary>
    /// Releases local before images after a successful operation without committing the Host transaction.
    /// </summary>
    internal void CompleteProcessPublications() => _processRollbacks?.Clear();

    /// <summary>Restores provisional process generations after any failed completion or cleanup step.</summary>
    internal void RollbackProcessPublications()
    {
        if (_processRollbacks is not { } rollbacks)
        {
            return;
        }

        // WHY: Several child operations may replace the same slot; unwinding in reverse restores the initial owner.
        for (var index = rollbacks.Count - 1; index >= 0; index--)
        {
            rollbacks[index]();
        }

        rollbacks.Clear();
    }

    /// <summary>Records possible private-table dispatch using the actual provider's existing effect evidence.</summary>
    internal virtual void BeforePrivateEffect() => throw new InvalidOperationException(
        "This mutation boundary does not own a qualified private-table effect producer.");

    /// <summary>Retains primary identity once; cleanup cannot replace the original exception.</summary>
    internal void RecordPrimary(
        Exception primary
    )
    {
        ArgumentNullException.ThrowIfNull(primary);

        if (PrimaryFailure is { } previous
            && !ReferenceEquals(previous, primary))
        {
            throw new InvalidOperationException("A mutation boundary already has another primary failure.");
        }

        PrimaryFailure = primary;
    }

    /// <summary>Retains independent cleanup without flattening aggregates or copying exceptions.</summary>
    internal void RecordCleanup(
        Exception cleanup
    )
    {
        if (cleanup is GraphBudgetExceededException budget)
        {
            budget.MarkCleanupOrigin();
        }

        (_cleanup ??= []).Add(cleanup);
    }
}
