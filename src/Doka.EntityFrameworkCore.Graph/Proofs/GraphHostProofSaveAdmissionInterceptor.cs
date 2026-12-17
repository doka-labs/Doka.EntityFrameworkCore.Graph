namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Checks final actual selected topology independently of replaced batching service descriptors.</summary>
internal sealed class GraphHostProofSaveAdmissionInterceptor : SaveChangesInterceptor
{
    internal static readonly GraphHostProofSaveAdmissionInterceptor Instance = new();

    private GraphHostProofSaveAdmissionInterceptor() { }

    /// <inheritdoc />
    public override InterceptionResult<int> SavingChanges(
        DbContextEventData eventData,
        InterceptionResult<int> result
    )
    {
        Check(eventData.Context);

        return result;
    }

    /// <inheritdoc />
    public override ValueTask<InterceptionResult<int>> SavingChangesAsync(
        DbContextEventData eventData,
        InterceptionResult<int> result,
        CancellationToken cancellationToken = default
    )
    {
        Check(eventData.Context);

        return ValueTask.FromResult(result);
    }

    // WHY: Graph's batch wrappers are the only place that calls an application's save command check. A replaced
    // batch service would skip that check without notice, so it is rejected also on a model without a graph.
    private static void Check(
        DbContext? context
    )
    {
        if (context is not null
            && (!GraphModelMapping.GetHostProofIndex(context.Model)
                    .IsEmpty
                || context.GetService<GraphHostProofScopeState>()
                    .SaveCommands is not null))
        {
            GraphHostProofServiceRegistration.ValidateFinalTopology(context);
        }
    }
}
