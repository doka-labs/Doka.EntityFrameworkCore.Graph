namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask members of this interface keep ValueTask. Implementations return without a database round trip
// when a step has nothing to do or its state is already captured. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B.
// WHY: Implementations release owned asynchronous resources, such as readers, sessions, inner cursors or cleanup
// commands, and keep original and cleanup failures in order; a synchronous Dispose on this contract would have to block
// on that work, so the interface offers only DisposeAsync.
/// <summary>Owns one concrete operation's inputs, protection and provisional state under the shared runner.</summary>
internal interface IMySqlGraphMutationUnit<T> : IAsyncDisposable
{
    /// <summary>Gets the graph definition binding; preparation failures need not have resolved it.</summary>
    GraphBinding Binding { get; }

    /// <summary>Gets the execution clock and accounting shared with preparation.</summary>
    GraphExecutionScope Execution { get; }

    /// <summary>Executes real protected effects and constructs the result before marker release.</summary>
    ValueTask<T> ExecuteAsync(
        MySqlGraphMutationScope scope,
        CancellationToken cancellationToken
    );

    /// <summary>Revokes forward lending and closes readers; repeated failure cleanup must be safe.</summary>
    ValueTask QuiesceAsync(
        Exception? primary
    );

    /// <summary>
    /// Consumes actual protected before-images and the fresh witness without granting forward authority.
    /// </summary>
    ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
        MySqlGraphMutationScope scope,
        MySqlGraphMutationBoundary boundary,
        MySqlGraphMutationWitness witness,
        CancellationToken cleanupCancellationToken
    );

    /// <summary>Seals provisional progress only after the actual scope has completed.</summary>
    void Complete(
        MySqlGraphMutationScope scope
    );
}
