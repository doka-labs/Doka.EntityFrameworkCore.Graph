namespace Doka.EntityFrameworkCore.Graph.MySql;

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
