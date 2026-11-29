namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reuses qualified host paths and removes only unchanged objects created by graph conventions.</summary>
internal static class GraphIndexReconciler
{
    internal static bool HasQualifiedAccessPath(
        GraphIndexRequirement requirement,
        GraphProviderModelFacts facts
    )
    {
        // WHY: Identity uniqueness is separate from ordered lookup coverage, which may use a longer native path.
        var access = requirement with { IsUnique = false };

        return HasSuitableKey(access, facts)
            || requirement
                .EntityType
                .GetIndexes()
                .Any(index => IsSuitable(index, access, facts));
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
        ownership.Indexes.RemoveAll(owned => !owned.IsUnchanged);
        var retained = new HashSet<IConventionIndex>();

        foreach (var requirement in plan
            .Indexes
            .OrderByDescending(index => index.Properties.Count)
            .ThenByDescending(index => index.IsUnique))
        {
            var facts = plan.Policy.Capture(plan.Definition);

            if (HasSuitableKey(requirement, facts))
            {
                continue;
            }

            var existing = requirement
                .EntityType
                .GetIndexes()
                .Where(index => IsSuitable(index, requirement, facts))
                .OrderBy(index => ownership.Indexes.Any(owned => owned.Index == index))
                .FirstOrDefault();

            if (existing is null
                && !requirement.CreateWhenMissing)
            {
                continue;
            }

            if (existing is null)
            {
                EnsurePhysicalTuple(requirement.EntityType, requirement.Properties);
                var stem = GraphIndexOwnership.CreateName(
                        "DGIX_",
                        requirement.EntityType,
                        requirement.Properties,
                        requirement.Descending)
                    + (requirement.IsUnique
                        ? "_U"
                        : "_L");

                var name = stem;
                var suffix = 0;

                while (requirement.EntityType.FindIndex(name) is not null)
                {
                    suffix++;
                    name = stem + "_" + suffix.ToString(CultureInfo.InvariantCulture);
                }

                existing = requirement.EntityType.AddIndex(requirement.Properties, name)
                    ?? throw new GraphMappingException(
                        GraphMappingFailureReason.SchemaConflict,
                        "Another convention rejected a required graph index.");

                existing.SetIsUnique(requirement.IsUnique);
                existing.SetIsDescending(requirement.Descending);
                existing.SetDatabaseName(name);
                ownership.Indexes.Add(new GraphIndexOwnership.OwnedIndex(existing, plan.Definition.Identity));
            }

            retained.Add(existing);
            ownership
                .Indexes
                .FirstOrDefault(owned => owned.Index == existing)
                ?.Definitions
                .Add(plan.Definition.Identity);
        }

        foreach (var owned in ownership.Indexes.ToArray())
        {
            if (!retained.Contains(owned.Index))
            {
                owned.Definitions.Remove(plan.Definition.Identity);
            }

            if (owned.Definitions.Count == 0
                && owned.IsUnchanged)
            {
                owned.Index.DeclaringEntityType.RemoveIndex(owned.Index);
                ownership.Indexes.Remove(owned);
            }
        }
    }

    internal static void EnsurePhysicalTuple(
        IConventionEntityType entity,
        IReadOnlyList<IConventionProperty> properties
    )
    {
        var tables = entity
            .GetMappingFragments(StoreObjectType.Table)
            .Select(fragment => fragment.StoreObject);

        if (StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is { } primary)
        {
            tables = tables.Prepend(primary);
        }

        if (tables.All(table => !properties.All(property => property.GetColumnName(table) is not null)))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.NativeFacetUnsupported,
                "A required graph tuple spans physical tables and cannot be a native index or key.");
        }
    }

    private static bool IsSuitable(
        IConventionIndex index,
        GraphIndexRequirement requirement,
        GraphProviderModelFacts facts
    )
    {
        var native = facts.Indexes.FirstOrDefault(candidate => !candidate.IsPrincipalKey
            && StringComparer.Ordinal.Equals(candidate.EntityName, requirement.EntityType.Name)
            && StringComparer.Ordinal.Equals(
                candidate.Name,
                GraphIndexOwnership.IndexFactName(requirement.EntityType, index)));

        if (native is null
            || native.HasPrefixLengths
            || native.HasUnsupportedOptions
            || !HasMatchingPrefix(index.Properties, requirement))
        {
            return false;
        }

        // WHY: UNIQUE(A,B,C) permits repeated (A,B); it cannot satisfy UNIQUE(A,B).
        if (requirement.IsUnique)
        {
            return index.IsUnique
                && index.Properties.Count == requirement.Properties.Count
                && requirement.Properties.All(property => !property.IsNullable);
        }

        return native.SupportsLeftPrefix
            && (requirement.Purpose is "HostReadDomain"
                || DirectionsMatch(index.IsDescending, requirement.Descending));
    }

    private static bool HasSuitableKey(
        GraphIndexRequirement requirement,
        GraphProviderModelFacts facts
    ) => requirement
        .EntityType
        .GetKeys()
        .Any(key => HasMatchingPrefix(key.Properties, requirement)
            && facts.Indexes.Any(native => native.IsPrincipalKey
                && StringComparer.Ordinal.Equals(native.EntityName, requirement.EntityType.Name)
                && StringComparer.Ordinal.Equals(
                    native.Name,
                    GraphIndexOwnership.KeyFactName(requirement.EntityType, key))
                && native is { HasPrefixLengths: false, HasUnsupportedOptions: false }
                && (requirement.IsUnique
                    ? key.Properties.Count == requirement.Properties.Count
                    && requirement.Properties.All(property => !property.IsNullable)
                    : native.SupportsLeftPrefix
                    && (requirement.Purpose is "HostReadDomain"
                        || requirement.Descending.All(direction => !direction)))));

    private static bool HasMatchingPrefix(
        IReadOnlyList<IConventionProperty> actual,
        GraphIndexRequirement requirement
    )
    {
        var expected = requirement.Properties;

        if (requirement.Purpose is not "HostReadDomain")
        {
            return HasMatchingPrefix<IConventionProperty>(actual, expected, ReferenceEqualityComparer.Instance);
        }

        if (actual.Count < expected.Count)
        {
            return false;
        }

        // WHY: Every domain prefix coordinate is constrained by native equality. Its leading
        // column permutation and direction do not define output order; ordered paths still do.
        // WHY: Check native prefix coverage by coordinate without imposing an output ordering on the equality prefix.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < expected.Count; index++)
        {
            if (!expected.Contains(actual[index]))
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>Checks complete ordered left-prefix coverage with the caller's coordinate identity.</summary>
    internal static bool HasMatchingPrefix<T>(
        IReadOnlyList<T> actual,
        IReadOnlyList<T> expected,
        IEqualityComparer<T>? comparer = null
    )
    {
        if (actual.Count < expected.Count)
        {
            return false;
        }

        comparer ??= EqualityComparer<T>.Default;

        // WHY: Compare aligned prefix coordinates directly and stop at the first caller-defined inequality.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < expected.Count; index++)
        {
            if (!comparer.Equals(actual[index], expected[index]))
            {
                return false;
            }
        }

        return true;
    }

    private static bool DirectionsMatch(
        IReadOnlyList<bool>? actual,
        IReadOnlyList<bool> expected
    )
    {
        for (var index = 0; index < expected.Count; index++)
        {
            var direction = actual is not null && (actual.Count == 0 || actual[index]);

            if (direction != expected[index])
            {
                return false;
            }
        }

        return true;
    }
}
