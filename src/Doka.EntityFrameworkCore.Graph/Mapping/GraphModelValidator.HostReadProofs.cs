namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelValidator
{
    /// <summary>Revalidates ordinary and reconstructed coverage against the same actual immutable model.</summary>
    internal static void ValidateHostReadProofs(
        GraphModelDescriptor definition
    )
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        var model = definition.Sources[0].Metadata.Model;
        var canonical = definition
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(key => key is not null);

        // WHY: Use indexed traversal of the proof list to validate frozen proof sources and dependencies in their
        // stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var proofIndex = 0; proofIndex < definition.HostReadProofs.Count; proofIndex++)
        {
            var proof = definition.HostReadProofs[proofIndex];

            if (string.IsNullOrWhiteSpace(proof.Name)
                || !names.Add(proof.Name)
                || proof.DomainKeyType != definition.GraphKeyType
                || proof.PrivateOwner == proof.OwnerPath is not null
                || proof.SourcePaths.Count == 0
                || proof
                    .SourcePaths
                    .Distinct(StringComparer.Ordinal)
                    .Count()
                != proof.SourcePaths.Count)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A host-read coverage record has an invalid name, owner, domain or source set.");
            }

            var owner = proof.OwnerPath is null
                ? null
                : definition.Sources.SingleOrDefault(source => source.Path == proof.OwnerPath);

            var sourcePrivate = owner?.PrivateProofs;
            var globalPrivate = definition.PrivateInstanceProofs;
            var versions = owner?.Roles.Count(role => role.Kind is GraphRoleKind.Version) ?? 0;
            var incarnations = owner?.Roles.Count(role => role.Kind is GraphRoleKind.Incarnation) ?? 0;

            if ((!proof.PrivateOwner && owner?.Kind is not GraphSourceKind.Instance)
                || versions
                + (sourcePrivate?.Version is true
                    ? 1
                    : 0)
                + (globalPrivate?.Version is true
                    ? 1
                    : 0)
                != 1
                || incarnations
                + (sourcePrivate?.Incarnation is true
                    ? 1
                    : 0)
                + (globalPrivate?.Incarnation is true
                    ? 1
                    : 0)
                != 1
                || proof.VersionOwner is null
                || proof.IncarnationOwner is null)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "Host-read coverage requires exactly one existing version and incarnation component owner.");
            }

            ValidateCoveredSources(definition, proof);
            ValidateProofDependencies(definition, proof, model, canonical);
        }
    }

    /// <summary>Validates the exact structural and auxiliary population covered by one proof.</summary>
    private static void ValidateCoveredSources(
        GraphModelDescriptor definition,
        GraphHostReadProofDescriptor proof
    )
    {
        // WHY: Use indexed traversal of the path list to validate frozen proof sources and dependencies in their
        // stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var pathIndex = 0; pathIndex < proof.SourcePaths.Count; pathIndex++)
        {
            var path = proof.SourcePaths[pathIndex];

            var source = definition.Sources.SingleOrDefault(candidate => candidate.Path == path);

            if (source?.Kind is not (GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge
                or GraphSourceKind.Window
                or GraphSourceKind.Recurrence
                or GraphSourceKind.DurationSection))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "Host-read coverage must reference an exact existing structural or auxiliary source.");
            }

            _ = GraphSourceScope.Resolve(definition, source);

            if (GraphSourceScope.IsAuxiliary(source.Kind))
            {
                _ = GraphSourceScope.OwnerRole(source);
            }
        }
    }

    /// <summary>Validates each dependency's canonical domain, physical locator and complete writer footprint.</summary>
    private static void ValidateProofDependencies(
        GraphModelDescriptor definition,
        GraphHostReadProofDescriptor proof,
        IModel model,
        GraphKeyDescriptor? canonical
    )
    {
        var bindings = new List<GraphHostReadDependencyDescriptor>(proof.Dependencies.Count);

        // WHY: Use indexed traversal of the dependency list to validate frozen proof sources and dependencies in
        // their stored order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var dependencyIndex = 0; dependencyIndex < proof.Dependencies.Count; dependencyIndex++)
        {
            var dependency = proof.Dependencies[dependencyIndex];

            var entity = dependency.Metadata;
            var key = dependency.DomainKey;
            var properties = entity
                .GetProperties()
                .ToHashSet();

            var locator = GraphModelFactSelection.PhysicalLocator(entity);

            if (definition.FixedInstanceKey is { } fixedKey
                && (key.Properties.Count != 0
                    || key.Components.Count != 1
                    || key.Components[0].Path.Count != 0
                    || key.Read?.Body is not ConstantExpression constant
                    || constant.Type != definition.GraphKeyType
                    || !definition
                        .FixedInstanceComparer()
                        .Equals(constant.Value, fixedKey.UntypedValue)))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A fixed graph dependency must retain the definition's existing canonical fixed key.");
            }

            if (!ReferenceEquals(model.FindEntityType(entity.Name), entity)
                || bindings.Any(existing => existing.Metadata == entity
                    && GraphDeclarationMerge.Equivalent(existing.DomainKey.Read, key.Read))
                || key.CanonicalType != proof.DomainKeyType
                || key.Read is not { } read
                || read.ReturnType != proof.DomainKeyType
                || read.Parameters.Count != 1
                || read.Parameters[0].Type != entity.ClrType
                || key.Components.Count == 0
                || key.Properties.Any(property => property.IsNullable
                    || !properties.Contains(property.Metadata))
                || key.BindingKind is not GraphEndpointBindingKind.Direct
                || locator.Count == 0
                || !locator.SequenceEqual(
                    dependency.PhysicalLocator
                        .Select(property => (IReadOnlyProperty)property.Metadata))
                || !properties.SetEquals(dependency.WriteProperties.Select(property => property.Metadata))
                || dependency.WriteProperties.Count != properties.Count
                || (canonical is not null
                    && (canonical.Components.Count != key.Components.Count
                        || canonical
                            .Components
                            .Where((component, index) =>
                                !component.Path.SequenceEqual(key.Components[index].Path)
                                || component.ClrType != key.Components[index].ClrType)
                            .Any())))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "A host-read dependency requires its actual complete domain, locator and write footprint.");
            }

            ValidateCapture(key.Read);
            ValidateCapture(key.Split);
            ValidateCapture(key.Compose);
            bindings.Add(dependency);
        }
    }
}
