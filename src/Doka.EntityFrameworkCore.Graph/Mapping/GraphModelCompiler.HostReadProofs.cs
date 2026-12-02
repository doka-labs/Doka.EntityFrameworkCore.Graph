namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    /// <summary>Uses the ordinary property/key compiler over actual dependency roots, never synthetic
    /// sources.</summary>
    private static ReadOnlyCollection<GraphBoundHostReadProof> BindHostReadProofs(
        IConventionModel model,
        GraphBoundDefinition definition
    )
    {
        var proofs = new List<GraphBoundHostReadProof>(definition.Declaration.HostReadProofs.Count);

        foreach (var declaration in definition.Declaration.HostReadProofs.OrderBy(
            proof => proof.Name,
            StringComparer.Ordinal))
        {
            if (declaration.DomainKeyType != definition.GraphKeyType
                || declaration.PrivateOwner == declaration.Owner is not null)
            {
                throw new GraphMappingException(
                    "A host-read proof requires exactly one existing instance owner "
                    + "and the complete canonical graph key type.");
            }

            var candidates = declaration
                .Dependencies
                .Select(dependency => BindHostReadDependency(model, definition, dependency))
                .OrderBy(dependency => dependency.EntityType.Name, StringComparer.Ordinal)
                .ToArray();

            proofs.Add(
                new GraphBoundHostReadProof(
                    declaration,
                    declaration.Owner is { } owner
                        ? ResolveHostReadSource(model, definition, owner)
                        : null,
                    Array.AsReadOnly(
                        declaration
                            .Sources
                            .Select(selected => ResolveHostReadSource(model, definition, selected))
                            .OrderBy(
                                source => source.Path,
                                StringComparer.Ordinal)

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()),
                    DistinctDependencies(candidates)
                        .AsReadOnly()));
        }

        return proofs.AsReadOnly();
    }

    private static GraphBoundSource ResolveHostReadSource(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphHostReadSourceSelection selected
    )
    {
        var entity = selected.EntityTypeName is { } name
            ? model.FindEntityType(name)
            : model.FindEntityType(selected.EntityType);

        var matches = definition
            .Sources
            .Where(source => source.Kind == selected.Kind
                && source.EntityType == entity
                && source.EntityType.ClrType == selected.EntityType)
            .ToArray();

        return matches.Length != 1
            ? throw new GraphMappingException(
                "A host-read proof must select one exact existing source kind "
                + "and actual EF root; ambiguous shared roots require their explicit EF name.")
            : matches[0];
    }

    private static GraphBoundHostReadDependency BindHostReadDependency(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphHostReadDependencyDeclaration dependency
    )
    {
        var entity = (dependency.EntityTypeName is { } name
                ? model.FindEntityType(name)
                : model.FindEntityType(dependency.EntityType))
            ?? throw new GraphMappingException("A host-read dependency must select an exact mapped root.");

        if (entity.ClrType != dependency.EntityType)
        {
            throw new GraphMappingException(
                "A host-read dependency root has a different selected CLR type.");
        }

        if (definition.FixedInstanceKey is { } fixedKey)
        {
            if (dependency.DomainKey is not null)
            {
                var selected = BindKey(entity, dependency.DomainKey)!;

                if (StripConvert(selected.Read?.Body) is not ConstantExpression constant
                    || constant.Type != definition.GraphKeyType
                    || !Equals(constant.Value, fixedKey.UntypedValue))
                {
                    throw new GraphMappingException(
                        "A fixed graph dependency must use its existing fixed "
                        + "key or an explicitly proved equivalent constant projection.");
                }
            }

            // WHY: All dependency writes affect this same fixed graph. Reuse its existing
            // canonical value instead of inventing an unrelated row-varying domain selector.
            var key = BindFixedHostReadDomain(entity.ClrType, definition.GraphKeyType, fixedKey);

            return new GraphBoundHostReadDependency(entity, key, true);
        }

        if (dependency.DomainKey is null)
        {
            throw new GraphMappingException(
                "A variable-instance dependency requires its complete mapped domain projection.");
        }

        return new GraphBoundHostReadDependency(entity, BindKey(entity, dependency.DomainKey)!);
    }

    private static List<GraphBoundHostReadDependency> DistinctDependencies(
        GraphBoundHostReadDependency[] candidates
    )
    {
        var dependencies = new List<GraphBoundHostReadDependency>(candidates.Length);

        foreach (var candidate in candidates)
        {
            // WHY: Exact repeated projections, including equivalent fixed forms, are
            // idempotent. A different complete projection on the same root remains a separate domain link.
            if (dependencies.All(existing => !(existing.EntityType == candidate.EntityType
                && GraphDeclarationMerge.Equivalent(existing.DomainKey.Read, candidate.DomainKey.Read))))
            {
                dependencies.Add(candidate);
            }
        }

        return dependencies;
    }

    /// <summary>Shares the existing fixed scalar authority between declaration binding and source
    /// projections.</summary>
    internal static GraphBoundKey BindFixedHostReadDomain(
        Type entityType,
        Type keyType,
        GraphInstanceKey fixedKey,
        GraphNativeValueFacts? nativeValue = null
    )
    {
        var parameter = Expression.Parameter(entityType, "row");
        var literal = new GraphConstantValue(keyType, fixedKey.UntypedValue);
        var component = new GraphBoundKeyComponent(0, Array.Empty<string>(), keyType, null, literal)
        {
            NativeValue = nativeValue,
        };

        return new GraphBoundKey(
            keyType,
            Array.Empty<IConventionProperty>(),
            new IReadOnlyList<string>[] { Array.Empty<string>() },
            Read: Expression.Lambda(Expression.Constant(fixedKey.UntypedValue, keyType), parameter),
            CanonicalComponents: new[] { component });
    }
}
