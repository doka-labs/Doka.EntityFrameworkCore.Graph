namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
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
