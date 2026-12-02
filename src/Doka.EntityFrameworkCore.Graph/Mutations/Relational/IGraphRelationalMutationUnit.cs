namespace Doka.EntityFrameworkCore.Graph;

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
