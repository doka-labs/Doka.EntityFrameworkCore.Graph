namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds declared roles, delegates schema work, and captures immutable model descriptions.</summary>
internal static class GraphModelCompiler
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
            var sources = new List<GraphBoundSource>();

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

    /// <summary>Aligns equivalent declared permutations once, before any shared physical layout is chosen.</summary>
    private static void NormalizeCanonicalFamilies(
        GraphBoundDefinition definition
    )
    {
        var replacements = new Dictionary<GraphBoundKey, GraphBoundKey>(ReferenceEqualityComparer.Instance);
        Family(
            definition
                .Sources
                .Select(source => source.GraphKey)
                .Concat(
                    definition
                        .HostReadProofs
                        .SelectMany(proof => proof.Dependencies)
                        .Select(dependency => dependency.DomainKey)));

        Family(
            definition
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
                .Select(source => source.Key)
                .Concat(definition.Sources.SelectMany(source => new[] { source.SourceKey, source.TargetKey })));

        Family(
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

        Family(
            definition
                .Sources
                .Where(source => source.Kind is GraphSourceKind.Edge)
                .Select(source => source.Key),
            definition.Declaration.Adjacency is not null);

        foreach (var edge in definition.Sources.Where(source =>
            source.Kind is GraphSourceKind.Edge && source.Key is not null))
        {
            Family(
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
            Family(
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

        // WHY: Use indexed traversal of the source list to normalize source keys without changing source traversal
        // order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];

            source.GraphKey = Get(source.GraphKey);
            source.Key = Get(source.Key);
            source.SourceKey = Get(source.SourceKey);
            source.TargetKey = Get(source.TargetKey);

            for (var index = 0; index < source.Roles.Count; index++)
            {
                var role = source.Roles[index];

                if (Get(role.KeyBinding) is { } normalized)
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
            dependency.DomainKey = Get(dependency.DomainKey)!;
        }

        return;

        GraphBoundKey? Get(
            GraphBoundKey? key
        ) => key is null
            ? null
            : replacements.GetValueOrDefault(key, key);

        void Family(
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

                replacements[key] = new GraphBoundKey(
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

    internal static IReadOnlyList<GraphModelDescriptor> Capture(
        IConventionModel model,
        IReadOnlyList<IGraphProviderModelPolicy> policies,
        ITypeMappingSource typeMappingSource
    )
    {
        var descriptors = new List<GraphModelDescriptor>();
        var definitions = Bind(model, GraphDeclarationStore.Get((IMutableModel)model));
        GraphAdjacencyModelConvention.Apply(model, definitions, Policy(policies), false);

        // WHY: Keep ordered index access to capture native facts after each preceding definition is qualified.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            var policy = Policy(policies);

            var selectedProperties = GraphModelFactSelection.SelectedProperties(definition);

            // WHY: Use indexed traversal of the property list to capture native facts after each preceding definition
            // is qualified.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var propertyIndex = 0; propertyIndex < selectedProperties.Count; propertyIndex++)
            {
                var property = selectedProperties[propertyIndex];

                GraphModelValidator.ValidateSelectedMapping(
                    property,
                    typeMappingSource.FindMapping((IProperty)property));
            }

            policy?.Qualify(definition);
            var facts = policy?.Capture(definition);

            foreach (var dependency in definition
                .HostReadProofs
                .SelectMany(proof => proof.Dependencies)
                .Where(dependency => dependency.FixedDomain))
            {
                dependency.DomainKey.Components[0].NativeValue = facts?.FixedInstanceKey;
            }

            var obligations = policy is null
                ? Array.Empty<GraphSchemaIntegrityObligation>()
                : GraphIndexPlanner
                    .Plan(definition, policy, definitions)
                    .IntegrityObligations
                    .ToArray();

            var time = definition.Declaration.Time;
            var temporal = time is not null
                || definition.Sources.Any(source => source.Roles.Any(role => role.Kind is
                    GraphRoleKind.ValidityStart
                    or GraphRoleKind.ValidityPresence
                    or GraphRoleKind.RecurrenceRead
                    or GraphRoleKind.DurationRead
                    or GraphRoleKind.DurationConstant
                    or GraphRoleKind.MinimumTransfer));

            var converterExpression = time?.ValueConverter?.ConvertToProviderExpression;
            var symbolicConverter = converterExpression;

            if (definition.Adjacency is not null
                && time?.InputConverter is { } opaqueConverter)
            {
                var input = Expression.Parameter(typeof(DateTime), "time");
                symbolicConverter = Expression.Lambda<Func<DateTime, DateTime>>(
                    Expression.Invoke(Expression.Constant(opaqueConverter), input),
                    input);
            }

            var converter = time?.InputConverter ?? (converterExpression?.Compile());

            GraphModelValidator.ValidateCapture(converter);
            var timePolicy = temporal
                ? new GraphTimePolicy(
                    facts?.TimePrecision ?? GraphTimePrecision.Ticks,
                    time?.RejectPrecisionLoss is true
                        ? GraphTimePrecisionLoss.Reject
                        : GraphTimePrecisionLoss.Floor,
                    converter)
                : null;

            var descriptor = new GraphModelDescriptor(
                definition.AccessType,
                definition.Identity,
                new GraphRules(definition.Kind, definition.AllowSelfEdges, definition.IsMultigraph),
                definition.GraphKeyType,
                definition.NodeKeyType,
                definition.EdgeKeyType,
                definition.FixedInstanceKey,
                definition
                    .Sources
                    .Select(source => CaptureSource(source, facts, typeMappingSource, policy))
                    .ToArray(),
                definition.PrivateInstanceProofs,
                facts,
                timePolicy,
                symbolicConverter,
                time?.InputConverter is not null,
                obligations,
                CaptureAdjacency(definition.Adjacency, facts),
                definition
                    .HostReadProofs
                    .Select(proof => new GraphHostReadProofDescriptor(
                        proof.Declaration.Name,
                        proof.Declaration.DomainKeyType,
                        proof.Owner?.Path,
                        proof.Declaration.PrivateOwner,
                        proof
                            .Sources
                            .Select(source => source.Path)
                            .ToArray(),
                        proof
                            .Dependencies
                            .Select(dependency => new GraphHostReadDependencyDescriptor(
                                (IEntityType)dependency.EntityType,
                                CaptureKey(dependency.DomainKey, facts, true)!,
                                GraphModelFactSelection
                                    .PhysicalLocator(dependency.EntityType)
                                    .Select(property => CaptureProperty((IConventionProperty)property, facts))
                                    .ToArray(),
                                dependency
                                    .EntityType
                                    .GetProperties()
                                    .Select(property => CaptureProperty(property, facts))
                                    .ToArray()))
                            .ToArray()))
                    .ToArray());

            descriptor.Workset.ValidateAddresses(descriptor, typeMappingSource);
            descriptors.Add(descriptor);
        }

        return descriptors.AsReadOnly();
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
                        && entity?.ClrType == selected.EntityType)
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
                                || !Equals(constant.Value, fixedKey))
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
                if (!dependencies.Any(existing => existing.EntityType == candidate.EntityType
                    && GraphDeclarationMerge.Equivalent(existing.DomainKey.Read, candidate.DomainKey.Read)))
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
        object fixedKey,
        GraphNativeValueFacts? nativeValue = null
    )
    {
        var parameter = Expression.Parameter(entityType, "row");
        var literal = new GraphConstantValue(keyType, fixedKey);
        var component = new GraphBoundKeyComponent(0, Array.Empty<string>(), keyType, null, literal)
        {
            NativeValue = nativeValue,
        };

        return new GraphBoundKey(
            keyType,
            Array.Empty<IConventionProperty>(),
            new IReadOnlyList<string>[] { Array.Empty<string>() },
            Read: Expression.Lambda(Expression.Constant(fixedKey, keyType), parameter),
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

    private static void BindSource(
        IConventionModel model,
        GraphBoundDefinition definition,
        GraphBoundSource source,
        List<GraphBoundSource> sources
    )
    {
        source.GraphKey ??= BindKey(source, source.Declaration.GraphKey);
        source.PrivateProofs = GraphModelValidator.PrivateProof(
            source.Declaration.PrivateProofs,
            source.Declaration.Version,
            source.Declaration.Incarnation);

        AddSelection(source, GraphRoleKind.Version, source.Declaration.Version);
        AddSelection(source, GraphRoleKind.Incarnation, source.Declaration.Incarnation);

        // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var predicateIndex = 0; predicateIndex < source.Declaration.SourcePredicates.Count; predicateIndex++)
        {
            var predicate = source.Declaration.SourcePredicates[predicateIndex];

            AddExpression(source, GraphRoleKind.SourceFilter, predicate, typeof(bool));
        }

        if (source.Declaration.Node is { } node)
        {
            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var projectionIndex = 0; projectionIndex < node.Projections.Count; projectionIndex++)
            {
                var projection = node.Projections[projectionIndex];

                var navigation = GraphModelValidator.ValidateProjection(source, projection);
                AddExpression(
                    source,
                    GraphRoleKind.EntityProjection,
                    projection.Expression,
                    projection.EntityType,
                    projection.EntityType.FullName,
                    flags: projection.IsOptional
                        ? GraphRoleFlags.Optional
                        : 0);

                var role = source.Roles[^1];
                source.Roles[^1] = role with
                {
                    Navigation = navigation,
                    Properties = navigation is not null
                        ? Array.AsReadOnly(navigation.ForeignKey.Properties.ToArray())
                        : role.Properties,
                };

                if (projection.AppliesTo is { } appliesTo)
                {
                    AddExpression(
                        source,
                        GraphRoleKind.EntityProjection,
                        appliesTo,
                        typeof(bool),
                        projection.EntityType.FullName,
                        flags: GraphRoleFlags.ConditionalProjection);
                }
            }

            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var orderIndex = 0; orderIndex < node.Order.Count; orderIndex++)
            {
                var order = node.Order[orderIndex];

                source.Order.Add(new GraphBoundOrder(BindProperty(source, order.Selection), order.Descending));
            }

            if (source.Key is { } key)
            {
                // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var propertyIndex = 0; propertyIndex < key.Properties.Count; propertyIndex++)
                {
                    var property = key.Properties[propertyIndex];

                    if (!source.Order.Exists(order => order.Property == property))
                    {
                        source.Order.Add(new GraphBoundOrder(property, false));
                    }
                }
            }

            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var orderIndex = 0; orderIndex < source.Order.Count; orderIndex++)
            {
                var order = source.Order[orderIndex];

                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.DefaultOrder,
                        [order.Property],
                        Flags: order.Descending
                            ? GraphRoleFlags.Descending
                            : 0));
            }

            AddExpression(source, GraphRoleKind.MinimumTransfer, node.MinimumTransfer, typeof(TimeSpan));
            AddExpression(source, GraphRoleKind.MaximumWait, node.MaximumWait, typeof(TimeSpan?));
            BindValidity(model, definition, source, node.Validity, sources);
        }

        if (source.Declaration.Edge is { } edge)
        {
            source.SourceKey = BindEndpoint(definition, source, edge.Source);
            source.TargetKey = BindEndpoint(definition, source, edge.Target);
            source.Key = BindKey(source, edge.Key);

            if (edge.EdgeKind is { } kind)
            {
                source.EdgeKind = BindProperty(source, kind.Selection);
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.EdgeKind,
                        [source.EdgeKind],
                        Name: nameof(EdgeKind.Directed),
                        Constant: Constant(kind.Directed)));

                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.EdgeKind,
                        [source.EdgeKind],
                        Name: nameof(EdgeKind.Undirected),
                        Constant: Constant(kind.Undirected)));
            }

            AddSelection(source, GraphRoleKind.JourneyAvailabilityRule, edge.AvailabilityRule);

            foreach (var cost in edge.Costs.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                GraphModelValidator.ValidateCost(cost);
                var flags = cost.IsSigned
                    ? GraphRoleFlags.Signed
                    : GraphRoleFlags.None;

                if (cost.Read is { } read)
                {
                    AddExpression(
                        source,
                        GraphRoleKind.CostRead,
                        read,
                        cost.CostType,
                        cost.Name,
                        cost.CostType,
                        flags);
                }
                else
                {
                    source.Roles.Add(
                        new GraphBoundRole(
                            GraphRoleKind.CostRead,
                            [],
                            cost.Name,
                            ValueType: cost.CostType,
                            Constant: Constant(cost.Constant),
                            Flags: flags));
                }

                AddSelection(source, GraphRoleKind.CostWrite, cost.Write, cost.Name, cost.CostType);
            }

            foreach (var duration in edge.Durations.OrderBy(item => item.Name, StringComparer.Ordinal))
            {
                GraphModelValidator.ValidateDuration(duration);
                var flags = duration.RequireFifo
                    ? GraphRoleFlags.RequireFifo
                    : GraphRoleFlags.None;

                switch (duration.Form)
                {
                    case GraphDurationForm.Constant:
                        source.Roles.Add(
                            new GraphBoundRole(
                                GraphRoleKind.DurationConstant,
                                [],
                                duration.Name,
                                ValueType: typeof(TimeSpan),
                                Constant: new GraphConstantValue(
                                    typeof(TimeSpan),
                                    duration.Constant),
                                Flags: flags));

                        break;
                    case GraphDurationForm.Edge:
                        AddExpression(
                            source,
                            GraphRoleKind.DurationRead,
                            duration.Read,
                            typeof(TimeSpan),
                            duration.Name,
                            typeof(TimeSpan),
                            flags);

                        break;
                    case GraphDurationForm.Segments:
                        source.Roles.Add(
                            new GraphBoundRole(
                                GraphRoleKind.DurationRead,
                                [],
                                duration.Name,
                                ValueType: typeof(TimeSpan),
                                Flags: flags | GraphRoleFlags.Multiple));

                        BindChildren(
                            model,
                            definition,
                            source,
                            duration.Segments,
                            "duration:" + duration.Name,
                            sources);

                        break;
                    default:
                        // WHY: ValidateDuration already requires one complete form before any duration role is bound.
                        throw new InvalidOperationException("A validated duration form has no binding implementation.");
                }

                AddSelection(source, GraphRoleKind.DurationWrite, duration.Write, duration.Name, typeof(TimeSpan));
            }

            BindValidity(model, definition, source, edge.Validity, sources);
        }

        if (source.Declaration.Window is { } window)
        {
            AddSelection(source, GraphRoleKind.WindowNodeOwner, window.NodeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.WindowEdgeOwner, window.EdgeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.WindowRuleOwner, window.RuleKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.ValidityStart, window.Start);
            AddSelection(source, GraphRoleKind.ValidityEnd, window.End);
        }

        if (source.Declaration.Recurrence is { } recurrence)
        {
            AddSelection(source, GraphRoleKind.RecurrenceNodeOwner, recurrence.NodeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.RecurrenceEdgeOwner, recurrence.EdgeKey, related: source.Owner);
            AddSelection(source, GraphRoleKind.RecurrenceRuleKey, recurrence.RuleKey);
            AddExpression(source, GraphRoleKind.RecurrenceRead, recurrence.Read, typeof(GraphRecurrence));

            if (recurrence.ClearDeleteRow)
            {
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.RecurrenceClear,
                        [],
                        Flags: GraphRoleFlags.DeleteOnClear));
            }

            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var assignmentIndex = 0; assignmentIndex < recurrence.ClearAssignments.Count; assignmentIndex++)
            {
                var assignment = recurrence.ClearAssignments[assignmentIndex];

                var destination = BindProperty(source, assignment.Destination);
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.RecurrenceClear,
                        [destination],
                        Constant: Constant(assignment.Constant)));
            }

            BindChildren(model, definition, source, recurrence.Exceptions, "exceptions", sources);
        }

        if (source.Declaration.DurationSection is { } section)
        {
            // WHY: Names are arbitrary nonempty strings. Preserve the actual declaration relation;
            // parsing the diagnostic source path would merge names with a shared colon prefix.
            var duration = source.Owner!.Declaration.Edge!.Durations.Single(candidate =>
                candidate.Segments.Any(child => ReferenceEquals(child, source.Declaration)));

            AddSelection(
                source,
                GraphRoleKind.DurationEdgeOwner,
                section.EdgeKey,
                duration.Name,
                related: source.Owner);

            AddSelection(source, GraphRoleKind.DurationStart, section.Start);
            AddSelection(source, GraphRoleKind.DurationEnd, section.End);
            AddSelection(source, GraphRoleKind.DurationKind, section.Kind);
            AddSelection(source, GraphRoleKind.DurationBase, section.BaseDuration);
            AddSelection(source, GraphRoleKind.DurationOrigin, section.Origin);
            AddSelection(source, GraphRoleKind.DurationChange, section.ChangeTicks);
            AddSelection(source, GraphRoleKind.DurationElapsed, section.ElapsedTicks);
        }

        foreach (var data in source.Declaration.Data.OrderBy(item => item.Name, StringComparer.Ordinal))
        {
            // WHY: Keep ordered index access to bind declarations in their stored projection and assignment order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var assignmentIndex = 0; assignmentIndex < data.Assignments.Count; assignmentIndex++)
            {
                var assignment = data.Assignments[assignmentIndex];

                GraphModelValidator.ValidateCapture(assignment.Input);
                var destination = BindProperty(source, assignment.Destination);
                source.Roles.Add(
                    new GraphBoundRole(
                        GraphRoleKind.DataAssignment,
                        [destination],
                        data.Name,
                        assignment.Input,
                        ValueType: data.DataType,
                        Constant: Constant(assignment.Constant),
                        Flags: assignment.IsOptional
                            ? GraphRoleFlags.Optional
                            : 0));
            }
        }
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

    internal static IConventionProperty BindProperty(
        GraphBoundSource source,
        GraphPropertySelection selection
    ) => BindProperty(source.EntityType, selection);

    internal static IConventionProperty BindProperty(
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

        IConventionProperty? property = null;
        var body = StripConvert(selection.Expression?.Body);

        if (selection.PropertyName is { } name)
        {
            property = entity.FindProperty(name);
        }
        else if (body is MemberExpression member
            && member.Expression == selection.Expression?.Parameters[0])
        {
            property = entity
                    .GetProperties()
                    .FirstOrDefault(item => item.PropertyInfo == member.Member
                        || item.FieldInfo == member.Member)
                ?? entity.FindProperty(member.Member.Name);
        }
        else if (body is MethodCallExpression call
            && call.Method.DeclaringType == typeof(EF)
            && call.Method.Name == nameof(EF.Property)
            && call.Arguments.Count == 2
            && GraphExpressionProperties.IsSourceParameter(call.Arguments[0], selection.Expression?.Parameters[0])
            && call.Arguments[1] is ConstantExpression { Value: string propertyName })
        {
            property = entity.FindProperty(propertyName);
        }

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

        if (nodes[0].GraphKey is { } principalScope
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

        var properties = new List<IConventionProperty>();
        var direct = true;

        // WHY: Keep ordered index access to preserve the existing endpoint-coordinate binding order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var componentIndex = 0; componentIndex < nodeKey.Properties.Count; componentIndex++)
        {
            var component = nodeKey.Properties[componentIndex];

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
            Array.AsReadOnly(foreignKey.Properties.ToArray()),
            Array.AsReadOnly(foreignKey.PrincipalKey.Properties.ToArray()),
            Array.AsReadOnly(nodeKey.Properties.ToArray()),
            nodes[0],
            Array.AsReadOnly(
                nodeKey
                    .Components
                    .Select(component => component with
                    {
                        Property = direct && component.Property is { } property
                            ? properties[Array.IndexOf(nodeKey.Properties.ToArray(), property)]
                            : component.Property,
                    })
                    .ToArray()));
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

    internal static GraphKeyDescriptor? CaptureKey(
        GraphBoundKey? key,
        GraphProviderModelFacts? facts,
        bool referenceKey = false
    )
    {
        GraphPropertyDescriptor Property(
            IConventionProperty property
        ) => CaptureProperty(property, facts);

        return key is null
            ? null
            : new GraphKeyDescriptor(
                key.CanonicalType,
                key
                    .Properties
                    .Select(Property)
                    .ToArray(),
                key.Read,
                key.Split,
                key.Compose,
                key.Navigation?.Name,
                key.PrincipalEntityType?.Name,
                key.BindingKind,
                key
                    .DependentForeignKey
                    ?.Select(Property)
                    .ToArray(),
                key
                    .PrincipalKey
                    ?.Select(Property)
                    .ToArray(),
                key
                    .CanonicalPrincipalKey
                    ?.Select(Property)
                    .ToArray(),
                key.PrincipalSource?.Path,
                key.CanonicalPaths,
                key
                    .Components
                    .Select(component => new GraphKeyComponentDescriptor(
                        component.Index,
                        component.Path,
                        component.ClrType,
                        component.Property is { } property
                            ? Property(property)
                            : null,
                        component.Literal,
                        component.NativeValue,
                        referenceKey && component.Property is { } compared
                            ? CaptureComparison(compared, facts)
                            : null))
                    .ToArray());
    }

    /// <summary>Follows EF's selected first-principal channel while convention provenance still exists.</summary>
    private static GraphKeyComparisonDescriptor? CaptureComparison(
        IConventionProperty property,
        GraphProviderModelFacts? facts
    )
    {
        if (GraphKeyComparisonDescriptor.SelectDeclaration(property) is not { } selected)
        {
            return null;
        }

        var comparer = GraphKeyComparisonDescriptor.ResolveComparer(
            selected.Channel,
            (IProperty)selected.Property,
            (IProperty)property);

        return new GraphKeyComparisonDescriptor(
            selected.Channel,
            CaptureProperty(selected.Property, facts),
            comparer.Type,
            comparer.EqualsExpression,
            comparer.HashCodeExpression);
    }

    /// <summary>Captures the same actual native property facts for declaration and immutable index metadata.</summary>
    internal static GraphPropertyDescriptor CaptureProperty(
        IReadOnlyProperty property,
        GraphProviderModelFacts? facts
    ) => new(
        (IProperty)property,
        facts
            ?.Properties
            .Where(item => item.EntityName == property.DeclaringType.Name
                && item.PropertyName == property.Name)
            .ToArray()
        ?? []);

    private static GraphAdjacencyDescriptor? CaptureAdjacency(
        GraphBoundAdjacency? adjacency,
        GraphProviderModelFacts? facts
    )
    {
        if (adjacency is null)
        {
            return null;
        }

        GraphPropertyDescriptor Property(
            IConventionProperty property
        ) => CaptureProperty(property, facts);

        IReadOnlyList<GraphPropertyDescriptor> Tuple(
            IReadOnlyList<IConventionProperty> tuple
        ) => Array.AsReadOnly(
            tuple
                .Select(Property)
                .ToArray());

        return new GraphAdjacencyDescriptor(
            adjacency.Declaration,
            adjacency
                .Tables
                .OrderBy(pair => pair.Key)
                .Select(pair => new GraphAdjacencyTableDescriptor(
                    pair.Key,
                    pair.Value.Name,
                    pair.Value.GetTableName()!,
                    pair.Value.GetSchema()))
                .ToArray(),
            adjacency
                .Originals
                .Select(original => new GraphAdjacencyOriginalDescriptor(
                    original.Slot,
                    original
                        .Sources
                        .Select(source => source.Path)
                        .ToArray(),
                    original.PrincipalTable,
                    Tuple(original.Scope),
                    Tuple(original.Logical),
                    Tuple(original.Physical),
                    Tuple(original.Principal),
                    Tuple(original.Witness)))
                .ToArray(),
            adjacency
                .Endpoints
                .SelectMany(endpoint => endpoint.Uses.Select(use =>
                    new GraphAdjacencyEndpointWitnessDescriptor(
                        endpoint.Slot,
                        endpoint.Source.Path,
                        endpoint.PrincipalEntity.Name,
                        StoreObjectIdentifier.Create(
                            endpoint.PrincipalEntity,
                            StoreObjectType.Table)!.Value,
                        CaptureKey(endpoint.Source.Key, facts)!,
                        Tuple(use.Principal),
                        Tuple(use.Witness),
                        Tuple(use.Equality),
                        endpoint.SelectedKind,
                        use.Side)))
                .ToArray());
    }

    private static GraphSourceDescriptor CaptureSource(
        GraphBoundSource source,
        GraphProviderModelFacts? facts,
        ITypeMappingSource typeMappingSource,
        IGraphProviderModelPolicy? policy
    )
    {
        GraphPropertyDescriptor Property(
            IConventionProperty property
        ) => new(
            (IProperty)property,
            facts
                ?.Properties
                .Where(item => item.EntityName == property.DeclaringType.Name
                    && item.PropertyName == property.Name)
                .ToArray()
            ?? []);

        GraphKeyDescriptor? Key(
            GraphBoundKey? key
        ) => CaptureKey(key, facts);

        var controlled = GraphModelValidator.ControlledProperties(source);
        var supplied = GraphModelValidator.SuppliedCreationProperties(source);
        var assignments = source
            .Roles
            .Where(role => role.Kind is GraphRoleKind.DataAssignment)
            .SelectMany(role => role.Properties)
            .ToHashSet();

        // WHY: EF marks database defaults OnAdd; explicit writes and defaults retain their own creation source.
        var creation = source
            .EntityType
            .GetProperties()
            .Select(property => new GraphCreationPropertyDescriptor(
                Property(property),
                true switch
                {
                    _ when controlled.Contains(property) => GraphCreationValueSource.StructuralRole,
                    _ when supplied.Contains(property) && !assignments.Contains(property) => GraphCreationValueSource
                        .FeatureRole,
                    _ when assignments.Contains(property) => GraphCreationValueSource.Data,
                    _ when property.GetComputedColumnSql() is not null => GraphCreationValueSource.Generated,
                    _ when GraphModelValidator.HasDefault(property) => GraphCreationValueSource.HostDefault,
                    _ when property.ValueGenerated != ValueGenerated.Never => GraphCreationValueSource.Generated,
                    _ when property.IsNullable => GraphCreationValueSource.HostDefault,
                    _ => GraphCreationValueSource.Required,
                },
                CaptureNativeCreation(property, policy)))
            .ToArray();

        var roles = source
            .Roles
            .Select(role => new GraphRoleDescriptor(
                role.Kind,
                role
                    .Properties
                    .Select(Property)
                    .ToArray(),
                role.Name,
                role.Expression,
                role.RelatedSource?.Path,
                role.ValueType,
                SnapshotConstant(role, typeMappingSource),
                role.Flags,
                role.Navigation?.Name,
                Key(role.KeyBinding)))
            .ToArray();

        return new GraphSourceDescriptor(
            source.Path,
            (IEntityType)source.EntityType,
            source.Kind,
            source.GraphOwned,
            source.Owner?.Path,
            CaptureKey(source.GraphKey, facts, referenceKey: true),
            Key(source.Key),
            Key(source.SourceKey),
            Key(source.TargetKey),
            source.EdgeKind is null
                ? null
                : Property(source.EdgeKind),
            source
                .Order
                .Select(order =>
                    new GraphOrderDescriptor(Property(order.Property), order.Descending))
                .ToArray(),
            roles,
            source.PrivateProofs,
            creation);
    }

    /// <summary>Captures actual local or shared-column producers while rich relational metadata is available.</summary>
    private static GraphNativeCreationFacts CaptureNativeCreation(
        IConventionProperty property,
        IGraphProviderModelPolicy? policy
    )
    {
        var hasDefault = property.FindAnnotation("Relational:DefaultValue") is not null
            || property.GetDefaultValueSql() is not null;

        var computed = property.GetComputedColumnSql() is not null;

        // WHY: Table-sharing aliases can inherit the actual store producer from another mapped property.
        // Capture its presence now; runtime models need neither SQL bodies nor annotation recovery.
        foreach (var table in property.GetMappedStoreObjects(StoreObjectType.Table))
        {
            hasDefault |= property.TryGetDefaultValue(table, out _) || property.GetDefaultValueSql(table) is not null;
            computed |= property.GetComputedColumnSql(table) is not null;
        }

        return new GraphNativeCreationFacts(
            hasDefault,
            computed,
            policy?.IsServerIdentity(property) is true,
            property.GetBeforeSaveBehavior());
    }

    private static GraphConstantValue? SnapshotConstant(
        GraphBoundRole role,
        ITypeMappingSource typeMappingSource
    )
    {
        if (role.Constant is not { } constant
            || constant.Value is null)
        {
            return role.Constant;
        }

        if (role.Properties.Count != 1)
        {
            return constant;
        }

        var property = (IProperty)role.Properties[0];
        var mapping = typeMappingSource.FindMapping(property);
        GraphModelValidator.ValidateSelectedMapping(property, mapping);
        var comparer = property.GetValueComparer()
            ?? mapping?.Comparer
            ?? throw new GraphMappingException("A mapped graph constant requires its native value comparer.");

        var value = comparer.Snapshot(constant.Value);

        // WHY: EF may intentionally use identity snapshots for non-key binary values; model constants own their bytes.
        if (value is byte[] bytes)
        {
            value = bytes.ToArray();
        }

        GraphModelValidator.ValidateCapture(value);

        return new GraphConstantValue(constant.ValueType, value);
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
        var members = new List<string>();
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

    private sealed class CanonicalComponentReorder : ExpressionVisitor
    {
        private readonly ParameterExpression _parameter;
        private readonly IReadOnlyList<int> _positions;

        public CanonicalComponentReorder(
            ParameterExpression parameter,
            IReadOnlyList<int> positions
        )
        {
            _parameter = parameter;
            _positions = positions;
        }

        protected override Expression VisitBinary(
            BinaryExpression node
        ) => node.NodeType is ExpressionType.ArrayIndex
            && node.Left == _parameter
            && node.Right is ConstantExpression { Value: int index }
                ? Expression.ArrayIndex(_parameter, Expression.Constant(_positions[index]))
                : base.VisitBinary(node);
    }

    /// <summary>Substitutes a declared parameter without compiling or invoking a host expression.</summary>
    private sealed class GraphParameterSubstitution : ExpressionVisitor
    {
        private readonly ParameterExpression _parameter;
        private readonly Expression _replacement;

        public GraphParameterSubstitution(
            ParameterExpression parameter,
            Expression replacement
        )
        {
            _parameter = parameter;
            _replacement = replacement;
        }

        protected override Expression VisitParameter(
            ParameterExpression node
        ) => node == _parameter
            ? _replacement
            : node;
    }

    /// <summary>Inlines canonical FK components when no principal lookup is needed.</summary>
    private sealed class GraphDirectEndpointRead : ExpressionVisitor
    {
        private readonly IReadOnlyList<IConventionProperty> _canonicalProperties;
        private readonly ParameterExpression _dependent;
        private readonly IReadOnlyList<IConventionProperty> _dependentProperties;
        private readonly ParameterExpression _principal;
        private readonly IConventionEntityType _principalEntity;

        public GraphDirectEndpointRead(
            IConventionEntityType principalEntity,
            ParameterExpression principal,
            ParameterExpression dependent,
            IReadOnlyList<IConventionProperty> canonicalProperties,
            IReadOnlyList<IConventionProperty> dependentProperties
        )
        {
            _principalEntity = principalEntity;
            _principal = principal;
            _dependent = dependent;
            _canonicalProperties = canonicalProperties;
            _dependentProperties = dependentProperties;
        }

        protected override Expression VisitMember(
            MemberExpression node
        )
        {
            if (node.Expression is { } owner
                && GraphExpressionProperties.IsSourceParameter(owner, _principal))
            {
                var property = _principalEntity
                        .GetProperties()
                        .FirstOrDefault(candidate =>
                            candidate.PropertyInfo == node.Member || candidate.FieldInfo == node.Member)
                    ?? _principalEntity.FindProperty(node.Member.Name);

                if (TryRead(property, node.Type) is { } read)
                {
                    return read;
                }
            }

            return base.VisitMember(node);
        }

        protected override Expression VisitMethodCall(
            MethodCallExpression node
        )
        {
            if (node.Method.DeclaringType == typeof(EF)
                && node.Method.Name == nameof(EF.Property)
                && GraphExpressionProperties.IsSourceParameter(node.Arguments[0], _principal)
                && node.Arguments[1] is ConstantExpression { Value: string name }
                && TryRead(_principalEntity.FindProperty(name), node.Type) is { } read)
            {
                return read;
            }

            return base.VisitMethodCall(node);
        }

        private Expression? TryRead(
            IConventionProperty? property,
            Type expectedType
        )
        {
            var position = property is null
                ? -1
                : Array.IndexOf(_canonicalProperties.ToArray(), property);

            if (position < 0)
            {
                return null;
            }

            var mapped = _dependentProperties[position];
            Expression read = true switch
            {
                _ when mapped.PropertyInfo?.GetMethod is not null => Expression.Property(_dependent,
                    mapped.PropertyInfo),
                _ when mapped.FieldInfo is { } field => Expression.Field(_dependent, field),
                _ => Expression.Call(
                    typeof(EF),
                    nameof(EF.Property),
                    [mapped.ClrType],
                    _dependent,
                    Expression.Constant(mapped.Name)),
            };

            if (read.Type == expectedType)
            {
                return read;
            }

            if (Nullable.GetUnderlyingType(read.Type) == expectedType
                && !mapped.IsNullable)
            {
                return Expression.Convert(read, expectedType);
            }

            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                "A direct endpoint FK component differs from its canonical principal CLR value type.");
        }
    }

    /// <summary>Uses the declaration authority's exact member paths without guessing constructor inverses.</summary>
    private sealed class GraphComponentSubstitution : ExpressionVisitor
    {
        private readonly ParameterExpression _parameter;
        private readonly IReadOnlyList<string> _paths;
        private readonly IReadOnlyList<Expression> _replacements;

        public GraphComponentSubstitution(
            ParameterExpression parameter,
            IReadOnlyList<string> paths,
            IReadOnlyList<Expression> replacements
        )
        {
            _parameter = parameter;
            _paths = paths;
            _replacements = replacements;
        }

        public override Expression? Visit(
            Expression? node
        )
        {
            if (node is not null)
            {
                if (CanonicalMemberPath(node, _parameter) is { } members)
                {
                    var path = string.Join(".", members);

                    for (var index = 0; index < _paths.Count; index++)
                    {
                        if (StringComparer.Ordinal.Equals(_paths[index], path))
                        {
                            return _replacements[index];
                        }
                    }
                }
            }

            return base.Visit(node);
        }
    }
}
