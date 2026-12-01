namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphConstraintReconciler
{
    /// <summary>Copies qualified native address facets and predicates into one newly owned proof table.</summary>
    private readonly struct ProofAddressWriter
    {
        private readonly GraphSchemaPlan _plan;
        private readonly IConventionEntityType _proofEntity;
        private readonly List<IConventionProperty> _graphAddress;
        private readonly Dictionary<IConventionProperty, IConventionProperty> _physicalAddress;

        internal ProofAddressWriter(
            GraphSchemaPlan plan,
            IConventionEntityType proofEntity,
            List<IConventionProperty> graphAddress,
            Dictionary<IConventionProperty, IConventionProperty> physicalAddress
        )
        {
            _plan = plan;
            _proofEntity = proofEntity;
            _graphAddress = graphAddress;
            _physicalAddress = physicalAddress;
        }

        /// <summary>Copies the complete instance address family and its closed literal alternatives.</summary>
        internal void CopyInstanceFamily(
            IReadOnlyList<GraphBoundKey> family
        )
        {
            if (family.Count == 0
                || family[0].Components.Count == 0)
            {
                throw Conflict("A global instance proof requires its complete qualified address family.");
            }

            var coordinates = family[0].Components;

            for (var index = 0; index < coordinates.Count; index++)
            {
                var members = new GraphBoundKeyComponent[family.Count];

                for (var branch = 0; branch < family.Count; branch++)
                {
                    var components = family[branch].Components;

                    if (components.Count != coordinates.Count
                        || components[index].Index != index
                        || !components[index]
                            .Path
                            .SequenceEqual(coordinates[index].Path))
                    {
                        throw Conflict("An instance address family has incompatible canonical coordinates.");
                    }

                    members[branch] = components[index];
                }

                var native = _plan.Policy.CaptureAddressFamily(members);
                var property = AddAddress(
                    _proofEntity,
                    "GraphAddress" + index.ToString(CultureInfo.InvariantCulture),
                    coordinates[index].ClrType);

                property.SetValueConverter(native.Converter);
                property.SetProviderClrType(native.ProviderClrType);
                property.SetColumnType(native.ColumnType);
                property.SetMaxLength(native.MaxLength);
                property.SetPrecision(native.Precision);
                property.SetScale(native.Scale);
                property.SetIsUnicode(native.Unicode);
                property.SetCollation(native.Collation);
                CopyCharacterSet(native.CharacterSet, native.Collation);
                _graphAddress.Add(property);
            }

            var alternatives = new SortedSet<string>(StringComparer.Ordinal);

            // WHY: Keep ordered index access to preserve the existing proof-coordinate and family traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var branch = 0; branch < family.Count; branch++)
            {
                List<string> clauses = [];

                for (var index = 0; index < coordinates.Count; index++)
                {
                    if (family[branch]
                            .Components[index].Literal is { } literal)
                    {
                        clauses.Add(
                            $"({_plan.Policy.ComponentLiteralCheckSql(
                                _proofEntity,
                                _graphAddress[index],
                                literal)})");
                    }
                }

                if (clauses.Count == 0)
                {
                    // WHY: Only a genuinely all-mapped INSTANCE branch admits the full static
                    // coordinate domain. Node and edge scopes never supply such an alternative.
                    return;
                }

                alternatives.Add($"({string.Join(" AND ", clauses)})");
            }

            var sql = string.Join(" OR ", alternatives);
            _ = _proofEntity.AddCheckConstraint(
                    GraphIndexOwnership.CreateName("DGCL_", _proofEntity, _graphAddress),
                    sql)
                ?? throw Conflict("Another convention rejected the complete instance-family predicate.");
        }

        /// <summary>Copies mapped or literal native coordinates without dropping their predicates.</summary>
        internal void CopyCoordinates(
            IReadOnlyList<GraphPrivateProofSchema.Coordinate<IConventionProperty>> components,
            List<IConventionProperty> destination
        )
        {
            // WHY: Keep ordered index access to preserve the existing proof-coordinate and family traversal order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < components.Count; index++)
            {
                var component = components[index];

                if (component.Property is { } mapped)
                {
                    CopyAddress([mapped], component.Name, destination, false);
                    continue;
                }

                var literal = component.Literal!;
                var native = component.NativeValue ?? _plan.Policy.CaptureLiteral(literal);
                var property = AddAddress(_proofEntity, component.Name, component.ClrType);

                property.SetValueConverter(native.Converter);
                property.SetProviderClrType(native.ProviderClrType);
                property.SetColumnType(native.ColumnType);
                property.SetMaxLength(native.MaxLength);
                property.SetPrecision(native.Precision);
                property.SetScale(native.Scale);
                property.SetIsUnicode(native.Unicode);
                property.SetCollation(native.Collation);
                CopyCharacterSet(native.CharacterSet, native.Collation);
                var sql = _plan.Policy.ComponentLiteralCheckSql(_proofEntity, property, literal);
                _ = _proofEntity.AddCheckConstraint(
                        GraphIndexOwnership.CreateName("DGCL_", _proofEntity, [property]),
                        sql)
                    ?? throw Conflict("Another convention rejected a private canonical literal predicate.");

                destination.Add(property);
            }
        }

        /// <summary>Requires one reconstructible native mapping before copying an owner coordinate.</summary>
        private void CopyAddress(
            IReadOnlyList<IConventionProperty> sources,
            string prefix,
            List<IConventionProperty> destination,
            bool indexed = true
        )
        {
            for (var index = 0; index < sources.Count; index++)
            {
                var source = sources[index];
                var facts = _plan
                    .ProviderFacts
                    .Properties
                    .Where(fact =>
                        StringComparer.Ordinal.Equals(fact.EntityName, source.DeclaringType.Name)
                        && StringComparer.Ordinal.Equals(fact.PropertyName, source.Name))
                    .ToArray();

                if (facts.Length == 0
                    || facts.Any(fact => fact.ColumnType is null)
                    || facts
                        .Select(fact => (fact.ColumnType, fact.Collation, fact.ProviderClrType,
                            fact.MaxLength, fact.Precision, fact.Scale, fact.Unicode))
                        .Distinct()
                        .Count()
                    != 1)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.NativeFacetUnsupported,
                        "A private proof address has no single reconstructible native component mapping.");
                }

                var native = facts[0];
                var property = AddAddress(
                    _proofEntity,
                    indexed
                        ? prefix + index.ToString(CultureInfo.InvariantCulture)
                        : prefix,
                    source.ClrType);

                if (source.FindAnnotation(RelationalAnnotationNames.ColumnType)
                        ?.Value is string columnType)
                {
                    property.SetColumnType(columnType);
                }

                property.SetCollation(native.Collation);
                property.SetMaxLength(source.GetMaxLength());
                property.SetPrecision(source.GetPrecision());
                property.SetScale(source.GetScale());
                property.SetIsUnicode(source.IsUnicode());
                property.SetValueConverter(source.GetValueConverter());
                property.SetProviderClrType(source.GetProviderClrType());
                CopyCharacterSet(native.CharacterSet, native.Collation);
                destination.Add(property);
                _physicalAddress.TryAdd(source, property);
            }
        }

        /// <summary>Preserves compatible native character-set defaults when no collation supplies them.</summary>
        internal void CopyCharacterSet(
            GraphNativeCharacterSetFacts? characterSet,
            string? collation
        )
        {
            if (characterSet is null
                || collation is not null)
            {
                return;
            }

            if (_proofEntity.FindAnnotation(characterSet.AnnotationName)
                    ?.Value is string previousValue
                && !StringComparer.OrdinalIgnoreCase.Equals(previousValue, characterSet.Value))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "Private address components require incompatible native character-set defaults.");
            }

            _proofEntity.SetAnnotation(characterSet.AnnotationName, characterSet.Value);
        }
    }
}
