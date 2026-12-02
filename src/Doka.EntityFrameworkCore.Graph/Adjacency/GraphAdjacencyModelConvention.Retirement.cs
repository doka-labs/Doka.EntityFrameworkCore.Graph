namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphAdjacencyModelConvention
{
    private static bool SameOriginal(
        GraphBoundSource first,
        GraphBoundSource second
    )
    {
        var firstKey = first.EntityType.FindPrimaryKey()
                ?.Properties
            ?? [];

        var secondKey = second.EntityType.FindPrimaryKey()
                ?.Properties
            ?? [];

        if (PhysicalTable(first.EntityType, firstKey) != PhysicalTable(second.EntityType, secondKey)
            || !firstKey
                .Select(property => (property.GetColumnName(), property.ClrType))
                .SequenceEqual(secondKey.Select(property => (property.GetColumnName(), property.ClrType)))
            || first.GraphOwned != second.GraphOwned
            || !SameKey(first.GraphKey, second.GraphKey)
            || !SameKey(first.Key, second.Key)
            || !SameKey(first.SourceKey, second.SourceKey)
            || !SameKey(first.TargetKey, second.TargetKey)
            || first.EdgeKind?.GetColumnName() != second.EdgeKind?.GetColumnName())
        {
            return false;
        }

        var firstRoles = first
            .Roles
            .Where(role => role.Kind is not GraphRoleKind.SourceFilter)
            .ToArray();

        var secondRoles = second
            .Roles
            .Where(role => role.Kind is not GraphRoleKind.SourceFilter)
            .ToArray();

        if (firstRoles.Length != secondRoles.Length)
        {
            throw Conflict("Aliases of one original must retain congruent data and feature authorities.");
        }

        for (var index = 0; index < firstRoles.Length; index++)
        {
            var left = firstRoles[index];
            var right = secondRoles[index];

            if (left.Kind != right.Kind
                || left.Name != right.Name
                || left.Flags != right.Flags
                || left.ValueType != right.ValueType
                || !GraphDeclarationMerge.Equivalent(
                    left.Expression,
                    right.Expression)
                || !GraphDeclarationMerge.Equivalent(left.Constant, right.Constant))
            {
                throw Conflict("Aliases of one original have incompatible data or feature authority.");
            }
        }

        return true;
    }

    private static bool SameKey(
        GraphBoundKey? first,
        GraphBoundKey? second
    ) => first is null
        ? second is null
        : second is not null
        && first.CanonicalType == second.CanonicalType
        && first.BindingKind == second.BindingKind
        && first
            .Properties
            .Select(property => property.GetColumnName())
            .SequenceEqual(second.Properties.Select(property => property.GetColumnName()))
        && first
            .CanonicalPaths
            .Select(path => string.Join(".", path))
            .SequenceEqual(second.CanonicalPaths.Select(path => string.Join(".", path)))
        && first
            .Components
            .Select(component => component.Literal)
            .SequenceEqual(second.Components.Select(component => component.Literal))
        && (first.PrincipalKey ?? [])
        .Select(property => (property.GetColumnName(), property.ClrType))
        .SequenceEqual((second.PrincipalKey ?? []).Select(property => (property.GetColumnName(), property.ClrType)))
        && (first.CanonicalPrincipalKey ?? [])
        .Select(property => (property.GetColumnName(), property.ClrType))
        .SequenceEqual(
            (second.CanonicalPrincipalKey ?? [])
            .Select(property => (property.GetColumnName(), property.ClrType)));

    private static void Retire(
        IConventionModel model,
        string definition
    )
    {
        var ownership = GraphIndexOwnership.For(model);
        var previous = ownership
            .AdjacencyEntities
            .Where(owned => owned.Definition == definition)
            .ToArray();

        var removable = previous
            .Where(owned => owned.IsUnchanged)
            .ToArray();

        while (true)
        {
            var entities = removable
                .Select(owned => owned.Entity)
                .ToHashSet();

            var next = removable
                .Where(owned => owned
                    .Entity
                    .GetReferencingForeignKeys()
                    .All(key => entities.Contains(key.DeclaringEntityType)))
                .ToArray();

            if (next.Length == removable.Length)
            {
                break;
            }

            removable = next;
        }

        var retained = previous
            .Except(removable)
            .Select(owned => owned.Entity)
            .ToHashSet();

        // WHY: A Host-adopted table includes its retained physical relationships. Transfer
        // ownership rather than later deleting its keys/indexes through another reconciler.
        ownership.Indexes.RemoveAll(owned => retained.Contains(owned.Index.DeclaringEntityType));
        ownership.Keys.RemoveAll(owned => retained.Contains(owned.Key.DeclaringEntityType));
        ownership.ForeignKeys.RemoveAll(owned => retained.Contains(owned.Key.DeclaringEntityType)
            || retained.Contains(owned.Key.PrincipalEntityType));

        ownership.AdjacencyChecks.RemoveAll(owned => retained.Contains(owned.Check.EntityType));

        foreach (var entity in retained)
        {
            if (entity.FindAnnotation(GraphAdjacencyDescriptor.AnnotationName) is { Value: string name } marker
                && name == entity.Name
                && marker.GetConfigurationSource() is ConfigurationSource.Convention)
            {
                entity.RemoveAnnotation(GraphAdjacencyDescriptor.AnnotationName);
            }
        }

        foreach (var owned in removable)
        {
            foreach (var key in owned
                .Entity
                .GetReferencingForeignKeys()
                .ToArray())
            {
                key.DeclaringEntityType.RemoveForeignKey(key);
            }
        }

        foreach (var owned in removable)
        {
            model.RemoveEntityType(owned.Entity);
            ownership.AdjacencyEntities.Remove(owned);
        }

        ownership.AdjacencyEntities.RemoveAll(owned => owned.Definition == definition);
    }
}
