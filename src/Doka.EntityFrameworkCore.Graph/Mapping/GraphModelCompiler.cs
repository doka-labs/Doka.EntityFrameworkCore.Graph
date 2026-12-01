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
}
