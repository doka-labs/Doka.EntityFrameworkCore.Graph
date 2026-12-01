namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reconciles physical principal keys, scoped relationships and explicitly owned proof storage.</summary>
internal static partial class GraphConstraintReconciler
{
    [UsedImplicitly]
    private static readonly ConditionalWeakTable<IConventionModel, List<OwnedKindCheck>> s_kindChecks = new();

    internal static void Release(
        IModel model
    )
    {
        if (model is IConventionModel source)
        {
            s_kindChecks.Remove(source);
        }
    }

    internal static void Reconcile(
        GraphSchemaPlan plan
    )
    {
        var model = plan.Definition.Sources.Count == 0
            ? null
            : plan.Definition.Sources[0].EntityType.Model;

        if (model is null)
        {
            return;
        }

        var ownership = GraphIndexOwnership.For(model);
        ownership.Keys.RemoveAll(owned => !owned.IsUnchanged);
        ownership.ForeignKeys.RemoveAll(owned => !owned.IsUnchanged);
        var retainedKeys = new HashSet<IConventionKey>();
        var retainedForeignKeys = new HashSet<IConventionForeignKey>();

        ReconcilePrincipalKeys(plan, retainedKeys);
        ReconcileForeignKeys(plan, ownership, retainedKeys, retainedForeignKeys);

        // WHY: Keep ordered index access to reconcile native keys and foreign keys in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var proofIndex = 0; proofIndex < plan.PrivateProofs.Count; proofIndex++)
        {
            var proof = plan.PrivateProofs[proofIndex];

            ReconcileProof(plan, proof, ownership, retainedKeys, retainedForeignKeys);
        }

        ReconcileKindChecks(plan, model);
        ReconcileAdjacencyChecks(plan, ownership);

        foreach (var owned in ownership.ForeignKeys.ToArray())
        {
            if (!retainedForeignKeys.Contains(owned.Key))
            {
                owned.Definitions.Remove(plan.Definition.Identity);
            }

            if (owned.Definitions.Count == 0
                && owned.IsUnchanged)
            {
                owned.Key.DeclaringEntityType.RemoveForeignKey(owned.Key);
                ownership.ForeignKeys.Remove(owned);
            }
        }

        foreach (var owned in ownership.Keys.ToArray())
        {
            if (!retainedKeys.Contains(owned.Key))
            {
                owned.Definitions.Remove(plan.Definition.Identity);
            }

            if (owned.Definitions.Count == 0
                && owned.IsUnchanged
                && !owned.Key.IsPrimaryKey()
                && !owned
                    .Key
                    .GetReferencingForeignKeys()
                    .Any())
            {
                owned.Key.DeclaringEntityType.RemoveKey(owned.Key);
                ownership.Keys.Remove(owned);
            }
        }
    }

    internal static string ProofEntityName(
        GraphBoundDefinition definition,
        GraphBoundSource? source
    ) => ProofEntityName(definition.Identity, source?.Path);

    internal static string ProofEntityName(
        string identity,
        string? sourcePath
    ) => "Doka:Graph:Proof:"
        + identity.Length.ToString(CultureInfo.InvariantCulture)
        + ":"
        + identity
        + ":"
        + (sourcePath ?? "$instance");

    private static void ReconcileProof(
        GraphSchemaPlan plan,
        GraphPrivateProofRequirement requirement,
        GraphIndexOwnership.Ownership ownership,
        HashSet<IConventionKey> retainedKeys,
        HashSet<IConventionForeignKey> retainedForeignKeys
    ) => new ProofReconciliation(plan, requirement, ownership, retainedKeys, retainedForeignKeys).Apply();

    private static GraphMappingException Conflict(
        string message
    ) => new(GraphMappingFailureReason.SchemaConflict, message);
}
