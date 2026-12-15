namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Consumes one frozen Host save plan through the selected native proof integration.</summary>
internal abstract class GraphHostSaveCoordinator
{
    /// <summary>Borrows an active provider-owned frame without creating another execution clock.</summary>
    internal virtual GraphExecutionScope? BorrowExecution(
        DbContext context
    ) => null;

    /// <summary>Owns the plan until the single Host save and its native postconditions have finished.</summary>
    internal abstract Task<int> ExecuteAsync(
        DbContext context,
        GraphExecutionScope execution,
        [InstantHandle(RequireAwait = true)] Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    );
}
