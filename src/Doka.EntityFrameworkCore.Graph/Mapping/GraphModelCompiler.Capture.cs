namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    internal static IReadOnlyList<GraphModelDescriptor> Capture(
        IConventionModel model,
        IReadOnlyList<IGraphProviderModelPolicy> policies,
        ITypeMappingSource typeMappingSource
    )
    {
        List<GraphModelDescriptor> descriptors = [];
        var definitions = Bind(model, GraphDeclarationStore.Get((IMutableModel)model));
        GraphAdjacencyModelConvention.Apply(model, definitions, Policy(policies), false);
        GraphNodeIndexModelConvention.Apply(model, definitions, typeMappingSource);

        // WHY: Keep ordered index access to capture native facts after each preceding definition is qualified.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var definitionIndex = 0; definitionIndex < definitions.Count; definitionIndex++)
        {
            var definition = definitions[definitionIndex];

            var policy = Policy(policies);

            ValidateSelectedMappings(definition, typeMappingSource);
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
            var (timePolicy, symbolicConverter) = CaptureTime(definition, facts);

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
                CaptureHostReadProofs(definition, facts),
                nodeIndexes: CaptureNodeIndexes(definition, facts),
                preferImageJournal: definition.Declaration.PreferChangeJournal
                && policy is not IGraphChangeJournalPolicy);

            descriptor.Workset.ValidateAddresses(descriptor, typeMappingSource);
            ConfigureJournal(model, definition, policy, descriptor);
            descriptors.Add(descriptor);
        }

        return descriptors.AsReadOnly();
    }

    private static void ValidateSelectedMappings(
        GraphBoundDefinition definition,
        ITypeMappingSource typeMappingSource
    )
    {
        var selectedProperties = GraphModelFactSelection.SelectedProperties(definition);

        // WHY: Use indexed traversal of the property list to capture native facts after each preceding definition
        // is qualified.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var propertyIndex = 0; propertyIndex < selectedProperties.Count; propertyIndex++)
        {
            var property = selectedProperties[propertyIndex];

            GraphModelValidator.ValidateSelectedMapping(property, typeMappingSource.FindMapping((IProperty)property));
        }
    }

    /// <summary>Installs the required or preferred change journal of one captured definition.</summary>
    private static void ConfigureJournal(
        IConventionModel model,
        GraphBoundDefinition definition,
        IGraphProviderModelPolicy? policy,
        GraphModelDescriptor descriptor
    )
    {
        if (definition.Declaration.RequireMariaDbJournal)
        {
            if (policy is not IGraphChangeJournalPolicy journal)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.NativeFacetUnsupported,
                    "The selected provider does not support transactional graph change capture.");
            }

            journal.ConfigureJournal((IMutableModel)model, descriptor, requireMariaDb: true);
        }
        else if (definition.Declaration.PreferChangeJournal
            && policy is IGraphChangeJournalPolicy optional)
        {
            optional.ConfigureJournal((IMutableModel)model, descriptor, requireMariaDb: false);
        }
    }

    private static (GraphTimePolicy? Policy, LambdaExpression? SymbolicConverter) CaptureTime(
        GraphBoundDefinition definition,
        GraphProviderModelFacts? facts
    )
    {
        var time = definition.Declaration.Time;
        var temporal = time is not null
            || definition.Sources.Any(source => source.Roles.Any(role
                => role.Kind is GraphRoleKind.ValidityStart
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

        var converter = time?.InputConverter ?? converterExpression?.Compile();

        GraphModelValidator.ValidateCapture(converter);
        var timePolicy = temporal
            ? new GraphTimePolicy(
                facts?.TimePrecision ?? GraphTimePrecision.Ticks,
                time?.RejectPrecisionLoss is true
                    ? GraphTimePrecisionLoss.Reject
                    : GraphTimePrecisionLoss.Floor,
                converter)
            : null;

        return (timePolicy, symbolicConverter);
    }

    private static GraphHostReadProofDescriptor[] CaptureHostReadProofs(
        GraphBoundDefinition definition,
        GraphProviderModelFacts? facts
    ) => definition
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
        .ToArray();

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
            .Where(item => item.EntityName == property.DeclaringType.Name && item.PropertyName == property.Name)
            .ToArray()
        ?? []);
}
