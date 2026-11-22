namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphModelCompiler
{
    internal static IReadOnlyList<GraphModelDescriptor> Capture(
        IConventionModel model,
        IReadOnlyList<IGraphProviderModelPolicy> policies,
        ITypeMappingSource typeMappingSource
    )
    {
        var descriptors = new List<GraphModelDescriptor>();
        var definitions = Bind(model, GraphDeclarationStore.Get((IMutableModel)model));
        GraphAdjacencyModelConvention.Apply(model, definitions, Policy(policies), false);
        GraphNodeIndexModelConvention.Apply(model, definitions, typeMappingSource);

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
                    .ToArray(),
                nodeIndexes: CaptureNodeIndexes(definition, facts));

            descriptor.Workset.ValidateAddresses(descriptor, typeMappingSource);
            descriptors.Add(descriptor);
        }

        return descriptors.AsReadOnly();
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
                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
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

        // WHY: Capture runs before runtime comparer initialization; the convention-readable contract is nullable.
        var comparer = ((IReadOnlyProperty)property).GetValueComparer()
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
}
