namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the two privately constructed source-population metadata purposes.</summary>
internal enum GraphObservedRelationPurpose { CanonicalPrincipal, Admitted }

/// <summary>Describes one exact principal purpose using the existing query carrier and ordered source tuples.</summary>
internal sealed class GraphObservedRelationLayout
{
    private readonly GraphModelDescriptor _definition;
    private readonly GraphSourceDescriptor? _dependentSource;
    private readonly GraphKeyDescriptor? _endpoint;

    private GraphObservedRelationLayout(
        GraphModelDescriptor definition,
        GraphObservedRelationPurpose purpose,
        GraphSourceDescriptor? dependentSource,
        GraphKeyDescriptor? endpoint,
        GraphSourceDescriptor source,
        GraphRoleDescriptor? ownerRole,
        GraphSourceDescriptor? parent,
        IReadOnlyList<GraphWorksetDescriptor.AddressField> fields,
        IProperty operationId,
        IProperty sequence,
        IReadOnlyList<int> primaryKey,
        IReadOnlyList<int> principalKey,
        IReadOnlyList<int> canonicalKey
    )
    {
        _definition = definition;
        Purpose = purpose;
        _dependentSource = dependentSource;
        _endpoint = endpoint;
        Source = source;
        OwnerRole = ownerRole;
        Parent = parent;
        Fields = fields;
        OperationId = operationId;
        Sequence = sequence;
        PrimaryKey = primaryKey;
        PrincipalKey = principalKey;
        CanonicalKey = canonicalKey;
    }

    /// <summary>Gets the actual dependent occurrence; another occurrence of the same entity is distinct.</summary>
    internal GraphSourceDescriptor DependentSource => _dependentSource
        ?? throw Invalid("An admitted child population has no canonical dependent occurrence.");

    /// <summary>Gets the declared endpoint or role binding, preserving its navigation and canonical paths.</summary>
    internal GraphKeyDescriptor Endpoint => _endpoint
        ?? throw Invalid("An admitted child population has no canonical endpoint occurrence.");

    internal GraphObservedRelationPurpose Purpose { get; }

    /// <summary>Gets the actual admitted child's declared owner role; canonical purposes have none.</summary>
    internal GraphRoleDescriptor? OwnerRole { get; }

    /// <summary>Gets the exact admitted parent; the actual definition retains deeper ownership.</summary>
    internal GraphSourceDescriptor? Parent { get; }

    /// <summary>Gets the exact declared principal population, whose key retains literal components.</summary>
    internal GraphSourceDescriptor Source { get; }

    /// <summary>Gets ordered field uses without merging properties that share a physical column.</summary>
    internal IReadOnlyList<GraphWorksetDescriptor.AddressField> Fields { get; }

    /// <summary>Gets the existing qualified operational Guid mapping, without introducing a new carrier.</summary>
    internal IProperty OperationId { get; }

    /// <summary>Gets the existing qualified operational row sequence mapping.</summary>
    internal IProperty Sequence { get; }

    /// <summary>Gets the complete physical source primary-key field ordinals in declared order.</summary>
    internal IReadOnlyList<int> PrimaryKey { get; }

    /// <summary>Gets the complete incoming FK principal-key field ordinals, preserving tuple order.</summary>
    internal IReadOnlyList<int> PrincipalKey { get; }

    /// <summary>Gets mapped canonical field ordinals; Source.Key.Components retains literal positions.</summary>
    /// <remarks>Lookup metadata asserts no uniqueness; different principals can have equal canonical values.</remarks>
    internal IReadOnlyList<int> CanonicalKey { get; }

    /// <summary>Binds only actual declared references and reuses the exact Address facet and alias validator.</summary>
    internal static GraphObservedRelationLayout Bind(
        GraphModelDescriptor definition,
        GraphSourceDescriptor dependentSource,
        GraphKeyDescriptor endpoint
    )
    {
        if (definition.Sources.All(candidate => !ReferenceEquals(candidate, dependentSource))
            || GraphWorksetDescriptor
                .KeySlots(dependentSource)
                .All(item => !ReferenceEquals(item.Key, endpoint)))
        {
            throw Invalid("An observed relation requires its actual declared dependent and endpoint occurrence.");
        }

        var source = definition.Sources.SingleOrDefault(candidate => candidate.Path == endpoint.PrincipalSourcePath);
        var navigation = endpoint.NavigationName is { } name
            ? dependentSource.Metadata.FindNavigation(name)
            : null;

        if (source is null
            || source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)
            || source.Key is not { } canonical
            || source.Metadata.FindPrimaryKey() is not { } primary
            || endpoint.PrincipalEntityName != source.Metadata.Name
            || navigation is null
            || !navigation.IsOnDependent
            || navigation.IsCollection
            || !ReferenceEquals(navigation.TargetEntityType, source.Metadata)
            || endpoint.PrincipalKey.Count == 0
            || !navigation.ForeignKey.Properties.SequenceEqual(
                endpoint.DependentForeignKey.Select(property => property.Metadata))
            || !navigation.ForeignKey.PrincipalKey.Properties.SequenceEqual(
                endpoint.PrincipalKey.Select(property => property.Metadata))
            || canonical.CanonicalType != endpoint.CanonicalType
            || !canonical
                .Properties
                .Select(property => property.Metadata)
                .SequenceEqual(
                    endpoint.CanonicalPrincipalKey.Select(property => property.Metadata)))
        {
            throw Invalid("An observed relation lost its exact principal source, navigation or complete key tuples.");
        }

        return Create(
            definition,
            GraphObservedRelationPurpose.CanonicalPrincipal,
            source,
            dependentSource,
            endpoint,
            null,
            null,
            primary.Properties,
            endpoint.PrincipalKey.Select(property => property.Metadata),
            canonical
                .Components
                .Where(component => component.Property is not null)
                .Select(component => component.Property!.Metadata));
    }

    /// <summary>Binds an actual child and exact existing owner role without a canonical-principal fiction.</summary>
    internal static GraphObservedRelationLayout Admitted(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        GraphRoleDescriptor ownerRole
    )
    {
        if (!GraphSourceScope.IsAuxiliary(source.Kind)
            || !ReferenceEquals(GraphSourceScope.OwnerRole(source), ownerRole))
        {
            throw Invalid("An admitted child image requires its exact declared auxiliary owner role.");
        }

        var chain = GraphSourceScope.Resolve(definition, source);
        var primary = source.Metadata.FindPrimaryKey()
            ?? throw Invalid("An admitted child image requires its complete physical primary key.");

        return Create(
            definition,
            GraphObservedRelationPurpose.Admitted,
            source,
            null,
            null,
            ownerRole,
            chain[1],
            primary.Properties,
            [],
            []);
    }

    /// <summary>Checks the closed purpose and shared inventory without native or row authority.</summary>
    internal void RequireDefinition(
        GraphModelDescriptor definition
    )
    {
        if (!ReferenceEquals(_definition, definition)
            || !ReferenceEquals(Source.Metadata.Model, definition.Workset.Model)
            || !ReferenceEquals(definition.Workset.Model.FindEntityType(Source.Metadata.Name), Source.Metadata))
        {
            throw Invalid("An observed layout belongs only to its actual original definition and source.");
        }

        var address = definition.Workset.RequireAddressCarrier(Source);
        var primary = Source.Metadata.FindPrimaryKey();
        var operational = definition.Workset.ObservedOperationalFields();

        if (address is null
            || primary is null
            || primary.Properties.Count != PrimaryKey.Count
            || !ReferenceEquals(operational.OperationId, OperationId)
            || !ReferenceEquals(operational.Sequence, Sequence))
        {
            throw Invalid("An observed layout lost its exact locator, carrier or operational inventory.");
        }

        // WHY: Reject the first indexed field whose original metadata or exact carrier alias changed.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var index = 0; index < Fields.Count; index++)
        {
            var field = Fields[index];

            if (!ReferenceEquals(Source.Metadata.FindProperty(field.Origin.Name), field.Origin)
                || !ReferenceEquals(address.FindProperty(field.Carrier.Name), field.Carrier)
                || field.Carrier.GetColumnName() != field.Carrier.Name)
            {
                throw Invalid("An observed layout lost one of its exact source field uses.");
            }
        }

        // WHY: Compare each indexed primary-key ordinal with the physical locator property at the same position.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < PrimaryKey.Count; index++)
        {
            if (!ReferenceEquals(Fields[PrimaryKey[index]].Origin, primary.Properties[index]))
            {
                throw Invalid("An observed layout changed its complete physical locator order.");
            }
        }

        if (Purpose is GraphObservedRelationPurpose.Admitted)
        {
            if (OwnerRole is null
                || Parent is null
                || !ReferenceEquals(GraphSourceScope.OwnerRole(Source), OwnerRole)
                || Source.OwnerPath != Parent.Path
                || PrincipalKey.Count != 0
                || CanonicalKey.Count != 0)
            {
                throw Invalid("An admitted child layout lost its actual owner binding or empty canonical tuples.");
            }
        }
        else if (_dependentSource is null
            || _endpoint is null
            || OwnerRole is not null
            || Parent is not null
            || _endpoint.PrincipalSourcePath != Source.Path)
        {
            throw Invalid("A canonical observed layout lost its original dependent and endpoint purpose.");
        }
    }

    internal void RequireWorkset(

        // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
        // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
        GraphWorksetDescriptor workset
    )
    {
        if (!ReferenceEquals(_definition.Workset, workset))
        {
            throw Invalid("An installed observed layout belongs only to its actual definition's workset.");
        }

        RequireDefinition(_definition);
    }

    private static GraphObservedRelationLayout Create(
        GraphModelDescriptor definition,
        GraphObservedRelationPurpose purpose,
        GraphSourceDescriptor source,
        GraphSourceDescriptor? dependent,
        GraphKeyDescriptor? endpoint,
        GraphRoleDescriptor? ownerRole,
        GraphSourceDescriptor? parent,
        IEnumerable<IProperty> primary,
        IEnumerable<IProperty> principal,
        IEnumerable<IProperty> canonical
    )
    {
        var fields = GraphWorksetDescriptor.AddressFields(definition, source);
        var operational = definition.Workset.ObservedOperationalFields();
        var ordinals = new Dictionary<IProperty, int>(ReferenceEqualityComparer.Instance);

        for (var index = 0; index < fields.Count; index++)
        {
            ordinals.Add(fields[index].Origin, index);
        }

        return new GraphObservedRelationLayout(
            definition,
            purpose,
            dependent,
            endpoint,
            source,
            ownerRole,
            parent,
            fields,
            operational.OperationId,
            operational.Sequence,
            Tuple(primary),
            Tuple(principal),
            Tuple(canonical));

        IReadOnlyList<int> Tuple(
            IEnumerable<IProperty> properties
        )
        {
            var result = new List<int>();

            foreach (var property in properties)
            {
                if (!ordinals.TryGetValue(property, out var ordinal))
                {
                    throw Invalid("An observed relation key has no exact source field in its Address carrier.");
                }

                result.Add(ordinal);
            }

            return result.AsReadOnly();
        }
    }

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);
}
