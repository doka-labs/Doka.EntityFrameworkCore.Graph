namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphIndexPlanner
{
    private readonly partial struct Requirements
    {
        /// <summary>
        /// Resolves one endpoint to a complete physical principal or records its remaining obligation.
        /// </summary>
        private void AddEndpoint(
            GraphBoundSource edge,
            GraphBoundKey? endpoint
        )
        {
            if (endpoint is null)
            {
                return;
            }

            var candidates = true switch
            {
                _ when endpoint.PrincipalSource is { } selected => [selected],
                _ when endpoint.PrincipalEntityType is { } principal => _nodes
                    .Where(node => node.EntityType == principal)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray(),
                _ => _nodes,
            };

            if (candidates.Length != 1)
            {
                _obligations.Add(GraphSchemaIntegrityObligation.MultiSourceEndpointIntegrity);

                return;
            }

            var node = candidates[0];
            var scope = PhysicalScope(edge, node);

            if (!scope.Complete)
            {
                return;
            }

            IConventionProperty[] dependent;
            IReadOnlyList<IConventionProperty> principalProperties;

            if (endpoint.DependentForeignKey is null
                && endpoint.PrincipalKey is null)
            {
                var address = PhysicalComponents(endpoint.Components, node.Key?.Components ?? []);

                if (!address.Complete)
                {
                    return;
                }

                dependent = scope
                    .Dependent
                    .Concat(address.Dependent)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();

                principalProperties = scope
                    .Principal
                    .Concat(address.Principal)
                    .ToArray();
            }
            else
            {
                // WHY: A navigation may use a physical storage key distinct from public identity.
                dependent = scope
                    .Dependent
                    .Concat(endpoint.DependentForeignKey ?? endpoint.Properties)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray();

                principalProperties = scope
                    .Principal
                    .Concat(endpoint.PrincipalKey ?? node.Key?.Properties ?? [])
                    .ToArray();
            }

            if (dependent.Length == 0
                || !PreservesPhysicalPairs(dependent, principalProperties))
            {
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);

                return;
            }

            AddRelationship(edge, Tuple(dependent), node, Tuple(principalProperties));
        }

        /// <summary>Matches dependent and principal graph coordinates without inventing physical columns.</summary>
        private (
            IReadOnlyList<IConventionProperty> Dependent,
            IReadOnlyList<IConventionProperty> Principal,
            bool Complete
            )
            PhysicalScope(
                GraphBoundSource dependent,
                GraphBoundSource principal
            ) => PhysicalComponents(dependent.GraphKey?.Components ?? [], principal.GraphKey?.Components ?? []);

        /// <summary>Captures congruent mapped pairs and records missing canonical-coordinate integrity.</summary>
        private (
            IReadOnlyList<IConventionProperty> Dependent,
            IReadOnlyList<IConventionProperty> Principal,
            bool Complete
            )
            PhysicalComponents(
                IReadOnlyList<GraphBoundKeyComponent> left,
                IReadOnlyList<GraphBoundKeyComponent> right
            )
        {
            List<IConventionProperty> dependentProperties = [];
            List<IConventionProperty> principalProperties = [];
            var complete = true;

            if (left.Count != right.Count)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "A relationship differs from the complete canonical coordinate shape.");
            }

            for (var index = 0; index < left.Count; index++)
            {
                if (left[index].Property is { } local
                    && right[index].Property is { } target)
                {
                    dependentProperties.Add(local);
                    principalProperties.Add(target);
                }
                else if (left[index].Literal is not { } literal
                    || right[index].Literal != literal)
                {
                    complete = false;
                }
            }

            complete &= PreservesPhysicalPairs(dependentProperties, principalProperties);

            if (!complete)
            {
                // WHY: A missing virtual coordinate cannot become a partial physical FK or
                // a stricter principal uniqueness rule. Runtime checks retain the full address.
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            return (Tuple(dependentProperties), Tuple(principalProperties), complete);
        }

        /// <summary>Requires repeated dependent columns to preserve exactly the principal alias pattern.</summary>
        private static bool PreservesPhysicalPairs(
            IReadOnlyList<IConventionProperty> dependent,
            IReadOnlyList<IConventionProperty> principal
        )
        {
            if (dependent.Count != principal.Count)
            {
                return false;
            }

            for (var index = 0; index < dependent.Count; index++)
            {
                for (var previous = 0; previous < index; previous++)
                {
                    if (dependent[index] == dependent[previous] != (principal[index] == principal[previous]))
                    {
                        return false;
                    }
                }
            }

            return true;
        }

        /// <summary>Collects one complete qualified native key and foreign-key requirement.</summary>
        private void AddRelationship(
            GraphBoundSource dependent,
            IReadOnlyList<IConventionProperty> dependentProperties,
            GraphBoundSource principal,
            IReadOnlyList<IConventionProperty> principalProperties
        )
        {
            if (dependentProperties.Count == 0
                || dependentProperties.Count != principalProperties.Count)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.SchemaConflict,
                    "A graph relationship does not preserve the complete native principal address.");
            }

            var principalIsFiltered = IsFiltered(principal);
            var createPrincipal = !principalIsFiltered;
            var hasPrincipal = HasPrincipalKey(_facts, principal.EntityType, principalProperties);

            if (principalIsFiltered)
            {
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            if (dependentProperties
                .Where((property, index) =>
                    (Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType)
                    != (Nullable.GetUnderlyingType(principalProperties[index].ClrType)
                        ?? principalProperties[index].ClrType))
                .Any())
            {
                // WHY: EF foreign keys require matching model CLR types even when native converters share a type.
                _obligations.Add(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity);
                return;
            }

            var policy = _policy;

            if (dependentProperties
                .Where((property, index) => !policy.ForeignKeyColumnsMatch(property, principalProperties[index]))
                .Any())
            {
                // WHY: The native server cannot satisfy a foreign key between differing store domains; the
                // relationship is then verified natively, as for differing CLR types.
                _obligations.Add(GraphSchemaIntegrityObligation.NativeRelationshipIntegrity);
                return;
            }

            if (principalIsFiltered && !hasPrincipal)
            {
                return;
            }

            if (IsFiltered(dependent))
            {
                // WHY: A whole-table FK would impose graph participation rules on unrelated host rows.
                _obligations.Add(GraphSchemaIntegrityObligation.ParticipationEndpointIntegrity);
            }

            if (_keys.All(key => !(key.EntityType == principal.EntityType
                && key.Properties.SequenceEqual(principalProperties))))
            {
                _keys.Add(
                    new GraphPrincipalKeyRequirement(
                        principal.EntityType,
                        principalProperties,
                        createPrincipal));
            }

            if (_foreignKeys.All(key => !(key.EntityType == dependent.EntityType
                && key.PrincipalEntityType == principal.EntityType
                && key.Properties.SequenceEqual(dependentProperties)
                && key.PrincipalProperties.SequenceEqual(principalProperties))))
            {
                _foreignKeys.Add(
                    new GraphForeignKeyRequirement(
                        dependent.EntityType,
                        dependentProperties,
                        principal.EntityType,
                        principalProperties,
                        !IsFiltered(dependent)));
            }
        }
    }
}
