namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares typed existing-data replacement and selected-field update contracts.</summary>
/// <typeparam name="TData">The declared mapped data shape.</typeparam>
[PublicAPI]
public abstract class GraphDataMutation<TData>
{
    /// <summary>Inspects the complete mapped existing-data operation without evaluating input.</summary>
    /// <param name="operation">The selected data terminal.</param>
    /// <returns>The common and native qualification.</returns>
    public abstract GraphSupport InspectSupport(
        GraphDataMutationOperation operation
    );

    /// <summary>Replaces supplied mapped values under one actual atomic mutation boundary.</summary>
    /// <param name="values">The explicitly supplied typed data.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged outcome.</returns>
    public abstract Task<GraphChangeReceipt> ReplaceAsync(
        TData values,
        CancellationToken cancellationToken
    );

    /// <summary>Updates only explicitly selected mapped fields.</summary>
    /// <param name="changes">The immutable typed assignment callback, evaluated once per attempt.</param>
    /// <param name="cancellationToken">The original Host cancellation signal.</param>
    /// <returns>The actual changed or unchanged outcome.</returns>
    public abstract Task<GraphChangeReceipt> UpdateAsync(
        Func<GraphDataChanges<TData>, GraphDataChanges<TData>> changes,
        CancellationToken cancellationToken
    );
}
