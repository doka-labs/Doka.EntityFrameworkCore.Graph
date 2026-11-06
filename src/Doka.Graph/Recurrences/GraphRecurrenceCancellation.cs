namespace Doka.Graph;

/// <summary>Joins operation and demand cancellation only when they have independent owners.</summary>
internal static class GraphRecurrenceCancellation
{
    /// <summary>Returns an owned linked source, or borrows the existing operation or demand token.</summary>
    internal static CancellationTokenSource? Link(
        GraphExecutionScope execution,
        ref CancellationToken cancellationToken
    )
    {
        var operation = execution.CancellationToken;

        if (!cancellationToken.CanBeCanceled)
        {
            cancellationToken = operation;

            return null;
        }

        if (!operation.CanBeCanceled
            || operation == cancellationToken)
        {
            return null;
        }

        var linked = CancellationTokenSource.CreateLinkedTokenSource(operation, cancellationToken);
        cancellationToken = linked.Token;

        return linked;
    }
}
