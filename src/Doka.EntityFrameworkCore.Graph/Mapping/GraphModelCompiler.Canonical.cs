namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    /// <summary>Aligns equivalent declared permutations once, before any shared physical layout is chosen.</summary>
    private static void NormalizeCanonicalFamilies(
        GraphBoundDefinition definition
    )
    {
        var replacements = new Dictionary<GraphBoundKey, GraphBoundKey>(ReferenceEqualityComparer.Instance);
        NormalizeCanonicalFamily(
            replacements,
            definition
                .Sources
                .Select(source => source.GraphKey)
                .Concat(
                    definition
                        .HostReadProofs
                        .SelectMany(proof => proof.Dependencies)
                        .Select(dependency => dependency.DomainKey)));

        NormalizeCanonicalFamily(
            replacements,
            definition
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                .Select(source => source.Key)
                .Concat(definition.Sources.SelectMany(source => new[] { source.SourceKey, source.TargetKey })));

        NormalizeCanonicalFamily(
            replacements,
            definition
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                .Select(source => source.Key)
                .Take(1)
                .Concat(
                    definition
                        .Sources
                        .SelectMany(source => source.Roles)
                        .Where(role =>
                            role.RelatedSource?.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                        .Select(role => role.KeyBinding)),
            false);

        NormalizeCanonicalFamily(
            replacements,
            definition
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Edge)
                .Select(source => source.Key),
            definition.Declaration.Adjacency is not null);

        foreach (var edge in definition.Sources.Where(source =>
            source.Kind is GraphSourceKind.Edge && source.Key is not null))
        {
            NormalizeCanonicalFamily(
                replacements,
                new[] { replacements.GetValueOrDefault(edge.Key!, edge.Key!) }
                    .Concat(
                        definition
                            .Sources
                            .SelectMany(source => source.Roles)
                            .Where(role => role.RelatedSource == edge)
                            .Select(role => role.KeyBinding)),
                false);
        }

        foreach (var recurrence in definition.Sources.Where(source => source.Kind is GraphSourceKind.Recurrence))
        {
            NormalizeCanonicalFamily(
                replacements,
                recurrence
                    .Roles
                    .Where(role => role.Kind is GraphRoleKind.RecurrenceRuleKey)
                    .Select(role => role.KeyBinding)
                    .Concat(
                        definition
                            .Sources
                            .SelectMany(source => source.Roles)
                            .Where(role => role.RelatedSource == recurrence)
                            .Select(role => role.KeyBinding)),
                false);
        }

        ApplyCanonicalReplacements(definition, replacements);
    }

    /// <summary>Publishes normalized keys to source roles and Host-read dependencies in their original order.</summary>
    private static void ApplyCanonicalReplacements(
        GraphBoundDefinition definition,
        Dictionary<GraphBoundKey, GraphBoundKey> replacements
    )
    {
        // WHY: Use indexed traversal of the source list to normalize source keys without changing source traversal
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];

            source.GraphKey = CanonicalReplacement(replacements, source.GraphKey);
            source.Key = CanonicalReplacement(replacements, source.Key);
            source.SourceKey = CanonicalReplacement(replacements, source.SourceKey);
            source.TargetKey = CanonicalReplacement(replacements, source.TargetKey);

            for (var index = 0; index < source.Roles.Count; index++)
            {
                var role = source.Roles[index];

                if (CanonicalReplacement(replacements, role.KeyBinding) is { } normalized)
                {
                    source.Roles[index] = role with
                    {
                        KeyBinding = normalized,
                        Properties = normalized.Properties,
                    };
                }
            }
        }

        foreach (var dependency in definition.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            dependency.DomainKey = CanonicalReplacement(replacements, dependency.DomainKey)!;
        }
    }

    private static GraphBoundKey? CanonicalReplacement(
        Dictionary<GraphBoundKey, GraphBoundKey> replacements,
        GraphBoundKey? key
    ) => key is null
        ? null
        : replacements.GetValueOrDefault(key, key);

    /// <summary>Normalizes one complete canonical coordinate family into an explicitly owned replacement map.</summary>
    private static void NormalizeCanonicalFamily(
        Dictionary<GraphBoundKey, GraphBoundKey> replacements,
        IEnumerable<GraphBoundKey?> candidates,
        bool requireComplete = true
    )
    {
        var keys = candidates
            .OfType<GraphBoundKey>()
            .Distinct<GraphBoundKey>(ReferenceEqualityComparer.Instance)
            .ToArray();

        if (keys.Length == 0)
        {
            return;
        }

        var paths = keys[0].CanonicalPaths;

        foreach (var key in keys)
        {
            var order = paths
                .Select(path => Enumerable
                    .Range(0, key.Components.Count)
                    .SingleOrDefault(
                        index => key
                            .Components[index]
                            .Path
                            .SequenceEqual(path),
                        -1))
                .ToArray();

            if (key.Components.Count != paths.Count
                || order.Any(index => index < 0)
                || order
                    .Distinct()
                    .Count()
                != order.Length)
            {
                if (!requireComplete)
                {
                    // WHY: An independently mapped opaque owner remains governed by its existing
                    // native qualification/integrity obligation; it is not a shared frontier coordinate.
                    continue;
                }

                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "A canonical family requires the same complete coordinate paths, "
                    + "allowing declared permutations.");
            }

            if (order
                .Select((original, index) => original == index)
                .All(same => same))
            {
                replacements[key] = key;
                continue;
            }

            replacements[key] = ReorderCanonicalKey(key, order, paths);
        }
    }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Reorders canonical components and reversible expressions while preserving native identity.</summary>
    private static GraphBoundKey ReorderCanonicalKey(
        GraphBoundKey key,
        int[] order,
        IReadOnlyList<IReadOnlyList<string>> paths
    )
    {
        var components = order
            .Select((original, index) =>
                key.Components[original] with { Index = index })
            .ToArray();

        var properties = key.BindingKind is GraphEndpointBindingKind.PrincipalJoin
            ? key.Properties
            : Array.AsReadOnly(
                components
                    .Where(component => component.Property is not null)
                    .Select(component => component.Property!)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());

        LambdaExpression? split = null;
        LambdaExpression? compose = null;

        if (key.Split is { Body: NewArrayExpression leaves } originalSplit)
        {
            split = Expression.Lambda(
                Expression.NewArrayInit(
                    typeof(object),
                    order.Select(index => leaves.Expressions[index])),
                originalSplit.Parameters);
        }

        if (key.Compose is { } originalCompose)
        {
            var inverse = new int[order.Length];

            for (var index = 0; index < order.Length; index++)
            {
                inverse[order[index]] = index;
            }

            compose = Expression.Lambda(
                new CanonicalComponentReorder(originalCompose.Parameters[0], inverse)
                    .Visit(originalCompose.Body),
                originalCompose.Parameters);
        }

        var principal = key.CanonicalPrincipalKey is null
            ? null
            : components
                .Where(component => component.Property is not null)
                .Select(component =>
                {
                    var old = key
                        .Components
                        .Where(item => item.Property is not null)
                        .ToArray();

                    var index = Array.FindIndex(old, item => item.Path.SequenceEqual(component.Path));

                    return key.CanonicalPrincipalKey[index];
                })
                .ToArray();

        return new GraphBoundKey(
            key.CanonicalType,
            properties,
            paths,
            key.Selection,
            key.Navigation,
            key.PrincipalEntityType,
            key.Read,
            split ?? key.Split,
            compose ?? key.Compose,
            key.BindingKind,
            key.DependentForeignKey,
            key.PrincipalKey,
            principal,
            key.PrincipalSource,
            Array.AsReadOnly(components));
    }
}
