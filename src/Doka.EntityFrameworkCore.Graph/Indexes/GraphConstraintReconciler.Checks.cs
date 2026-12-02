namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphConstraintReconciler
{
    private static void ReconcileKindChecks(
        GraphSchemaPlan plan,
        IConventionModel model
    )
    {
        var owned = s_kindChecks.GetValue(model, _ => []);
        owned.RemoveAll(item => !item.IsUnchanged);
        var retained = new HashSet<IConventionCheckConstraint>();

        // WHY: Keep ordered index access to validate and install kind checks in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var checkIndex = 0; checkIndex < plan.KindChecks.Count; checkIndex++)
        {
            var requirement = plan.KindChecks[checkIndex];

            var name = GraphIndexOwnership.CreateName("DGCK_", requirement.EntityType, [requirement.Property])
                + "_"
                + requirement.Kind;

            var check = requirement.EntityType.FindCheckConstraint(name);

            if (check is not null
                && !StringComparer.Ordinal.Equals(check.Sql, requirement.Sql))
            {
                throw Conflict("An existing check conflicts with the complete canonical owner kind.");
            }

            if (check is null)
            {
                check = requirement.EntityType.AddCheckConstraint(name, requirement.Sql)
                    ?? throw Conflict("Another convention rejected a canonical owner-kind check.");

                owned.Add(new OwnedKindCheck(check, requirement.Sql, plan.Definition.Identity));
            }

            retained.Add(check);
            owned
                .FirstOrDefault(item => item.Check == check)
                ?.Definitions
                .Add(plan.Definition.Identity);
        }

        foreach (var item in owned.ToArray())
        {
            if (!retained.Contains(item.Check))
            {
                item.Definitions.Remove(plan.Definition.Identity);
            }

            if (item.Definitions.Count == 0
                && item.IsUnchanged)
            {
                item.Check.EntityType.RemoveCheckConstraint(item.Check.ModelName);
                owned.Remove(item);
            }
        }
    }

    private static void ReconcileAdjacencyChecks(
        GraphSchemaPlan plan,
        GraphIndexOwnership.Ownership ownership
    )
    {
        var retained = new HashSet<IConventionCheckConstraint>();

        var requirements = plan.AdjacencyChecks ?? [];

        // WHY: Use indexed traversal of the requirement list to validate and install each required adjacency predicate
        // in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var requirementIndex = 0; requirementIndex < requirements.Count; requirementIndex++)
        {
            var requirement = requirements[requirementIndex];

            if (string.IsNullOrWhiteSpace(requirement.Sql))
            {
                throw Conflict("Every required adjacency invariant needs an actual total native predicate.");
            }

            var name = GraphIndexOwnership.CreateName("DGAC_", requirement.EntityType, requirement.Properties)
                + "_"
                + requirement.Purpose;

            var check = requirement.EntityType.FindCheckConstraint(name);

            if (check is not null
                && !StringComparer.Ordinal.Equals(check.Sql, requirement.Sql))
            {
                throw Conflict("An existing native check conflicts with a required adjacency invariant.");
            }

            if (check is null)
            {
                check = requirement.EntityType.AddCheckConstraint(name, requirement.Sql)
                    ?? throw Conflict("Another convention rejected a required adjacency check.");

                ownership.AdjacencyChecks.Add(
                    new GraphIndexOwnership.OwnedAdjacencyCheck(
                        check,
                        plan.Definition.Identity));
            }

            retained.Add(check);
        }

        foreach (var owned in ownership.AdjacencyChecks.ToArray())
        {
            if (owned.Definition == plan.Definition.Identity
                && !retained.Contains(owned.Check)
                && owned.IsUnchanged)
            {
                owned.Check.EntityType.RemoveCheckConstraint(owned.Check.ModelName);
                ownership.AdjacencyChecks.Remove(owned);
            }
        }
    }

    private sealed class OwnedKindCheck
    {
        internal OwnedKindCheck(
            IConventionCheckConstraint check,
            string sql,
            string definition
        )
        {
            Check = check;
            Sql = sql;
            Name = check.Name;
            Definitions.Add(definition);
        }

        internal IConventionCheckConstraint Check { get; }
        private string Sql { get; }
        private string? Name { get; }
        internal HashSet<string> Definitions { get; } = new(StringComparer.Ordinal);

        internal bool IsUnchanged => ReferenceEquals(Check.EntityType.FindCheckConstraint(Check.ModelName), Check)
            && Check.GetConfigurationSource() == ConfigurationSource.Convention
            && Check.GetNameConfigurationSource() is null or ConfigurationSource.Convention
            && StringComparer.Ordinal.Equals(Check.Sql, Sql)
            && StringComparer.Ordinal.Equals(Check.Name, Name)
            && !Check
                .GetAnnotations()
                .Any();
    }
}
