namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalModelPolicy
{
    private void QualifyHostForeignKey(
        IConventionForeignKey foreignKey
    )
    {
        if (foreignKey.Properties.Count != foreignKey.PrincipalKey.Properties.Count)
        {
            throw Unsupported("A host projection foreign key has an incomplete native column tuple.");
        }

        for (var index = 0; index < foreignKey.Properties.Count; index++)
        {
            var dependent = foreignKey.Properties[index];
            var principal = foreignKey.PrincipalKey.Properties[index];
            var left = Mapping(dependent);
            var right = Mapping(principal);
            var leftFacts = CaptureProperty(foreignKey.DeclaringEntityType, dependent)
                .ToArray();

            var rightFacts = CaptureProperty(foreignKey.PrincipalEntityType, principal)
                .ToArray();

            // WHY: This is an existing host relationship, not a graph identity or participation declaration.
            if (leftFacts.Length == 0
                || rightFacts.Length == 0
                || !StringComparer.OrdinalIgnoreCase.Equals(left.StoreTypeNameBase, right.StoreTypeNameBase)
                || (left.Converter?.ProviderClrType ?? left.ClrType)
                != (right.Converter?.ProviderClrType ?? right.ClrType)
                || leftFacts.Any(first => rightFacts.Any(second =>
                    (first.Collation is not null
                        && second.Collation is not null
                        && !StringComparer.Ordinal.Equals(first.Collation, second.Collation))
                    || (first.CharacterSet is not null
                        && second.CharacterSet is not null
                        && !StringComparer.OrdinalIgnoreCase.Equals(
                            first.CharacterSet.Value,
                            second.CharacterSet.Value)))))
            {
                throw Unsupported("A host projection foreign key has incompatible native column facets.");
            }
        }
    }

    private void QualifyFamily(
        IReadOnlyList<GraphBoundKeyComponent>[] keys
    )
    {
        for (var index = 1; index < keys.Length; index++)
        {
            QualifyComponents(keys[0], keys[index]);
        }
    }

    private void QualifyEndpoint(
        IReadOnlyList<GraphBoundKeyComponent> canonicalNodeKey,
        GraphBoundKey endpoint
    )
    {
        if (endpoint.Navigation is { } navigation)
        {
            QualifyHostForeignKey(navigation.ForeignKey);
        }

        if (endpoint.BindingKind == GraphEndpointBindingKind.PrincipalJoin)
        {
            var canonical = endpoint.CanonicalPrincipalKey
                ?? throw Unsupported("A joined endpoint must retain its complete canonical principal tuple.");

            if (endpoint.Navigation is null
                || endpoint.DependentForeignKey is null
                || endpoint.PrincipalKey is null
                || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count
                || endpoint.PrincipalSource is null)
            {
                throw Unsupported("A joined endpoint must retain its complete physical relationship.");
            }

            _ = canonical;
        }

        QualifyComponents(canonicalNodeKey, endpoint.Components);
    }

    private void QualifyComponents(
        IReadOnlyList<GraphBoundKeyComponent> first,
        IReadOnlyList<GraphBoundKeyComponent> second
    )
    {
        if (first.Count != second.Count)
        {
            throw Unsupported("Canonical identities require the same complete ordered coordinate shape.");
        }

        for (var index = 0; index < first.Count; index++)
        {
            var left = first[index];
            var right = second[index];
            var leftMapping = left.Property is { } lp
                ? Mapping(lp)
                : Mappings.FindMapping(left.ClrType);

            var rightMapping = right.Property is { } rp
                ? Mapping(rp)
                : Mappings.FindMapping(right.ClrType);

            if (left.ClrType != right.ClrType
                || leftMapping is null
                || rightMapping is null
                || !StringComparer.OrdinalIgnoreCase.Equals(
                    leftMapping.StoreTypeNameBase,
                    rightMapping.StoreTypeNameBase)
                || (leftMapping.Converter?.ProviderClrType ?? leftMapping.ClrType)
                != (rightMapping.Converter?.ProviderClrType ?? rightMapping.ClrType)
                || !ConvertersMatch(leftMapping.Converter, rightMapping.Converter)
                || (left.Property is { } a
                    && right.Property is { } b
                    && Collations(a)
                        .Any(collation => Collations(b)
                            .Any(other =>
                                collation is not null
                                && other is not null
                                && !StringComparer.Ordinal.Equals(collation, other)))))
            {
                throw Unsupported("Canonical coordinates have incompatible native conversions or equality.");
            }
        }
    }

    private void QualifyPair(
        IReadOnlyList<IConventionProperty> first,
        IReadOnlyList<IConventionProperty> second
    )
    {
        if (first.Count != second.Count)
        {
            throw Unsupported("Canonical graph identities require the same ordered native component shape.");
        }

        for (var index = 0; index < first.Count; index++)
        {
            var left = Mapping(first[index]);
            var right = Mapping(second[index]);
            var leftCollations = Collations(first[index]);
            var rightCollations = Collations(second[index]);

            if (!StringComparer.OrdinalIgnoreCase.Equals(left.StoreTypeNameBase, right.StoreTypeNameBase)
                || (left.Converter?.ProviderClrType ?? left.ClrType)
                != (right.Converter?.ProviderClrType ?? right.ClrType)
                || !ConvertersMatch(left.Converter, right.Converter)
                || leftCollations.Any(collation => rightCollations.Any(other =>
                    collation is not null && other is not null && !StringComparer.Ordinal.Equals(collation, other))))
            {
                throw Unsupported(
                    "Canonical graph identity components have incompatible native conversions or equality.");
            }
        }
    }
}
