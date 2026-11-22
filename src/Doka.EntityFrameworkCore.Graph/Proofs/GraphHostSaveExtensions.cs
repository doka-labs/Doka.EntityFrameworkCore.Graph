namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Coordinates an explicitly requested Host save with its selected graph proof owners.</summary>
[PublicAPI]
public static class GraphHostSaveExtensions
{
    /// <summary>Provides explicit save coordination on the borrowed Host context.</summary>
    /// <param name="context">The Host context whose actual tracked entries will be saved.</param>
    extension(
        DbContext context
    )
    {
        /// <summary>Executes one Host save after preparing and protecting its relevant graph effects.</summary>
        /// <param name="saveChanges">The Host's single save invocation, normally its base implementation.</param>
        /// <param name="cancellationToken">Cancels forward preparation and the explicit Host save.</param>
        /// <returns>The unchanged result of the Host save.</returns>
        /// <remarks>
        /// Relevant proof writes require an already bound compatible Host transaction. The Host owns
        /// stamp generation, acceptance and the outer commit. This method neither retries nor repairs tracking.
        /// An empty or unrelated save retains its ordinary Host execution and transaction behavior.
        /// </remarks>
        public Task<int> SaveGraphHostChangesAsync(
            Func<CancellationToken, Task<int>> saveChanges,
            CancellationToken cancellationToken
        )
        {
            ArgumentNullException.ThrowIfNull(context);
            ArgumentNullException.ThrowIfNull(saveChanges);
            var options = context
                .GetService<IDbContextOptions>()
                .FindExtension<GraphOptionsExtension>();

            if (options is null)
            {
                // WHY: Ordinary saves retain the exact Host Task and token, without an async wrapper.
                return saveChanges(cancellationToken);
            }

            var coordinator = ((IInfrastructure<IServiceProvider>)context).Instance
                .GetService<GraphHostSaveCoordinator>();

            var borrowed = coordinator?.BorrowExecution(context);
            var execution = borrowed
                ?? new GraphExecutionScope(
                    GraphQueryOptions.Resolve(null, options.QueryDefaults, options.QueryLimits),
                    cancellationToken);

            if (GraphModelMapping.GetHostSaveIndex(context.Model)
                    .IsEmpty
                && borrowed is null)
            {
                return saveChanges(cancellationToken);
            }

            if (coordinator is null)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.MissingExecutor,
                    "The selected graph proof save requires its actual native Host-save coordinator.");
            }

            return GraphOperationDiagnostics.RunAsync(
                GraphTelemetryOperation.HostSave,
                context.Database.ProviderName,
                (Coordinator: coordinator, Context: context, Execution: execution, Save: saveChanges),
                static (state, operationCancellationToken) =>
                    state.Coordinator.ExecuteAsync(
                        state.Context,
                        state.Execution,
                        state.Save,
                        operationCancellationToken),
                null,
                cancellationToken);
        }
    }
}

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
        Func<CancellationToken, Task<int>> saveChanges,
        CancellationToken cancellationToken
    );
}
