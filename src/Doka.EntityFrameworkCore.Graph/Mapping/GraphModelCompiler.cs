namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds declared roles, delegates schema work, and captures immutable model descriptions.</summary>
internal static partial class GraphModelCompiler
{
    internal static IReadOnlyList<GraphBoundDefinition> Bind(
        IConventionModel model,
        IReadOnlyList<GraphDefinitionDeclaration> declarations
    )
    {
        var result = new List<GraphBoundDefinition>(declarations.Count);

        foreach (var declaration in declarations.OrderBy(item => item.AccessType.FullName, StringComparer.Ordinal))
        {
            var types = GraphModelValidator.AccessKeys(declaration.AccessType);
            List<GraphBoundSource> sources = [];

            // WHY: Create sources in the explicit kind and identity order before binding relationships between them.
            // ReSharper disable once LoopCanBeConvertedToQuery
            foreach (var source in declaration
                .Sources
                .OrderBy(item => item.Kind)
                .ThenBy(item => item.Identity, StringComparer.Ordinal))
            {
                sources.Add(CreateSource(model, source, source.Kind + ":" + source.Identity, null));
            }

            // WHY: Keep ordered index access to bind source and witness metadata in its stored order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
            {
                var source = sources[sourceIndex];

                source.GraphKey = BindKey(source, source.Declaration.GraphKey);

                if (source.Declaration.Node is { } node)
                {
                    source.Key = BindKey(source, node.Key);
                }
            }

            var definition = new GraphBoundDefinition(
                declaration,
                types.GraphKey,
                types.NodeKey,
                types.EdgeKey,
                sources.AsReadOnly(),
                GraphModelValidator.PrivateProof(declaration.PrivateInstanceProofs, null, null));

            // WHY: Navigation endpoints need the already qualified node component order, not a
            // guessed primary-key order or an independently serialized CLR key.
            foreach (var source in sources.ToArray())
            {
                BindSource(model, definition, source, sources);
            }

            definition.HostReadProofs = BindHostReadProofs(model, definition);
            NormalizeCanonicalFamilies(definition);
            definition.NodeIndexes = BindNodeIndexes(definition);
            GraphModelValidator.Validate(definition);
            definition.Adjacency = GraphAdjacencyModelConvention.Bind(definition);
            result.Add(definition);
        }

        if (result
                .Select(item => item.Identity)
                .Distinct(StringComparer.Ordinal)
                .Count()
            != result.Count)
        {
            throw new GraphMappingException("Graph definition identities must be unique in the actual model.");
        }

        return result.AsReadOnly();
    }

    internal static void Reconcile(
        IConventionModel model,
        IReadOnlyList<IGraphProviderModelPolicy> policies,
        ITypeMappingSource typeMappingSource
    )
    {
        var definitions = Bind(model, GraphDeclarationStore.Get((IMutableModel)model));

        GraphWorksetModelConvention.Apply(model, definitions, typeMappingSource);
        GraphAdjacencyModelConvention.Apply(model, definitions, Policy(policies));
        GraphNodeIndexModelConvention.Apply(model, definitions, typeMappingSource);

        // WHY: Keep ordered index access to reconcile native keys and foreign keys in plan order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            var policy = Policy(policies);

            if (policy is null)
            {
                continue;
            }

            policy.Qualify(definition);
            GraphWorksetModelConvention.ApplyLiteralCarriers(model, definition, typeMappingSource);
            var plan = GraphIndexPlanner.Plan(definition, policy, definitions);
            GraphConstraintReconciler.Reconcile(plan);
            GraphIndexReconciler.Reconcile(plan);

            if (definition.Adjacency is { } adjacency)
            {
                GraphAdjacencyModelConvention.Seal(adjacency);
            }
        }
    }

    private static IGraphProviderModelPolicy? Policy(
        IReadOnlyList<IGraphProviderModelPolicy> policies
    ) => policies.Count switch
    {
        0 => null,
        1 => policies[0],
        _ => throw new GraphMappingException("One graph model cannot use multiple native model policies."),
    };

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

            GraphBoundSource Resolve(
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

            var candidates = declaration
                .Dependencies
                .Select(dependency =>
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
                })
                .OrderBy(dependency => dependency.EntityType.Name, StringComparer.Ordinal)
                .ToArray();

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

            proofs.Add(
                new GraphBoundHostReadProof(
                    declaration,
                    declaration.Owner is { } owner
                        ? Resolve(owner)
                        : null,
                    Array.AsReadOnly(
                        declaration
                            .Sources
                            .Select(Resolve)
                            .OrderBy(
                                source => source.Path,
                                StringComparer.Ordinal)

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            .ToArray()),
                    dependencies.AsReadOnly()));
        }

        return proofs.AsReadOnly();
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

    private static GraphBoundSource CreateSource(
        IConventionModel model,
        GraphSourceDeclaration declaration,
        string path,
        GraphBoundSource? owner
    )
    {
        // WHY: A CLR type alone cannot identify a named shared root. Never select one by enumeration order.
        var entity = (declaration.EntityTypeName is { } name
                ? model.FindEntityType(name)
                : model.FindEntityType(declaration.EntityType))
            ?? throw new GraphMappingException(
                GraphMappingFailureReason.UnmappedProperty,
                $"Graph source '{declaration.EntityTypeName ?? declaration.EntityType.FullName}' must already be "
                + "mapped by the host; shared-type roots require their explicit EF entity name.");

        if (entity.ClrType != declaration.EntityType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.UnmappedProperty,
                $"Graph source '{entity.Name}' must have the exact selected CLR type '{declaration.EntityType}'.");
        }

        return new GraphBoundSource(declaration, entity, path, owner);
    }

    private static void BindValidity(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource owner,
        GraphValidityDeclaration? validity,
        List<GraphBoundSource> sources
    )
    {
        if (validity is null)
        {
            return;
        }

        GraphModelValidator.ValidateValidity(validity);
        AddSelection(owner, GraphRoleKind.ValidityStart, validity.Start);
        AddSelection(owner, GraphRoleKind.ValidityEnd, validity.End);
        AddSelection(owner, GraphRoleKind.ValidityPresence, validity.Presence);

        if (validity.IsMultiple)
        {
            owner.Roles.Add(new GraphBoundRole(GraphRoleKind.ValidityPresence, [], Flags: GraphRoleFlags.Multiple));
        }

        BindChildren(model, definition, owner, validity.Windows, "windows", sources);
        BindChildren(model, definition, owner, validity.Recurrences, "recurrences", sources);
    }

    private static void BindChildren(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource owner,
        IReadOnlyList<GraphSourceDeclaration> children,
        string feature,
        List<GraphBoundSource> sources
    )
    {
        foreach (var child in children.OrderBy(item => item.Identity, StringComparer.Ordinal))
        {
            var source = CreateSource(
                model,
                child,
                owner.Path + "/" + feature + ":" + child.Identity,
                owner);

            sources.Add(source);
            BindSource(model, definition, source, sources);
        }
    }

    private static IConventionProperty BindProperty(
        GraphBoundSource source,
        GraphPropertySelection selection
    ) => BindProperty(source.EntityType, selection);

    private static IConventionProperty BindProperty(
        IConventionEntityType entity,
        GraphPropertySelection selection
    )
    {
        if (selection.EntityType != entity.ClrType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.UnmappedProperty,
                "A selected graph property belongs to a different mapped source.");
        }

        var body = StripConvert(selection.Expression?.Body);
        var property = (selection.PropertyName, body) switch
        {
            ({ } name, _) => entity.FindProperty(name),
            (null, MemberExpression member) when member.Expression == selection.Expression?.Parameters[0]
                => entity
                    .GetProperties()
                    .FirstOrDefault(item => item.PropertyInfo == member.Member
                        || item.FieldInfo == member.Member)
                ?? entity.FindProperty(member.Member.Name),
            (null, MethodCallExpression call) when call.Method.DeclaringType == typeof(EF)
                && call.Method.Name == nameof(EF.Property)
                && call.Arguments.Count == 2
                && GraphExpressionProperties.IsSourceParameter(call.Arguments[0], selection.Expression?.Parameters[0])
                && call.Arguments[1] is ConstantExpression { Value: string propertyName }
                => entity.FindProperty(propertyName),
            _ => null,
        };

        if (property is null)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.UnmappedProperty,
                $"The graph role must select one existing mapped property of '{entity.Name}'.");
        }

        if (property.ClrType != selection.ValueType
            && Nullable.GetUnderlyingType(selection.ValueType) != property.ClrType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                $"Property '{entity.Name}.{property.Name}' has a different mapped CLR value type.");
        }

        GraphModelValidator.ValidateSelectedMapping(property);

        return property;
    }

    private static GraphBoundKey? BindKey(
        GraphBoundSource source,
        GraphSelection? selection
    ) => BindKey(source.EntityType, selection);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private static GraphBoundKey? BindKey(
        IConventionEntityType entity,
        GraphSelection? selection
    )
    {
        if (selection is null)
        {
            return null;
        }

        if (selection is GraphPropertySelection propertySelection)
        {
            var property = BindProperty(entity, propertySelection);
            var parameter = Expression.Parameter(entity.ClrType, "row");
            var read = propertySelection.Expression
                ?? Expression.Lambda(
                    Expression.Call(
                        typeof(EF),
                        nameof(EF.Property),
                        [property.ClrType],
                        parameter,
                        Expression.Constant(property.Name)),
                    parameter);

            return new GraphBoundKey(
                selection.ValueType,
                Array.AsReadOnly([property]),
                Array.AsReadOnly(new IReadOnlyList<string>[] { Array.Empty<string>() }),
                selection,
                Read: read);
        }

        if (selection is GraphComponentSelection components)
        {
            var properties = components
                .Components
                .OfType<GraphPropertySelection>()
                .Select(component => BindProperty(entity, component))
                .ToArray();

            if (properties
                    .Distinct()
                    .Count()
                != properties.Length)
            {
                throw new GraphMappingException("A graph identity cannot repeat the same native component.");
            }

            var paths = GraphKeyExpressionShape.ComponentPaths(components.Split.Body);
            var reads = components
                .Components
                .Select(component => component is GraphLiteralSelection literal
                    ? Expression.Constant(literal.Literal.Value, literal.ValueType)
                    : ((GraphPropertySelection)component).Expression!.Body)
                .ToArray();

            var body = new GraphComponentSubstitution(components.Compose.Parameters[0], paths, reads)
                .Visit(components.Compose.Body)!;

            var leaves = GraphKeyExpressionShape.Projection(components.Split.Body, components.Split.Parameters[0]);
            var canonicalPaths = leaves
                .Select(leaf => CanonicalMemberPath(leaf, components.Split.Parameters[0])
                    ?? throw new GraphMappingException("A canonical component must use its declared key parameter."))
                .ToArray();

            var physicalIndex = 0;
            var boundComponents = components
                .Components
                .Select((component, index) =>
                    new GraphBoundKeyComponent(
                        index,
                        canonicalPaths[index],
                        component.ValueType,
                        component is GraphLiteralSelection
                            ? null
                            : properties[physicalIndex++],
                        (component as GraphLiteralSelection)?.Literal))
                .ToArray();

            var input = Expression.Parameter(typeof(object[]), "components");
            var arguments = leaves
                .Select((leaf, index) => (Expression)Expression.Convert(
                    Expression.ArrayIndex(input, Expression.Constant(index)),
                    leaf.Type))
                .ToArray();

            var compose = new GraphComponentSubstitution(components.Compose.Parameters[0], paths, arguments)
                .Visit(components.Compose.Body)!;

            // WHY: Only boundary input decomposition uses a temporary leaf array. The row read
            // inlines native members directly into canonical construction, with no per-row array
            // or boxing. Anonymous TParts never needs activation in a generated model.
            return new GraphBoundKey(
                selection.ValueType,
                Array.AsReadOnly(properties),
                Array.AsReadOnly(canonicalPaths),
                selection,
                Read: Expression.Lambda(body, components.Parts.Parameters),
                Split: Expression.Lambda(
                    Expression.NewArrayInit(
                        typeof(object),
                        leaves.Select(leaf => Expression.Convert(leaf, typeof(object)))),
                    components.Split.Parameters),
                Compose: Expression.Lambda(compose, input),
                CanonicalComponents: Array.AsReadOnly(boundComponents));
        }

        throw new GraphMappingException("This role requires a mapped value or explicit component selection.");
    }

    private static GraphBoundKey? BindEndpoint(
        GraphBoundDefinition definition,
        GraphBoundSource source,
        GraphSelection? selection
    )
    {
        if (selection is not GraphNavigationEndpointSelection reference)
        {
            return BindKey(source, selection);
        }

        var body = StripConvert(reference.Navigation.Body);
        var navigation = body is MemberExpression member && member.Expression == reference.Navigation.Parameters[0]
            ? source.EntityType.FindNavigation(member.Member.Name)
            : null;

        if (navigation is null
            || !navigation.IsOnDependent
            || navigation.IsCollection
            || navigation.TargetEntityType.ClrType != reference.TargetEntityType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.EndpointIdentityMismatch,
                "An endpoint reference must select an existing dependent-to-principal node navigation.");
        }

        var nodes = definition
            .Sources
            .Where(item => item.EntityType == navigation.TargetEntityType
                && item.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .ToArray();

        if (nodes.Length != 1
            || nodes[0].Key is not { } nodeKey)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.EndpointIdentityMismatch,
                "An endpoint navigation must identify one declared node population with a complete key.");
        }

        if (nodeKey.CanonicalType != definition.NodeKeyType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                "The endpoint node declaration differs from its canonical access-key type.");
        }

        var foreignKey = navigation.ForeignKey;

        ValidateEndpointScope(definition, source, nodes[0], foreignKey);

        List<IConventionProperty> properties = [];
        var direct = true;

        // WHY: Keep ordered index access to preserve the existing endpoint-coordinate binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < nodeKey.Properties.Count; componentIndex++)
        {
            var component = nodeKey.Properties[componentIndex];

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            var position = Array.IndexOf(foreignKey.PrincipalKey.Properties.ToArray(), component);

            if (position < 0)
            {
                direct = false;
                break;
            }

            properties.Add(foreignKey.Properties[position]);
        }

        LambdaExpression? read = null;

        if (nodeKey.Read is { } canonicalRead)
        {
            var canonicalBody = direct
                ? new GraphDirectEndpointRead(
                        nodes[0].EntityType,
                        canonicalRead.Parameters[0],
                        reference.Navigation.Parameters[0],
                        nodeKey.Properties,
                        properties)
                    .Visit(canonicalRead.Body)
                : new GraphParameterSubstitution(canonicalRead.Parameters[0], reference.Navigation.Body)
                    .Visit(canonicalRead.Body);

            read = Expression.Lambda(canonicalBody, reference.Navigation.Parameters);
        }

        if (!direct)
        {
            var scope = source.GraphKey?.Properties;
            properties = foreignKey
                .Properties
                .Where(property => scope is null || !scope.Contains(property))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToList();
        }

        return new GraphBoundKey(
            nodeKey.CanonicalType,
            properties.AsReadOnly(),
            nodeKey.CanonicalPaths,
            reference,
            navigation,
            navigation.TargetEntityType,
            read,
            nodeKey.Split,
            nodeKey.Compose,
            direct
                ? GraphEndpointBindingKind.Direct
                : GraphEndpointBindingKind.PrincipalJoin,

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(foreignKey.Properties.ToArray()),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(foreignKey.PrincipalKey.Properties.ToArray()),

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            Array.AsReadOnly(nodeKey.Properties.ToArray()),
            nodes[0],
            Array.AsReadOnly(
                nodeKey
                    .Components
                    .Select(component => component with
                    {
                        Property = direct && component.Property is { } property

                            // WHY: Keep this eager materialization explicit instead of using a spread.
                            // ReSharper disable once UseCollectionExpression
                            ? properties[Array.IndexOf(nodeKey.Properties.ToArray(), property)]
                            : component.Property,
                    })

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray()));
    }

    /// <summary>Checks that an existing endpoint navigation preserves every declared graph coordinate.</summary>
    private static void ValidateEndpointScope(
        GraphBoundDefinition definition,
        GraphBoundSource source,
        GraphBoundSource principal,
        IConventionForeignKey foreignKey
    )
    {
        if (principal.GraphKey is { } principalScope
            && source.GraphKey is { } dependentScope)
        {
            if (principalScope.CanonicalType != definition.GraphKeyType
                || dependentScope.CanonicalType != definition.GraphKeyType
                || principalScope.Components.Count != dependentScope.Components.Count)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                    "The endpoint context declaration differs from its canonical access-key type.");
            }

            // WHY: Keep ordered index access to preserve the existing endpoint-coordinate binding order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < principalScope.Components.Count; index++)
            {
                var component = principalScope.Components[index];
                var local = dependentScope.Components.SingleOrDefault(candidate =>
                        candidate.Path.SequenceEqual(component.Path))
                    ?? throw new GraphMappingException(
                        GraphMappingFailureReason.EndpointIdentityMismatch,
                        "The endpoint graph scope omits a declared canonical coordinate.");

                if (component.Literal is { } fixedScope
                    && local.Literal is { } localScope
                    && fixedScope != localScope)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.EndpointIdentityMismatch,
                        "The endpoint navigation selects a different fixed canonical graph coordinate.");
                }

                if (component.Property is not { } principalProperty)
                {
                    continue;
                }

                var position = Array.IndexOf(

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    foreignKey.PrincipalKey.Properties.ToArray(),
                    principalProperty);

                // WHY: An existing global principal key may omit graph scope; the schema pass
                // adds the complete scoped FK. A declared scope component pointing elsewhere
                // cannot be repaired by retaining an incorrectly bound navigation.
                if (position >= 0
                    && foreignKey.Properties[position] != local.Property)
                {
                    throw new GraphMappingException(
                        GraphMappingFailureReason.EndpointIdentityMismatch,
                        "The endpoint navigation FK selects a different declared graph context.");
                }
            }
        }
    }

    private static void AddSelection(
        GraphBoundSource source,
        GraphRoleKind kind,
        GraphSelection? selection,
        string? name = null,
        Type? valueType = null,
        GraphBoundSource? related = null
    )
    {
        if (selection is not null)
        {
            var key = BindKey(source, selection)!;
            source.Roles.Add(
                new GraphBoundRole(
                    kind,
                    key.Properties,
                    name,
                    key.Read,
                    related,
                    valueType ?? selection.ValueType,
                    KeyBinding: IsCanonicalRole(kind)
                        ? key
                        : null));
        }
    }

    private static void AddExpression(
        GraphBoundSource source,
        GraphRoleKind kind,
        LambdaExpression? expression,
        Type returnType,
        string? name = null,
        Type? valueType = null,
        GraphRoleFlags flags = GraphRoleFlags.None
    )
    {
        if (expression is null)
        {
            return;
        }

        if (expression.Parameters.Count != 1
            || expression.Parameters[0].Type != source.EntityType.ClrType
            || expression.ReturnType != returnType)
        {
            throw new GraphMappingException(
                $"Graph role '{kind}' requires source '{source.EntityType.ClrType}' and result '{returnType}'.");
        }

        GraphModelValidator.ValidateCapture(expression);
        var properties = new GraphExpressionProperties(source.EntityType, expression.Parameters[0]);
        properties.Visit(expression.Body);
        source.Roles.Add(
            new GraphBoundRole(
                kind,
                properties
                    .Properties
                    .Cast<IConventionProperty>()
                    .ToArray(),
                name,
                expression,
                ValueType: valueType ?? returnType,
                Flags: flags));
    }

    private static GraphConstantValue? Constant(
        GraphConstantDeclaration? constant
    )
    {
        if (constant is null)
        {
            return null;
        }

        GraphModelValidator.ValidateCapture(constant.UntypedValue);

        return new GraphConstantValue(constant.ValueType, constant.UntypedValue);
    }

    internal static Expression? StripConvert(
        Expression? expression
    )
    {
        while (expression is UnaryExpression
            {
                NodeType: ExpressionType.Convert or ExpressionType.ConvertChecked,
            } unary)
        {
            expression = unary.Operand;
        }

        return expression;
    }

    private static bool IsCanonicalRole(
        GraphRoleKind kind
    ) => kind is GraphRoleKind.WindowNodeOwner
        or GraphRoleKind.WindowEdgeOwner
        or GraphRoleKind.WindowRuleOwner
        or GraphRoleKind.RecurrenceNodeOwner
        or GraphRoleKind.RecurrenceEdgeOwner
        or GraphRoleKind.RecurrenceRuleKey
        or GraphRoleKind.DurationEdgeOwner;

    /// <summary>Preserves declared canonical member coordinates without using physical column names as roles.</summary>
    private static ReadOnlyCollection<string>? CanonicalMemberPath(
        Expression expression,
        ParameterExpression parameter
    )
    {
        List<string> members = [];
        var root = expression;

        while (root is MemberExpression member)
        {
            members.Add(member.Member.Name);
            root = member.Expression;
        }

        if (root != parameter)
        {
            return null;
        }

        members.Reverse();

        return members.AsReadOnly();
    }
}
