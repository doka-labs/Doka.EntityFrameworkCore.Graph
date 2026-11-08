namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes verified restoration without granting further native mutation authority.</summary>
internal enum GraphRelationalMutationReconciliation
{
    /// <summary>No protected state was touched and retained protection was verified.</summary>
    NoTouchedState,

    /// <summary>Actual retained before-images restore the complete failed prefix.</summary>
    ProtectedPrefixRestored,

    /// <summary>Complete restoration or protection could not be established.</summary>
    Unverified,

    /// <summary>Qualified command-origin and fresh native evidence prove whole-Host abort.</summary>
    NativeHostAborted,
}

/// <summary>Exposes fresh native evidence produced under the original still-owned scope.</summary>
internal interface IGraphRelationalMutationWitness
{
    /// <summary>Gets transaction activity sampled by the native cleanup probe, independently of address
    /// compatibility.</summary>
    bool Active { get; }

    /// <summary>Gets the binding-validation failure observed on the sampled transaction.</summary>
    Exception? AddressFailure { get; }
}

/// <summary>Owns native marker and session work; the shared runner owns ordering and failure publication.</summary>
internal interface IGraphRelationalMutationScope<TWitness> : IAsyncDisposable
    where TWitness : class, IGraphRelationalMutationWitness
{
    /// <summary>Completes native work and closes the owned reference while retaining cleanup gates.</summary>
    ValueTask CompleteAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Attempts native marker rollback, release and close using the cleanup token.</summary>
    ValueTask CompensateAsync(
        Exception primary,
        CancellationToken cleanupCancellationToken
    );

    /// <summary>Samples the original native transaction without reopening or borrowing forward budget.</summary>
    ValueTask<TWitness?> CaptureWitnessAsync(
        CancellationToken cleanupCancellationToken
    );
}

/// <summary>Creates a native scope bound to this exact binding, budget and boundary evidence owner.</summary>
internal interface IGraphRelationalMutationScopeFactory<TScope>
{
    /// <summary>Opens the provider's actual protected mutation scope without committing Host work.</summary>
    ValueTask<TScope> OpenAsync(
        GraphBinding binding,
        GraphExecutionScope execution,
        GraphRelationalMutationBoundary boundary,
        CancellationToken cancellationToken
    );
}

/// <summary>Owns inputs and protected before-images until the outer failure boundary has finished.</summary>
internal interface IGraphRelationalMutationUnit<in TScope, in TWitness, TResult> : IAsyncDisposable
    where TScope : class, IGraphRelationalMutationScope<TWitness>
    where TWitness : class, IGraphRelationalMutationWitness
{
    /// <summary>Gets the graph definition binding; preparation need not have resolved a native scope.</summary>
    GraphBinding Binding { get; }

    /// <summary>Gets the execution clock and accounting shared with preparation.</summary>
    GraphExecutionScope Execution { get; }

    /// <summary>Executes real effects and constructs the result before marker release.</summary>
    ValueTask<TResult> ExecuteAsync(
        TScope scope,
        CancellationToken cancellationToken
    );

    /// <summary>Revokes forward loans and closes readers; failure cleanup may repeat safely.</summary>
    ValueTask QuiesceAsync(
        Exception? primary
    );

    /// <summary>Reconciles actual protected before-images using a fresh same-scope witness.</summary>
    ValueTask<GraphRelationalMutationReconciliation> ReconcileRollbackAsync(
        TScope scope,
        TWitness witness,
        CancellationToken cleanupCancellationToken
    );

    /// <summary>Seals provisional progress after actual native completion.</summary>
    void Complete(
        TScope scope
    );
}
