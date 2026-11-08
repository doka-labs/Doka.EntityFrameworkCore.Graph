using System.Collections;
using Microsoft.EntityFrameworkCore.ChangeTracking;

namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies model shape while delegating graph, numeric, and temporal meaning to the core.</summary>
internal static class GraphModelValidator
{
    /// <summary>Checks canonical identity and native nullability without allocating a projected tuple.</summary>
    /// <remarks>The caller selects the dependent native tuple for a principal-join binding.</remarks>
    internal static CanonicalKeyIssue InspectCanonicalKey<TProperty>(
        Type canonicalType,
        Type expectedType,
        int componentCount,
        IReadOnlyList<TProperty> native,
        Func<TProperty, bool> isNullable
    )
    {
        if (canonicalType != expectedType
            || componentCount == 0
            || native.Count == 0)
        {
            return CanonicalKeyIssue.Shape;
        }

        // WHY: Inspect native coordinates by index and report the first nullable coordinate before accepting the key.
        // ReSharper disable once ForCanBeConvertedToForeach
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < native.Count; index++)
        {
            if (isNullable(native[index]))
            {
                return CanonicalKeyIssue.NullableNativeComponent;
            }
        }

        return CanonicalKeyIssue.None;
    }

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
                            .Equals(constant.Value, fixedKey)))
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

    internal static (Type GraphKey, Type NodeKey, Type EdgeKey) AccessKeys(
        Type accessType
    )
    {
        for (var type = accessType; type is not null; type = type.BaseType)
        {
            if (type.IsGenericType
                && type.GetGenericTypeDefinition() == typeof(GraphAccess<,,>))
            {
                var arguments = type.GetGenericArguments();

                return (arguments[0], arguments[1], arguments[2]);
            }
        }

        throw new GraphMappingException(
            GraphMappingFailureReason.CanonicalKeyTypeMismatch,
            "The declared access must specify its graph, node, and edge canonical key types.");
    }

    internal static void Validate(
        GraphBoundDefinition definition
    )
    {
        _ = new GraphRules(definition.Kind, definition.AllowSelfEdges, definition.IsMultigraph);

        if (!definition.IsMultigraph
            && definition.EdgeKeyType != typeof(SimpleEdgeKey<>).MakeGenericType(definition.NodeKeyType))
        {
            Canonical("A simple graph access must use SimpleEdgeKey<TNodeKey> as its edge key.");
        }

        if (!definition.Sources.Any(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            throw new GraphMappingException("A graph definition must declare an existing node population.");
        }

        if (definition.Declaration.FixedInstance is { } fixedInstance)
        {
            if (fixedInstance.KeyType != definition.GraphKeyType)
            {
                Canonical("The fixed instance key differs from the access graph-key type.");
            }

            ValidateCapture(fixedInstance.UntypedKey);

            if (definition.Sources.Any(source => source.Kind is GraphSourceKind.Instance
                || source.GraphKey is not null))
            {
                throw new GraphMappingException("A fixed graph instance cannot also select a mapped instance role.");
            }
        }
        else if (!definition.Sources.Any(source => source.Kind is GraphSourceKind.Instance))
        {
            throw new GraphMappingException(
                "A graph must select a mapped instance population or an explicit fixed instance.");
        }

        // WHY: Keep ordered index access to validate selected coordinates in their existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];

            if (GraphSourceScope.IsAuxiliary(source.Kind))
            {
                _ = GraphSourceScope.Resolve(definition, source);
            }

            if (definition.FixedInstanceKey is null
                && (source.GraphKey is not null || !GraphSourceScope.IsAuxiliary(source.Kind)))
            {
                Key(source.GraphKey, definition.GraphKeyType, "graph instance");
            }

            switch (source.Kind)
            {
                case GraphSourceKind.Instance:
                    // WHY: The graph-key role already checked instance identity; shared role validation must still run.
                    break;
                case GraphSourceKind.Node:
                case GraphSourceKind.HostNode:
                    Key(source.Key, definition.NodeKeyType, "node identity");
                    break;
                case GraphSourceKind.Edge:
                    Key(source.SourceKey, definition.NodeKeyType, "source endpoint");
                    Key(source.TargetKey, definition.NodeKeyType, "target endpoint");

                    if (definition.IsMultigraph)
                    {
                        Key(source.Key, definition.EdgeKeyType, "edge identity");
                    }
                    else if (source.Key is not null)
                    {
                        throw new GraphMappingException(
                            "Independent named edge identities require explicit multigraph mode.");
                    }

                    if (definition.Kind is GraphKind.Mixed
                        && source.EdgeKind is null)
                    {
                        throw new GraphMappingException(
                            "A mixed graph requires an explicit mapped edge-kind discriminator.");
                    }

                    if (source.Declaration.Edge?.EdgeKind is { } discriminator
                        && Equals(discriminator.Directed.UntypedValue, discriminator.Undirected.UntypedValue))
                    {
                        throw new GraphMappingException("Directed and undirected discriminator values must differ.");
                    }

                    break;
                case GraphSourceKind.Window:
                    ValidateWindow(definition, source);
                    break;
                case GraphSourceKind.Recurrence:
                    ValidateRecurrence(definition, source);
                    break;
                case GraphSourceKind.DurationSection:
                    ValidateSection(definition, source);
                    break;
                default:
                    // WHY: Every source kind must select its declared identity or feature validation.
                    throw new GraphMappingException("A graph source declares an unknown source kind.");
            }

            var controlled = ControlledProperties(source);

            // WHY: Keep ordered index access to validate selected coordinates in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < source.Roles.Count; roleIndex++)
            {
                var role = source.Roles[roleIndex];

                ValidateOwnerKeyLayout(role.KeyBinding);

                if (role.Kind is GraphRoleKind.DataAssignment
                    or GraphRoleKind.CostWrite
                    or GraphRoleKind.DurationWrite
                    or GraphRoleKind.RecurrenceClear)
                {
                    // WHY: Keep ordered index access to validate selected coordinates in their existing order.
                    // ReSharper disable once ForCanBeConvertedToForeach
                    for (var propertyIndex = 0; propertyIndex < role.Properties.Count; propertyIndex++)
                    {
                        var property = role.Properties[propertyIndex];

                        if (controlled.Contains(property))
                        {
                            throw new GraphMappingException(
                                GraphMappingFailureReason.ProtectedWrite,
                                $"Assignment '{source.EntityType.Name}.{property.Name}' overwrites a protected role.");
                        }

                        if (property.GetBeforeSaveBehavior() != PropertySaveBehavior.Save)
                        {
                            throw new GraphMappingException(
                                GraphMappingFailureReason.ProtectedWrite,
                                $"Destination '{source.EntityType.Name}.{property.Name}' is not writable before save.");
                        }

                        if (role.Constant?.Value is null
                            && role.Constant is not null
                            && !property.IsNullable)
                        {
                            throw new GraphMappingException(
                                GraphMappingFailureReason.RequiredValueMissing,
                                "A nonnullable mapped destination cannot receive an explicit null constant.");
                        }
                    }
                }
            }

            if (source is { GraphOwned: true, Kind: GraphSourceKind.Window or GraphSourceKind.DurationSection })
            {
                ValidateOwnedRow(source);
            }
        }

        if (definition.PrivateInstanceProofs is { } proofs)
        {
            foreach (var instance in definition.Sources.Where(source => source.Kind is GraphSourceKind.Instance))
            {
                _ = PrivateProof(
                    definition.Declaration.PrivateInstanceProofs,
                    instance.Declaration.Version,
                    instance.Declaration.Incarnation);
            }

            if (definition.FixedInstanceKey is null
                && !definition.Sources.Any(source => source.Kind is GraphSourceKind.Instance))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.PrivateProofIncomplete,
                    $"Private instance proof table '{proofs.TableName}' has no complete instance address.");
            }
        }
    }

    internal static GraphPrivateProofDescriptor? PrivateProof(
        GraphPrivateProofDeclaration? proof,
        GraphSelection? hostVersion,
        GraphSelection? hostIncarnation
    )
    {
        if (proof is null)
        {
            return null;
        }

        if (proof.TableName is null
            || proof is { Version: false, Incarnation: false })
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.PrivateProofIncomplete,
                "Private proof storage requires an explicit table and at least one proof component.");
        }

        if ((proof.Version && hostVersion is not null)
            || (proof.Incarnation && hostIncarnation is not null))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.PrivateProofConflict,
                "Host and private storage cannot own the same version or incarnation component.");
        }

        return new GraphPrivateProofDescriptor(proof.TableName, proof.Schema, proof.Version, proof.Incarnation);
    }

    /// <summary>Checks core simple-edge coordinates without assuming component order or column names.</summary>
    private static void ValidateOwnerKeyLayout(
        GraphBoundKey? key
    )
    {
        if (key is null
            || !key.CanonicalType.IsGenericType
            || key.CanonicalType.GetGenericTypeDefinition() != typeof(SimpleEdgeKey<>))
        {
            return;
        }

        if (key.CanonicalPaths.Count != key.Components.Count)
        {
            throw new GraphMappingException("The canonical owner component layout is incomplete.");
        }

        if (key.CanonicalPaths is [{ Count: 0 }])
        {
            return;
        }

        const string first = nameof(SimpleEdgeKey<>.First);
        const string second = nameof(SimpleEdgeKey<>.Second);
        const string kind = nameof(SimpleEdgeKey<>.Kind);

        if (key.CanonicalPaths.Count(path => path is [kind]) != 1
            || !key.CanonicalPaths.Any(path => path.Count > 0 && path[0] == first)
            || !key.CanonicalPaths.Any(path => path.Count > 0 && path[0] == second)
            || key.CanonicalPaths.Any(path => path.Count == 0
                || (path[0] != first && path[0] != second && path is not [kind])))
        {
            throw new GraphMappingException(
                "A simple edge owner requires declared First, Second, and one root Kind component.");
        }
    }

    private static void Key(
        GraphBoundKey? key,
        Type expected,
        string role
    )
    {
        if (key is null)
        {
            throw new GraphMappingException($"The {role} role is required.");
        }

        var native = key.BindingKind is GraphEndpointBindingKind.PrincipalJoin
            ? key.DependentForeignKey ?? []
            : key.Properties;

        switch (InspectCanonicalKey(
            key.CanonicalType,
            expected,
            key.Components.Count,
            native,
            static property => property.IsNullable))
        {
            case CanonicalKeyIssue.None:
                // WHY: A valid canonical tuple still needs the selection-coercion check below.
                break;
            case CanonicalKeyIssue.Shape:
                Canonical($"The {role} role differs from its canonical access-key type.");
                break;
            case CanonicalKeyIssue.NullableNativeComponent:
                Canonical($"The {role} role cannot contain a nullable native component.");
                break;
            default:
                // WHY: InspectCanonicalKey owns this closed outcome set; new outcomes need an explicit mapping rule.
                throw new InvalidOperationException("Canonical key inspection returned an unknown outcome.");
        }

        if (key.Selection is GraphPropertySelection selection
            && (key.Properties.Count != 1 || key.Properties[0].ClrType != selection.ValueType))
        {
            Canonical($"The {role} role must use the actual mapped CLR type without a coercion.");
        }
    }

    private static void ValidateWindow(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        var window = source.Declaration.Window!;
        var count = (window.NodeKey is null
                ? 0
                : 1)
            + (window.EdgeKey is null
                ? 0
                : 1)
            + (window.RuleKey is null
                ? 0
                : 1);

        if (count != 1
            || window.Start is null
            || window.End is null
            || source.Owner is null)
        {
            throw new GraphMappingException(
                "An interval row requires one complete owner role and both boundary roles.");
        }

        var expected = source.Owner.Kind switch
        {
            GraphSourceKind.Node or GraphSourceKind.HostNode => definition.NodeKeyType,
            GraphSourceKind.Edge => definition.EdgeKeyType,
            GraphSourceKind.Recurrence => source.Owner.Declaration.Recurrence?.RuleKey?.ValueType,
            _ => null,
        };

        var actual = source.Owner.Kind switch
        {
            GraphSourceKind.Node or GraphSourceKind.HostNode => window.NodeKey,
            GraphSourceKind.Edge => window.EdgeKey,
            GraphSourceKind.Recurrence => window.RuleKey,
            _ => null,
        };

        ValidateOwner(source, actual, expected);
    }

    private static void ValidateRecurrence(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        var recurrence = source.Declaration.Recurrence!;

        if (recurrence.Read is null
            || recurrence.RuleKey is null
            || source.Owner is null
            || recurrence.NodeKey is null == recurrence.EdgeKey is null)
        {
            throw new GraphMappingException(
                "A recurrence requires its structured read, rule identity, and one owner identity.");
        }

        ValidateOwner(
            source,
            source.Owner.Kind is GraphSourceKind.Edge
                ? recurrence.EdgeKey
                : recurrence.NodeKey,
            source.Owner.Kind is GraphSourceKind.Edge
                ? definition.EdgeKeyType
                : definition.NodeKeyType);

        var rule = source.Roles.Single(role => role.Kind is GraphRoleKind.RecurrenceRuleKey);

        if (rule.Properties.Any(property => property.IsNullable))
        {
            Canonical("A recurrence identity cannot contain nullable native components.");
        }

        if (recurrence.ClearDeleteRow
            && recurrence.ClearAssignments.Count != 0)
        {
            throw new GraphMappingException("A recurrence clear action cannot both delete and update the row.");
        }

        if (recurrence.ClearDeleteRow
            && definition.Sources.Any(other => other.EntityType == source.EntityType
                && other.Kind is GraphSourceKind.Edge
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Instance))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.ProtectedWrite,
                "Clearing an embedded recurrence cannot delete its authoritative graph row.");
        }
    }

    private static void ValidateSection(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        var section = source.Declaration.DurationSection!;

        if (source.Owner?.Kind is not GraphSourceKind.Edge
            || section.EdgeKey is null
            || section.Start is null
            || section.End is null
            || section.Kind is null
            || section.BaseDuration is null)
        {
            throw new GraphMappingException(
                "A duration section requires an edge owner, bounds, kind, and base duration.");
        }

        ValidateOwner(source, section.EdgeKey, definition.EdgeKeyType);
        var linear = (section.Origin is null
                ? 0
                : 1)
            + (section.ChangeTicks is null
                ? 0
                : 1)
            + (section.ElapsedTicks is null
                ? 0
                : 1);

        if (linear is not (0 or 3))
        {
            throw new GraphMappingException(
                "Linear duration roles must supply the origin and both exact rate components.");
        }
    }

    private static void ValidateOwner(
        GraphBoundSource source,
        GraphSelection? owner,
        Type? expected
    )
    {
        if (owner is null
            || expected is null
            || owner.ValueType != expected)
        {
            Canonical("A feature row must use its enclosing owner's complete canonical key type.");
        }

        var role = source.Roles.Single(item => item.Kind is GraphRoleKind.WindowNodeOwner
            or GraphRoleKind.WindowEdgeOwner
            or GraphRoleKind.WindowRuleOwner
            or GraphRoleKind.RecurrenceNodeOwner
            or GraphRoleKind.RecurrenceEdgeOwner
            or GraphRoleKind.DurationEdgeOwner);

        if (role.Properties.Any(property => property.IsNullable))
        {
            Canonical("A feature owner identity cannot contain nullable native components.");
        }
    }

    internal static void ValidateValidity(
        GraphValidityDeclaration validity
    )
    {
        if (validity.IsMultiple)
        {
            if (validity.Start is not null
                || validity.End is not null
                || validity.Presence is not null
                || validity.Windows.Count + validity.Recurrences.Count == 0)
            {
                throw new GraphMappingException(
                    "Multiple availability requires explicit row sources and no single-interval roles.");
            }
        }
        else if (validity.Start is null
            || validity.End is null
            || validity.Windows.Count != 0
            || validity.Recurrences.Count != 0)
        {
            throw new GraphMappingException(
                "Single availability requires both boundaries; row sources require MultipleIntervals.");
        }
    }

    internal static void ValidateCost(
        GraphCostDeclaration cost
    )
    {
        if (cost.Read is null == cost.Constant is null
            || (cost.CostType != typeof(long) && cost.CostType != typeof(decimal)))
        {
            throw new GraphMappingException("A cost role requires one explicit long or decimal read or constant.");
        }

        // WHY: Reuse the declaration layer's shared core-backed sign check after type erasure.
        if (cost.Constant?.UntypedValue is long integer)
        {
            GraphCostConstant.Validate(integer, cost.IsSigned);
        }
        else if (cost.Constant?.UntypedValue is decimal number)
        {
            GraphCostConstant.Validate(number, cost.IsSigned);
        }
    }

    internal static void ValidateDuration(
        GraphDurationDeclaration duration
    )
    {
        var complete = duration.Form switch
        {
            GraphDurationForm.Constant => duration.Constant is not null
                && duration.Read is null
                && duration.Segments.Count == 0,
            GraphDurationForm.Edge => duration.Read is not null
                && duration.Constant is null
                && duration.Segments.Count == 0,
            GraphDurationForm.Segments => duration.Segments.Count != 0
                && duration.Constant is null
                && duration.Read is null
                && duration.Write is null,
            _ => false,
        };

        if (!complete)
        {
            throw new GraphMappingException(
                "A duration role must select one complete constant, edge, or section form.");
        }

        if (duration.Constant is { } constant)
        {
            _ = GraphDurationArithmetic.ConstantTicks(constant);
        }
    }

    internal static IConventionNavigation? ValidateProjection(
        GraphBoundSource source,
        GraphEntityProjectionDeclaration projection
    )
    {
        var body = GraphModelCompiler.StripConvert(projection.Expression.Body);

        if (body == projection.Expression.Parameters[0]
            && projection.EntityType == source.EntityType.ClrType)
        {
            return null;
        }

        if (body is not MemberExpression member
            || member.Expression != projection.Expression.Parameters[0]
            || source.EntityType.FindNavigation(member.Member.Name) is not { IsCollection: false } navigation
            || navigation.TargetEntityType.ClrType != projection.EntityType)
        {
            throw new GraphMappingException(
                "A host projection must select the source entity or an existing reference navigation.");
        }

        if (navigation is { IsOnDependent: false, ForeignKey.IsUnique: false })
        {
            throw new GraphMappingException("An entity projection cannot select a collection relationship.");
        }

        // WHY: Host data projection does not create graph participation. Even a host entity
        // participating in another graph keeps its existing FK and ordinary EF query filters.
        return navigation;
    }

    internal static HashSet<IConventionProperty> ControlledProperties(
        GraphBoundSource source
    )
    {
        var result = new HashSet<IConventionProperty>();

        foreach (var key in new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey })
        {
            if (key is not null)
            {
                result.UnionWith(key.Properties);
            }
        }

        if (source.EdgeKind is not null)
        {
            result.Add(source.EdgeKind);
        }

        foreach (var role in source.Roles.Where(role => role.Kind is GraphRoleKind.Version
            or GraphRoleKind.Incarnation
            or GraphRoleKind.WindowNodeOwner
            or GraphRoleKind.WindowEdgeOwner
            or GraphRoleKind.WindowRuleOwner
            or GraphRoleKind.RecurrenceNodeOwner
            or GraphRoleKind.RecurrenceEdgeOwner
            or GraphRoleKind.RecurrenceRuleKey
            or GraphRoleKind.DurationEdgeOwner))
        {
            result.UnionWith(role.Properties);
        }

        return result;
    }

    internal static bool HasDefault(
        IReadOnlyProperty property
    ) => property.FindAnnotation("Relational:DefaultValue") is not null
        || property.GetDefaultValueSql() is not null
        || property.GetComputedColumnSql() is not null;

    private static void ValidateOwnedRow(
        GraphBoundSource source
    )
    {
        var supplied = SuppliedCreationProperties(source);

        foreach (var property in source.EntityType.GetProperties())
        {
            if (property is { IsNullable: false, ValueGenerated: ValueGenerated.Never }
                && !HasDefault(property)
                && !supplied.Contains(property))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.RequiredValueMissing,
                    $"Owned source '{source.EntityType.Name}' cannot supply required property '{property.Name}'.");
            }
        }
    }

    /// <summary>Counts selected write destinations, never dependencies merely read by filters or projections.</summary>
    internal static HashSet<IConventionProperty> SuppliedCreationProperties(
        GraphBoundSource source
    )
    {
        var result = ControlledProperties(source);

        foreach (var role in source.Roles.Where(role => role.Kind is GraphRoleKind.DataAssignment
            or GraphRoleKind.ValidityStart
            or GraphRoleKind.ValidityEnd
            or GraphRoleKind.ValidityPresence
            or GraphRoleKind.DurationStart
            or GraphRoleKind.DurationEnd
            or GraphRoleKind.DurationKind
            or GraphRoleKind.DurationBase
            or GraphRoleKind.DurationOrigin
            or GraphRoleKind.DurationChange
            or GraphRoleKind.DurationElapsed))
        {
            result.UnionWith(role.Properties);
        }

        return result;
    }

    internal static void ValidateCapture(
        object? value
    )
    {
        if (value is LambdaExpression expression)
        {
            new CaptureVisitor()
                .Visit(expression);

            return;
        }

        ValidateCapturedValue(value, new HashSet<object>(ReferenceEqualityComparer.Instance));
    }

    /// <summary>Checks selected mapping expressions before converter or comparer callbacks are invoked.</summary>
    /// <param name="property">The actual mapped property selected by a graph role.</param>
    /// <param name="mapping">
    /// The optional effective mapping, including provider callbacks absent from explicit property configuration.
    /// </param>
    /// <remarks>Inspects captures without invoking callbacks or captured property getters.</remarks>
    internal static void ValidateSelectedMapping(
        IReadOnlyProperty property,
        CoreTypeMapping? mapping = null
    )
    {
        foreach (var converter in new[] { property.GetValueConverter(), mapping?.Converter }.OfType<ValueConverter>())
        {
            ValidateSelectedConverter(converter);
        }

        foreach (var comparer in new[]
            {
                property.GetValueComparer(),
                property.GetKeyValueComparer(),
                property.GetProviderValueComparer(),
                mapping?.Comparer,
                mapping?.KeyComparer,
                mapping?.ProviderValueComparer,
            }.OfType<ValueComparer>())
        {
            ValidateCapture(comparer.EqualsExpression);
            ValidateCapture(comparer.HashCodeExpression);
            ValidateCapture(comparer.SnapshotExpression);
        }
    }

    internal static void ValidateSelectedConverter(
        ValueConverter converter
    )
    {
        ValidateCapture(converter.ConvertToProviderExpression);
        ValidateCapture(converter.ConvertFromProviderExpression);
    }

    private static void ValidateCapturedValue(
        object? value,
        HashSet<object> visited
    )
    {
        // WHY: Legal capture graphs can be deep or cyclic. A worklist keeps their depth off the call
        // stack while reference identity avoids invoking Host equality and hash-code callbacks.
        var pending = new Stack<(object? Value, IEnumerator? Elements)>();
        pending.Push((value, null));

        while (pending.TryPop(out var entry))
        {
            if (entry.Elements is { } elements)
            {
                if (elements.MoveNext())
                {
                    pending.Push(entry);
                    pending.Push((elements.Current, null));
                }

                continue;
            }

            value = entry.Value;

            if (value is null)
            {
                continue;
            }

            var runtimeType = value.GetType();

            if (value is string or Type
                || runtimeType.IsPrimitive
                || runtimeType.IsEnum
                || value is DateTime or DateTimeOffset or TimeSpan or decimal or Guid)
            {
                continue;
            }

            if (value is DbContext
                or GraphAccess
                or IServiceProvider
                or ModelBuilder
                or IReadOnlyAnnotatable
                or IConventionModelBuilder
                or EntityTypeBuilder
                or PropertyBuilder
                or GraphDefinitionDeclaration
                or GraphSourceDeclaration
                or DbConnection
                or DbTransaction)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.ContextCapture,
                    "A graph binding cannot capture contexts, builders, model metadata, services, or connections.");
            }

            if (!visited.Add(value))
            {
                continue;
            }

            if (value is Delegate callback)
            {
                foreach (var invocation in callback.GetInvocationList())
                {
                    pending.Push((invocation.Target, null));
                }

                continue;
            }

            if (value is Array array)
            {
                // WHY: A framework array enumerator preserves arbitrary rank/lower bounds while
                // retaining one position, rather than stacking every element of a wide capture.
                pending.Push((null, array.GetEnumerator()));

                continue;
            }

            // WHY: Read managed fields only. Host getters would execute user code, and reflecting a
            // pointer field creates a fresh Pointer wrapper whose own pointer field repeats forever.
            // Unmanaged pointers cannot contain a managed reference; boxed structs still require traversal.
            for (var type = runtimeType; type is not null; type = type.BaseType)
            {
                foreach (var field in type.GetFields(
                    BindingFlags.Instance
                    | BindingFlags.Public
                    | BindingFlags.NonPublic
                    | BindingFlags.DeclaredOnly))
                {
                    if (field.FieldType.IsPointer
                        || field.FieldType.IsFunctionPointer)
                    {
                        continue;
                    }

                    pending.Push((field.GetValue(value), null));
                }
            }
        }
    }

    [DoesNotReturn]
    private static void Canonical(
        string message
    ) => throw new GraphMappingException(GraphMappingFailureReason.CanonicalKeyTypeMismatch, message);

    /// <summary>Identifies the shared canonical tuple rule without prescribing frontend error wording.</summary>
    internal enum CanonicalKeyIssue
    {
        /// <summary>The canonical type and complete native tuple satisfy the shared rules.</summary>
        None,

        /// <summary>The canonical type differs or the component/native tuple is empty.</summary>
        Shape,

        /// <summary>A component of the native identity tuple permits null.</summary>
        NullableNativeComponent,
    }

    private sealed class CaptureVisitor : ExpressionVisitor
    {
        protected override Expression VisitConstant(
            ConstantExpression node
        )
        {
            ValidateCapturedValue(node.Value, new HashSet<object>(ReferenceEqualityComparer.Instance));

            return node;
        }
    }
}
