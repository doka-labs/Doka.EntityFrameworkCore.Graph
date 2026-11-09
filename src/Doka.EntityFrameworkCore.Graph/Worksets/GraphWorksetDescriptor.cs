namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Addresses predeclared typed query rows and optional explicitly installed workspace tables.</summary>
internal sealed class GraphWorksetDescriptor
{
    internal const string AnnotationName = "Doka:Graph:Workset";
    internal const string OperationalAnnotationName = "Doka:Graph:Workset:Operational";
    private static readonly string[] s_installedNodeRoles = ["Owner", "Visited", "Current", "Next"];
    private readonly GraphModelDescriptor? _definition;
    private readonly GraphProviderModelFacts? _nativeFacts;

    private readonly IReadOnlyList<GraphSourceDescriptor> _sources;

    internal GraphWorksetDescriptor(
        string identity,
        IModel model,
        IReadOnlyList<GraphSourceDescriptor>? sources = null,
        GraphProviderModelFacts? nativeFacts = null,
        GraphModelDescriptor? definition = null
    )
    {
        Prefix = Name(identity);
        Model = model;
        _sources = sources ?? [];
        _nativeFacts = nativeFacts;
        _definition = definition;
    }

    internal string Prefix { get; }
    internal IModel Model { get; }
    internal string HeaderEntityName => Prefix + ":Header";
    internal string NodeEntityName => Prefix + ":Node";
    internal string ResultEntityName => Prefix + ":Result";
    internal static IReadOnlyList<string> ResultRoles { get; } = ["Visited", "Current", "Next"];

    internal IEnumerable<IEntityType> InstalledResultEntities => !IsInstalled
        ? []
        : ResultRoles
            .Select(role => Model.FindEntityType(ResultStorageEntityName(role))
                ?? throw Invalid("An explicitly installed operation-result role is absent."));

    internal string OwnerEntityName => Prefix + ":Owner";
    internal string VisitedEntityName => Prefix + ":Visited";
    internal string CurrentEntityName => Prefix + ":Current";
    internal string NextEntityName => Prefix + ":Next";
    internal bool IsInstalled => Model.FindEntityType(OwnerEntityName) is not null;

    /// <summary>Includes the existing operation owner in the native facts consumed by installed results.</summary>
    internal IEnumerable<IEntityType> InstalledResultStorageEntities => !IsInstalled
        ? []
        : InstalledResultEntities.Prepend(Model.FindEntityType(OwnerEntityName)!);

    internal string ObservedOwnerEntityName => ObservedOwnerName(Prefix);

    /// <summary>Gets only the four mapped tables owned by ordinary node worksets.</summary>
    internal IEnumerable<IEntityType> NodeStorageEntities => new[]
        {
            OwnerEntityName, VisitedEntityName, CurrentEntityName, NextEntityName,
        }
        .Select(Model.FindEntityType)
        .OfType<IEntityType>();

    /// <summary>Gets the finite observed inventory; missing declared siblings are never a temporary fallback.</summary>
    internal IEnumerable<IEntityType> InstalledObservedEntities
    {
        get
        {
            if (!IsInstalled)
            {
                return [];
            }

            var sources = GraphInstalledObservedLayout.Sources(
                _definition
                ?? throw Invalid("Installed observed inventory requires its actual definition."));

            return sources.Count == 0
                ? []
                : new[] { ObservedOwnerEntityName }
                    .Concat(sources.Select(source => ObservedEntityName(source.Path)))
                    .Select(name => Model.FindEntityType(name)
                        ?? throw Invalid("A declared installed observed owner or source row is missing."));
        }
    }

    internal IReadOnlyList<IEntityType> Entities => Model
        .GetEntityTypes()
        .Where(entity => entity.Name.StartsWith(Prefix + ":", StringComparison.Ordinal))
        .ToArray();

    /// <summary>Gets owned parameter carriers whose live mappings participate in stored binding integrity.</summary>
    internal IEnumerable<IEntityType> LiteralCarriers => Model
        .GetEntityTypes()
        .Where(entity =>
            entity.Name.StartsWith(Prefix + ":Literal:", StringComparison.Ordinal)
            && entity.FindAnnotation(AnnotationName)
                ?.Value is true);

    internal string ResultStorageEntityName(
        string role
    ) => Prefix + ":Result" + role;

    internal static IEnumerable<IConventionEntityType> InstalledResultEntitiesFor(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return [];
        }

        var model = definition.Sources[0].EntityType.Model;
        var prefix = Name(definition.Identity);

        return ResultRoles.Select(role => model.FindEntityType(prefix + ":Result" + role)
            ?? throw Invalid("An explicitly installed operation-result role is absent."));
    }

    internal static IEnumerable<IConventionEntityType> InstalledResultStorageEntitiesFor(
        GraphBoundDefinition definition
    ) => definition.Declaration.Workset is null
        ? []
        : InstalledResultEntitiesFor(definition)
            .Prepend(
                definition
                    .Sources[0]
                    .EntityType
                    .Model
                    .FindEntityType(
                        Name(definition.Identity) + ":Owner")
                ?? throw Invalid("Installed operation results require their actual owner metadata."));

    /// <summary>Requires the finite query-only result layout and the original native coordinate mappings.</summary>
    internal IEntityType RequireResult(
        GraphModelDescriptor definition
    )
    {
        var row = Query(ResultEntityName);
        RequireOperational(row, "Sequence", typeof(long));
        RequireOperational(row, "Direct", typeof(int));
        RequireResultOperational(row, "Kind", typeof(EdgeKind));
        RequireOperational(row, "EffectOperation", typeof(long));
        RequireResultOperational(row, "EffectKind", typeof(GraphDirectEdgeChangeKind));
        var node = definition.Sources.First(source => source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            .Key!;

        var names = new HashSet<string>(StringComparer.Ordinal)
        {
            "Sequence",
            "Direct",
            "Kind",
            "EffectOperation",
            "EffectKind",
        };

        var graph = definition.Sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        if (graph is not null)
        {
            ResultComponents(row, "G", graph, names);
        }

        foreach (var prefix in new[] { "O", "K", "S", "T" })
        {
            ResultComponents(row, prefix, node, names);
        }

        if (definition.Sources.FirstOrDefault(source => source.Kind is GraphSourceKind.Edge)
                ?.Key is { } edge)
        {
            ResultComponents(row, "E", edge, names);
        }

        if (!names.SetEquals(
            row
                .GetProperties()
                .Select(property => property.Name)))
        {
            throw Invalid("The operation-result carrier differs from its finite declared coordinate inventory.");
        }

        return row;
    }

    private static void RequireResultOperational(
        IEntityType entity,
        string name,
        Type type
    )
    {
        RequireProperty(entity, name, type);
        var property = entity.FindProperty(name)!;
        var provider = Enum.GetUnderlyingType(type);
        var converter = property.GetValueConverter()
            ?? property.GetRelationalTypeMapping()
                .Converter;

        if (property.FindAnnotation(OperationalAnnotationName)
                ?.Value is not true
            || (property.GetProviderClrType() is { } declared && declared != provider)
            || converter?.GetType() != typeof(EnumToNumberConverter<,>).MakeGenericType(type, provider))
        {
            throw Invalid("An operation-result protocol enum lost its declared native numeric representation.");
        }
    }

    private static void ResultComponents(
        IEntityType row,
        string prefix,
        GraphKeyDescriptor key,
        HashSet<string> names
    )
    {
        for (var index = 0; index < key.Components.Count; index++)
        {
            var component = key.Components[index];
            var name = prefix + index.ToString(CultureInfo.InvariantCulture);
            names.Add(name);
            var property = row.FindProperty(name)
                ?? throw Invalid("A required operation-result coordinate is absent.");

            var type = component.ClrType.IsValueType && Nullable.GetUnderlyingType(component.ClrType) is null
                ? typeof(Nullable<>).MakeGenericType(component.ClrType)
                : component.ClrType;

            if (property.ClrType != type
                || !property.IsNullable
                || property.GetColumnName() != name)
            {
                throw Invalid("An operation-result coordinate changed its type, nullable slot or native alias.");
            }

            ValidateNativeMapping(
                property,
                component.NativeMapping
                ?? throw Invalid("An operation-result coordinate has no qualified source mapping."),
                property.GetRelationalTypeMapping());
        }
    }

    internal string AddressEntityName(
        string sourceEntityName
    ) => Prefix + ":Address:" + Name(sourceEntityName);

    internal string ObservedEntityName(
        string sourcePath
    ) => ObservedRowName(Prefix, sourcePath);

    internal static string ObservedOwnerName(
        string prefix
    ) => prefix + ":ObservedOwner";

    internal static string ObservedRowName(
        string prefix,
        string sourcePath
    ) => prefix + ":Observed:" + Name(sourcePath);

    /// <summary>Captures the complete installed node workspace before native metadata is finalized.</summary>
    internal static IEnumerable<IConventionEntityType> NodeStorageEntitiesFor(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return [];
        }

        var model = definition.Sources[0].EntityType.Model;
        var prefix = Name(definition.Identity);

        return s_installedNodeRoles.Select(role =>
            model.FindEntityType(prefix + ":" + role)
            ?? throw Invalid("An explicitly installed node workspace role is absent."));
    }

    /// <summary>Gets the same finite inventory before native model capture.</summary>
    internal static IEnumerable<IConventionEntityType> InstalledObservedEntitiesFor(
        GraphBoundDefinition definition
    )
    {
        if (definition.Declaration.Workset is null)
        {
            return [];
        }

        var sources = GraphInstalledObservedLayout.Sources(definition);
        var model = definition.Sources[0].EntityType.Model;
        var prefix = Name(definition.Identity);

        return sources.Count == 0
            ? []
            : new[] { ObservedOwnerName(prefix) }
                .Concat(sources.Select(source => ObservedRowName(prefix, source.Path)))
                .Select(name => model.FindEntityType(name)
                    ?? throw Invalid("A declared installed observed owner or source row is missing."));
    }

    internal GraphInstalledObservedLayout InstalledObserved(
        GraphObservedRelationLayout layout
    ) => GraphInstalledObservedLayout.Bind(this, _sources, layout);

    /// <summary>Reads the retained provider fact for this actual mapped staging field, never a caller flag.</summary>
    internal string? ExpectedStagingDefault(
        IProperty property
    )
    {
        var table = StoreObjectIdentifier.Create((IEntityType)property.DeclaringType, StoreObjectType.Table)
            ?? throw Invalid("An installed observed field requires its actual mapped table.");

        var fact = _nativeFacts?.Properties.SingleOrDefault(candidate =>
                candidate.EntityName == property.DeclaringType.Name
                && candidate.PropertyName == property.Name
                && candidate.TableName == table.Name
                && candidate.Schema == table.Schema)
            ?? throw Invalid("An installed observed field requires its captured native column facts.");

        return fact.ExpectedStagingDefaultSql;
    }

    /// <summary>Checks every real purpose against the exact finite mapped inventory before publication.</summary>
    internal void ValidateInstalledObserved(
        GraphModelDescriptor definition
    )
    {
        var expected = InstalledObservedEntities.ToArray();
        var actual = Entities
            .Where(entity => entity.Name == ObservedOwnerEntityName
                || entity.Name.StartsWith(Prefix + ":Observed:", StringComparison.Ordinal))
            .ToArray();

        if (!actual
            .ToHashSet()
            .SetEquals(expected))
        {
            throw Invalid("The installed observed inventory differs from its actually consumed source layouts.");
        }

        if (expected.Length == 0)
        {
            return;
        }

        if (definition.NativeFacts?.Indexes.Any(index => expected.Any(entity => entity.Name == index.EntityName)
            && (index.HasPrefixLengths
                || index.HasUnsupportedOptions
                || index.Filter is not null
                || index.FullText
                || index.Spatial
                || index.WithoutOverlaps)) is true)
        {
            throw Invalid("Installed observed lookup metadata cannot substitute prefixes or specialized indexes.");
        }

        var consumed = GraphInstalledObservedLayout.Sources(
            _definition
            ?? throw Invalid("Installed observed inventory requires its actual definition."));

        // WHY: Validate the captured indexed inventory before checking its incoming endpoint layouts.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < consumed.Count; index++)
        {
            var source = consumed[index];
            if (GraphSourceScope.RequiresOwnerImage(definition, source))
            {
                _ = InstalledObserved(AdmittedLayout(definition, source, GraphSourceScope.OwnerRole(source)));
            }
        }

        // WHY: The indexed source description determines which dependent endpoint layouts are consumed.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _sources.Count; index++)
        {
            var dependent = _sources[index];
            foreach (var (_, endpoint) in KeySlots(dependent))
            {
                if (endpoint.NavigationName is not null
                    && consumed.Any(source =>
                        source.Path == endpoint.PrincipalSourcePath
                        && source.Metadata.Name == endpoint.PrincipalEntityName))
                {
                    _ = InstalledObserved(ObservedLayout(definition, dependent, endpoint));
                }
            }
        }
    }

    /// <summary>Binds the complete physical locator and consumed local or incoming principal origins.</summary>
    internal static IReadOnlyList<AddressField> AddressFields(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => BindAddressFields(definition, source, complete: true, null);

    internal static IReadOnlyList<AddressField> NativeReadFields(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => BindAddressFields(
        definition,
        source,
        complete: true,
        null,
        includeDeclaredData: true);

    internal static IReadOnlyList<(IConventionProperty Origin, string Alias)> NativeReadLayout(
        GraphBoundDefinition definition,
        GraphBoundSource source
    ) => WithDeclaredData(
        AddressLayout(definition, source),
        definition
            .Sources
            .Where(candidate => ReferenceEquals(candidate.EntityType, source.EntityType))
            .SelectMany(candidate => candidate.Roles)
            .Where(role => role.Kind is GraphRoleKind.DataAssignment)
            .SelectMany(role => role.Properties));

    private static ReadOnlyCollection<(IProperty Origin, string Alias)> NativeReadLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    ) => WithDeclaredData(
        AddressLayout(definition, source),
        definition
            .Sources
            .Where(candidate => ReferenceEquals(candidate.Metadata, source.Metadata))
            .SelectMany(candidate => candidate.Roles)
            .Where(role => role.Kind is GraphRoleKind.DataAssignment)
            .SelectMany(role => role.Properties)
            .Select(property => property.Metadata));

    private static ReadOnlyCollection<(TProperty Origin, string Alias)> WithDeclaredData<TProperty>(
        IReadOnlyList<(TProperty Origin, string Alias)> address,
        IEnumerable<TProperty> data
    )
        where TProperty : class, IReadOnlyProperty
    {
        var result = address.ToList();
        var existing = address
            .Select(field => field.Origin)
            .ToHashSet(ReferenceEqualityComparer.Instance);

        var additional = data
            .Where(property => !existing.Contains(property))
            .Distinct()
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();

        // WHY: Assign each additional native field the alias derived from its exact position.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < additional.Length; index++)
        {
            result.Add((additional[index], "D" + index.ToString(CultureInfo.InvariantCulture)));
        }

        return result.AsReadOnly();
    }

    /// <summary>Describes one declared principal occurrence without granting a read or owning storage.</summary>
    internal static GraphObservedRelationLayout ObservedLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor dependentSource,
        GraphKeyDescriptor endpoint
    ) => GraphObservedRelationLayout.Bind(definition, dependentSource, endpoint);

    /// <summary>Describes a real admitted child and its exact declared owner without principal-read fiction.</summary>
    internal static GraphObservedRelationLayout AdmittedLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        GraphRoleDescriptor ownerRole
    ) => GraphObservedRelationLayout.Admitted(definition, source, ownerRole);

    internal IEntityType RequireAddressCarrier(
        GraphSourceDescriptor source
    )
    {
        var entity = Query(AddressEntityName(source.Metadata.Name));
        RequireOperational(entity, "Sequence", typeof(long));

        return entity;
    }

    /// <summary>Reuses the existing qualified Node allocator mappings without adding model fields.</summary>
    internal (IProperty OperationId, IProperty Sequence) ObservedOperationalFields()
    {
        var row = Query(NodeEntityName);
        RequireOperational(row, "OperationId", typeof(Guid));
        RequireOperational(row, "Sequence", typeof(long));

        return (row.FindProperty("OperationId")!, row.FindProperty("Sequence")!);
    }

    /// <summary>Selects the same finite fields before convention metadata becomes immutable.</summary>
    internal static IReadOnlyList<(IConventionProperty Origin, string Alias)> AddressLayout(
        GraphBoundDefinition definition,
        GraphBoundSource source
    )
    {
        var sources = definition.Sources.Where(candidate => ReferenceEquals(candidate.EntityType, source.EntityType));

        // WHY: The bound source list and metadata predicate are repeatable; this pass selects key fields.
        // ReSharper disable once PossibleMultipleEnumeration
        var keys = sources
            .SelectMany(KeySlots)
            .Select(item => new AddressKey<IConventionProperty>(
                item.Key.BindingKind,
                item
                    .Key
                    .Components
                    .Where(component => component.Property is not null)
                    .Select(component => component.Property!)
                    .ToArray(),
                item.Key.DependentForeignKey ?? []));

        // WHY: Re-read the unchanged bound source list to select version and incarnation fields separately.
        // ReSharper disable once PossibleMultipleEnumeration
        var roles = sources
            .SelectMany(candidate => candidate.Roles)
            .Where(role => role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)
            .SelectMany(role => role.Properties);

        // WHY: Re-read the unchanged bound source list to select its edge-kind fields separately.
        // ReSharper disable once PossibleMultipleEnumeration
        var kinds = sources
            .Select(candidate => candidate.EdgeKind)
            .OfType<IConventionProperty>();

        // WHY: An incoming alternate principal key can be absent from every local graph role.
        // Select it through the declared source occurrence, never through matching CLR/property names.
        var incoming = definition
            .Sources
            .SelectMany(KeySlots)
            .Select(item => item.Key)
            .Where(key => key.Navigation is not null
                && ReferenceEquals(key.PrincipalEntityType, source.EntityType)
                && key.PrincipalSource is { } principal
                && definition.Sources.Any(candidate => ReferenceEquals(candidate, principal))
                && ReferenceEquals(principal.EntityType, source.EntityType))
            .SelectMany(key => (key.PrincipalKey ?? []).Concat(key.CanonicalPrincipalKey ?? []));

        return AddressLayout(
            source.EntityType.FindPrimaryKey()
                ?.Properties
            ?? [],
            keys,
            roles.Concat(kinds),
            incoming);
    }

    private static ReadOnlyCollection<(IProperty Origin, string Alias)> AddressLayout(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source
    )
    {
        var sources = definition.Sources.Where(candidate => ReferenceEquals(candidate.Metadata, source.Metadata));

        // WHY: The unchanged source description and metadata predicate are repeatable; this pass selects keys.
        // ReSharper disable once PossibleMultipleEnumeration
        var keys = sources
            .SelectMany(KeySlots)
            .Select(item => new AddressKey<IProperty>(
                item.Key.BindingKind,
                item
                    .Key
                    .Components
                    .Where(component => component.Property is not null)
                    .Select(component => component.Property!.Metadata)
                    .ToArray(),
                item
                    .Key
                    .DependentForeignKey
                    .Select(property => property.Metadata)
                    .ToArray()));

        // WHY: Re-read the unchanged source description to select version and incarnation fields separately.
        // ReSharper disable once PossibleMultipleEnumeration
        var roles = sources
            .SelectMany(candidate => candidate.Roles)
            .Where(role => role.Kind is GraphRoleKind.Version or GraphRoleKind.Incarnation)
            .SelectMany(role => role.Properties)
            .Select(property => property.Metadata);

        // WHY: Re-read the unchanged source description to select its edge-kind fields separately.
        // ReSharper disable once PossibleMultipleEnumeration
        var kinds = sources
            .Select(candidate => candidate.EdgeKind?.Metadata)
            .OfType<IProperty>();

        var incoming = definition
            .Sources
            .SelectMany(KeySlots)
            .Select(item => item.Key)
            .Where(key => key.NavigationName is not null
                && key.PrincipalEntityName == source.Metadata.Name
                && definition.Sources.Any(candidate => candidate.Path == key.PrincipalSourcePath
                    && ReferenceEquals(candidate.Metadata, source.Metadata)))
            .SelectMany(key => key.PrincipalKey.Concat(key.CanonicalPrincipalKey))
            .Select(property => property.Metadata);

        return AddressLayout(
            source.Metadata.FindPrimaryKey()
                ?.Properties
            ?? [],
            keys,
            roles.Concat(kinds),
            incoming);
    }

    private static ReadOnlyCollection<(TProperty Origin, string Alias)> AddressLayout<TProperty>(
        IReadOnlyList<TProperty> locator,
        IEnumerable<AddressKey<TProperty>> keys,
        IEnumerable<TProperty> roles,
        IEnumerable<TProperty> incoming
    )
        where TProperty : class, IReadOnlyProperty
    {
        var selected = new HashSet<TProperty>(ReferenceEqualityComparer.Instance);

        foreach (var key in keys)
        {
            selected.UnionWith(
                key.Kind is GraphEndpointBindingKind.PrincipalJoin
                    ? key.Dependent
                    : key.Direct);
        }

        selected.UnionWith(roles);
        selected.UnionWith(incoming);
        selected.ExceptWith(locator);
        var result = new List<(TProperty Origin, string Alias)>(locator.Count + selected.Count);

        // WHY: Assign physical locator aliases from their exact indexed positions before appending extra fields.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < locator.Count; index++)
        {
            result.Add((locator[index], "L" + index.ToString(CultureInfo.InvariantCulture)));
        }

        var extras = selected
            .OrderBy(property => property.Name, StringComparer.Ordinal)
            .ToArray();

        // WHY: Assign sorted extra fields their exact positional aliases after the physical locator fields.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < extras.Length; index++)
        {
            result.Add((extras[index], "P" + index.ToString(CultureInfo.InvariantCulture)));
        }

        return result.AsReadOnly();
    }

    /// <summary>Lifts only physical NULL transport while preserving the original model property as origin.</summary>
    internal static Type AddressCarrierType(
        IReadOnlyProperty origin,
        bool nullable
    ) => nullable && origin.ClrType.IsValueType && Nullable.GetUnderlyingType(origin.ClrType) is null
        ? typeof(Nullable<>).MakeGenericType(origin.ClrType)
        : origin.ClrType;

    /// <summary>Validates the declared address-carrier layout against its source mapping.</summary>
    internal void ValidateAddresses(
        GraphModelDescriptor definition
    ) => ValidateAddresses(definition, null);

    /// <summary>Uses the actual scoped mapping source during cold capture without retaining that service.</summary>
    internal void ValidateAddresses(
        GraphModelDescriptor definition,
        ITypeMappingSource? mappings
    )
    {
        foreach (var source in definition.Sources.DistinctBy(source => source.Metadata))
        {
            if (StoreObjectIdentifier.Create(source.Metadata, StoreObjectType.Table) is not null
                && Model.FindEntityType(AddressEntityName(source.Metadata.Name)) is not null)
            {
                _ = BindAddressFields(definition, source, complete: false, mappings);
            }
        }
    }

    private static ReadOnlyCollection<AddressField> BindAddressFields(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        bool complete,
        ITypeMappingSource? mappings,
        bool includeDeclaredData = false
    )
    {
        if (!definition.Sources.Any(candidate => ReferenceEquals(candidate, source))
            || !ReferenceEquals(source.Metadata.Model, definition.Workset.Model)
            || source.Metadata.FindPrimaryKey() is not { } primary)
        {
            throw Invalid("A physical address carrier requires its actual source and complete primary key.");
        }

        var entity = definition.Workset.Query(definition.Workset.AddressEntityName(source.Metadata.Name));
        var layout = NativeReadLayout(definition, source);
        const int operationalFields = 3;
        var full = entity
                .GetProperties()
                .Count()
            != primary.Properties.Count + operationalFields;

        var required = complete || full
            ? layout.Count
            : primary.Properties.Count;

        if (entity.FindAnnotation(AnnotationName)
                ?.Value is not true
            || entity
                .GetForeignKeys()
                .Any()
            || entity
                .GetIndexes()
                .Any()
            || entity
                .GetProperties()
                .Count()
            != required + operationalFields)
        {
            throw Invalid("A physical address carrier differs from its finite source layout; regenerate the model.");
        }

        RequireOperational(entity, "Sequence", typeof(long));
        RequireOperational(entity, "ObservedInputMatch0", typeof(bool));
        RequireOperational(entity, "ObservedInputMatch1", typeof(bool));
        var fields = new AddressField[required];

        for (var index = 0; index < fields.Length; index++)
        {
            var item = layout[index];
            var carrier = entity.FindProperty(item.Alias)
                ?? throw Invalid("A physical address carrier lost an exact source alias; regenerate the model.");

            ValidateAddressField(definition, source, item.Origin, carrier, mappings);
            fields[index] = new AddressField(item.Origin, carrier);
        }

        return Array.AsReadOnly(
            includeDeclaredData
                ? fields
                : fields
                    .Where((_, index) =>
                        !layout[index]
                            .Alias
                            .StartsWith('D'))
                    .ToArray());
    }

    private static void ValidateAddressField(
        GraphModelDescriptor definition,
        GraphSourceDescriptor source,
        IProperty origin,
        IProperty carrier,
        ITypeMappingSource? mappings
    )
    {
        if (StoreObjectIdentifier.Create(source.Metadata, StoreObjectType.Table) is not { } table)
        {
            throw Invalid("A physical address carrier has no actual source table.");
        }

        var facts = definition.NativeFacts?.Properties.SingleOrDefault(candidate =>
            candidate.EntityName == origin.DeclaringType.Name
            && candidate.PropertyName == origin.Name
            && candidate.TableName == table.Name
            && candidate.Schema == table.Schema);

        if (!source
                .Metadata
                .GetProperties()
                .Contains(origin)
            || facts is null
            || origin.GetColumnName(table) != facts.ColumnName
            || carrier.GetColumnName() != carrier.Name
            || carrier.ClrType != AddressCarrierType(origin, facts.IsNullable)
            || carrier.IsNullable != facts.IsNullable)
        {
            throw Invalid("A physical address carrier lost its exact native source, type or NULL contract.");
        }

        var expected = AddressMapping(origin, mappings);
        var actual = AddressMapping(carrier, mappings);
        var columnType = origin.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value as string
            ?? expected.StoreType;

        if (columnType != facts.ColumnType
            || (actual.Converter?.ProviderClrType ?? actual.ClrType) != facts.ProviderClrType)
        {
            throw Invalid("A physical address carrier differs from its actual source mapping or converter.");
        }

        ValidateCopiedMapping(origin, carrier, expected, actual);

        // WHY: EF removes runtime collation annotations. The source's retained physical facts
        // still govern native equality; rich metadata is checked before that stripping boundary.
        // WHY: GetColumnType can return a cached mapping's earlier store type after an explicit
        // declaration changes. Inline-facet proof belongs to the current declaration, not that cache.
        var carrierDeclaration = carrier.FindAnnotation(RelationalAnnotationNames.ColumnType)
                ?.Value as string
            ?? actual.StoreType;

        var sameDeclaration = StringComparer.Ordinal.Equals(carrierDeclaration, facts.ColumnType);

        if (carrier.DeclaringType.Model is not RuntimeModel
            && !StringComparer.OrdinalIgnoreCase.Equals(carrier.GetCollation(), facts.Collation)
            && !(facts.CollationInColumnType && sameDeclaration && carrier.GetCollation() is null))
        {
            throw Invalid("A physical address carrier differs from its qualified native source collation.");
        }

        if (carrier.DeclaringType.Model is not RuntimeModel)
        {
            var characterSets = carrier
                .GetAnnotations()
                .Where(annotation =>
                    annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                    || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                .ToArray();

            // WHY: Native qualification can prove a facet inside the exact retained declaration.
            // An absent extra EF facet is valid only with that proof and byte-identical copied type.
            var inlineCharacterSet = facts.CharacterSetInColumnType && sameDeclaration && characterSets.Length == 0;

            if (facts.CharacterSet is { } characterSet
                ? !inlineCharacterSet
                && (characterSets.Length != 1
                    || characterSets[0].Name != characterSet.AnnotationName
                    || characterSets[0].Value is not string value
                    || !StringComparer.OrdinalIgnoreCase.Equals(value, characterSet.Value))
                : characterSets.Length != 0)
            {
                throw Invalid("A physical address carrier differs from its qualified native source character set.");
            }
        }
    }

    /// <summary>Checks an installed copied value domain against the already qualified Address carrier.</summary>
    internal static void ValidateCopiedField(
        IProperty origin,
        IProperty carrier,
        ITypeMappingSource? mappings
    )
    {
        if (origin.ClrType != carrier.ClrType
            || origin.IsNullable != carrier.IsNullable
            || carrier.GetColumnName() != carrier.Name)
        {
            throw Invalid("An installed observed field changed its copied source type, NULL contract or alias.");
        }

        var expected = AddressMapping(origin, mappings);
        var actual = AddressMapping(carrier, mappings);
        ValidateNativeMapping(carrier, expected, actual);

        // WHY: Native indexing may materialize an inferred facet on a stored field. Its
        // effective value domain must match; query-only carriers also preserve annotation absence.
        if ((carrier.GetMaxLength() ?? actual.Size) != (origin.GetMaxLength() ?? expected.Size)
            || (carrier.GetPrecision() ?? actual.Precision) != (origin.GetPrecision() ?? expected.Precision)
            || (carrier.GetScale() ?? actual.Scale) != (origin.GetScale() ?? expected.Scale)
            || (carrier.IsUnicode() ?? actual.IsUnicode) != (origin.IsUnicode() ?? expected.IsUnicode)
            || (carrier.IsFixedLength() ?? actual.IsFixedLength) != (origin.IsFixedLength() ?? expected.IsFixedLength))
        {
            throw Invalid("An installed observed field changed its effective copied source facets.");
        }

        if (carrier.DeclaringType.Model is not RuntimeModel)
        {
            var first = origin
                .GetAnnotations()
                .Where(annotation =>
                    annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                    || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                .Select(annotation => (annotation.Name, Value: annotation.Value as string))
                .OrderBy(item => item.Name, StringComparer.Ordinal)
                .ToArray();

            var second = carrier
                .GetAnnotations()
                .Where(annotation =>
                    annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                    || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
                .Select(annotation => (annotation.Name, Value: annotation.Value as string))
                .OrderBy(item => item.Name, StringComparer.Ordinal)
                .ToArray();

            if (!StringComparer.OrdinalIgnoreCase.Equals(origin.GetCollation(), carrier.GetCollation())
                || !first.SequenceEqual(second))
            {
                throw Invalid("An installed observed field changed its copied native character domain.");
            }
        }
    }

    private static void ValidateCopiedMapping(
        IProperty origin,
        IProperty carrier,
        RelationalTypeMapping expected,
        RelationalTypeMapping actual
    )
    {
        ValidateNativeMapping(carrier, expected, actual);

        if (carrier.GetMaxLength() != origin.GetMaxLength()
            || carrier.GetPrecision() != origin.GetPrecision()
            || carrier.GetScale() != origin.GetScale()
            || carrier.IsUnicode() != origin.IsUnicode()
            || carrier.IsFixedLength() != origin.IsFixedLength())
        {
            throw Invalid("A physical address carrier differs from its actual source mapping or converter.");
        }
    }

    private static void ValidateNativeMapping(
        IProperty carrier,
        RelationalTypeMapping expected,
        RelationalTypeMapping actual
    )
    {
        if (actual.StoreType != expected.StoreType
            || (actual.Converter?.ProviderClrType ?? actual.ClrType)
            != (expected.Converter?.ProviderClrType ?? expected.ClrType)
            || actual.DbType != expected.DbType
            || actual.Size != expected.Size
            || actual.Precision != expected.Precision
            || actual.Scale != expected.Scale
            || actual.IsUnicode != expected.IsUnicode
            || actual.IsFixedLength != expected.IsFixedLength
            || !SameCodec(expected.Converter, actual.Converter)
            || (carrier.GetValueConverter() is { } configured && !SameCodec(expected.Converter, configured)))
        {
            throw Invalid("A physical address carrier differs from its actual source mapping or converter.");
        }
    }

    private static RelationalTypeMapping AddressMapping(
        IProperty property,
        ITypeMappingSource? mappings
    ) => (property.FindTypeMapping() ?? mappings?.FindMapping(property)) as RelationalTypeMapping
        ?? throw Invalid("A physical address carrier requires an actual qualified relational property mapping.");

    private static bool SameCodec(
        ValueConverter? expected,
        ValueConverter? actual
    ) => expected is null
        ? actual is null
        : actual is not null
        && expected.ModelClrType == actual.ModelClrType
        && expected.ProviderClrType == actual.ProviderClrType
        && GraphDeclarationMerge.Equivalent(
            expected.ConvertToProviderExpression,
            actual.ConvertToProviderExpression)
        && GraphDeclarationMerge.Equivalent(
            expected.ConvertFromProviderExpression,
            actual.ConvertFromProviderExpression);

    /// <summary>Names one query-only scalar carrier without introducing a Host or installed storage address.</summary>
    internal static string LiteralEntityName(
        string identity,
        string sourcePath,
        string slot
    ) => Name(identity) + ":Literal:" + Name(sourcePath + "\0" + slot);

    /// <summary>Shares native scalar qualification between carrier reuse and manifest anchor selection.</summary>
    internal static bool MatchesLiteral(
        IReadOnlyProperty property,
        Type type,
        GraphNativeValueFacts native,
        CoreTypeMapping? selectedMapping
    )
    {
        if (property.ClrType != type
            || selectedMapping is not RelationalTypeMapping mapping)
        {
            return false;
        }

        var converter = mapping.Converter;

        if ((converter?.ModelClrType ?? mapping.ClrType) != type
            || !SameCodec(native.Converter, converter)
            || !StringComparer.OrdinalIgnoreCase.Equals(mapping.StoreType, native.ColumnType)
            || (converter?.ProviderClrType ?? mapping.ClrType) != native.ProviderClrType
            || (property.GetMaxLength() ?? mapping.Size) != native.MaxLength
            || (property.GetPrecision() ?? mapping.Precision) != native.Precision
            || (property.GetScale() ?? mapping.Scale) != native.Scale
            || (property.IsUnicode() ?? mapping.IsUnicode) != native.Unicode)
        {
            return false;
        }

        // WHY: Rich equality facets are checked before EF strips runtime annotations. Shape
        // verification then uses the retained native facts and the same live scalar mapping.
        if (property.DeclaringType.Model is RuntimeModel)
        {
            return true;
        }

        var characterSets = property
            .GetAnnotations()
            .Where(annotation =>
                annotation.Name.Contains("CharSet", StringComparison.Ordinal)
                || annotation.Name.Contains("CharacterSet", StringComparison.Ordinal))
            .ToArray();

        return StringComparer.OrdinalIgnoreCase.Equals(property.GetCollation(), native.Collation)
            && (native.CharacterSet is { } characterSet
                ? characterSets.Length == 1
                && characterSets[0].Name == characterSet.AnnotationName
                && characterSets[0].Value is string value
                && StringComparer.OrdinalIgnoreCase.Equals(value, characterSet.Value)
                : characterSets.Length == 0);
    }

    /// <summary>Shares exact bound key-slot origins with qualified carrier construction.</summary>
    internal static IEnumerable<(string Slot, GraphBoundKey Key)> KeySlots(
        GraphBoundSource source
    ) => KeySlots<GraphBoundKey, GraphBoundRole>(
        [source.GraphKey, source.Key, source.SourceKey, source.TargetKey],
        source.Roles,
        static role => role.KeyBinding);

    /// <summary>Shares the same key-slot origins with generated-model anchor publication.</summary>
    internal static IEnumerable<(string Slot, GraphKeyDescriptor Key)> KeySlots(
        GraphSourceDescriptor source
    ) => KeySlots<GraphKeyDescriptor, GraphRoleDescriptor>(
        [source.GraphKey, source.Key, source.SourceKey, source.TargetKey],
        source.Roles,
        static role => role.KeyBinding);

    private static IEnumerable<(string Slot, TKey Key)> KeySlots<TKey, TRole>(
        IReadOnlyList<TKey?> keys,
        IReadOnlyList<TRole> roles,
        Func<TRole, TKey?> select
    )
        where TKey : class
    {
        for (var index = 0; index < keys.Count; index++)
        {
            if (keys[index] is { } key)
            {
                yield return (index switch { 0 => "Graph", 1 => "Identity", 2 => "Source", _ => "Target" }, key);
            }
        }

        for (var index = 0; index < roles.Count; index++)
        {
            if (select(roles[index]) is { } role)
            {
                yield return ("Role" + index.ToString(CultureInfo.InvariantCulture), role);
            }
        }
    }

    /// <summary>Finds only the carrier belonging to this exact original key and literal component.</summary>
    internal static IProperty? LiteralAnchor(
        GraphModelDescriptor definition,
        GraphKeyDescriptor key,
        GraphKeyComponentDescriptor component
    )
    {
        if (component.Literal is null
            || !key.Components.Any(candidate => ReferenceEquals(candidate, component)))
        {
            return null;
        }

        // WHY: Search the indexed source description for this exact key's original literal carrier.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < definition.Sources.Count; index++)
        {
            var source = definition.Sources[index];
            foreach (var candidate in KeySlots(source))
            {
                if (!ReferenceEquals(candidate.Key, key))
                {
                    continue;
                }

                var name = LiteralEntityName(definition.Identity, source.Path, candidate.Slot);
                var entity = source.Metadata.Model.FindEntityType(name);

                if (entity is null)
                {
                    return null;
                }

                var property = entity.FindProperty("V" + component.Index.ToString(CultureInfo.InvariantCulture));

                if (entity.FindAnnotation(AnnotationName)
                        ?.Value is not true
                    || entity.GetTableName() is not null
                    || entity.GetViewName() is not null
                    || entity.FindPrimaryKey() is not null)
                {
                    throw Invalid("A literal scalar carrier differs from its exact query-only key coordinate.");
                }

                if (property is not null
                    && (property.ClrType != component.ClrType || property.IsNullable))
                {
                    throw Invalid("A literal scalar carrier lost its required native component type.");
                }

                return property;
            }
        }

        return null;
    }

    internal void Validate(
        IReadOnlyList<GraphSourceDescriptor> sources
    )
    {
        var header = Query(HeaderEntityName);

        foreach (var name in new[]
            {
                "GraphExists",
                "SourceExists",
                "TargetExists",
                "Reachable",
                "EndpointIntegrityValid",
            })
        {
            RequireOperational(header, name, typeof(bool));
        }

        var key = sources.FirstOrDefault(source =>
                source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            ?.Key;

        if (key is null)
        {
            return;
        }

        var graph = sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        var query = Query(NodeEntityName);
        RequireOperational(query, "OperationId", typeof(Guid));
        RequireOperational(query, "Sequence", typeof(long));
        Components(query, "G", graph);
        Components(query, "K", key);

        // WHY: Inspect indexed sources for the existing Edge address carriers and their complete locators.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < sources.Count; sourceIndex++)
        {
            var source = sources[sourceIndex];

            if (source.Kind is not GraphSourceKind.Edge
                || source.Metadata.FindPrimaryKey() is not { } locator)
            {
                continue;
            }

            var address = Query(AddressEntityName(source.Metadata.Name));
            RequireOperational(address, "Sequence", typeof(long));

            for (var index = 0; index < locator.Properties.Count; index++)
            {
                RequireProperty(
                    address,
                    "L" + index.ToString(CultureInfo.InvariantCulture),
                    locator.Properties[index].ClrType);
            }
        }

        if (!IsInstalled)
        {
            return;
        }

        var owner = Model.FindEntityType(OwnerEntityName)!;
        var scope = (graph?.Components.Select((_, index) =>
                    "G" + index.ToString(CultureInfo.InvariantCulture))
                ?? [])
            .Prepend("OperationId")
            .ToArray();

        var physicalScope = owner
                .FindPrimaryKey()
                ?.Properties
                .Select(property => property.Name)
                .ToArray()
            ?? throw Invalid("An installed workset owner has no complete operation identity.");

        if (!physicalScope.SequenceEqual(scope)
            && physicalScope is not ["OperationId"])
        {
            throw Invalid("An installed workset owner changed its qualified operation identity.");
        }

        RequireKey(owner, physicalScope);
        var identity = physicalScope
            .Concat(
                key.Components.Select((_, index) =>
                    "K" + index.ToString(CultureInfo.InvariantCulture)))
            .ToArray();

        foreach (var name in new[] { VisitedEntityName, CurrentEntityName, NextEntityName })
        {
            var entity = Model.FindEntityType(name) ?? throw Invalid("An installed workset role is missing.");
            var sequence = physicalScope
                .Append("Sequence")
                .ToArray();

            var primary = entity
                .FindPrimaryKey()
                ?.Properties
                .Select(property => property.Name)
                .ToArray();

            var sequenceIdentity = primary is not null && primary.SequenceEqual(sequence);
            RequireKey(
                entity,
                sequenceIdentity
                    ? sequence
                    : identity);

            var continuationPresent = sequenceIdentity
                || entity
                    .GetIndexes()
                    .Any(index => index.IsUnique
                        && index
                            .Properties
                            .Select(property => property.Name)
                            .SequenceEqual(sequence));

            var ownershipPresent = entity
                .GetForeignKeys()
                .Any(foreignKey => foreignKey.PrincipalEntityType == owner
                    && foreignKey
                        .Properties
                        .Select(property => property.Name)
                        .SequenceEqual(physicalScope)
                    && foreignKey
                        .PrincipalKey
                        .Properties
                        .Select(property => property.Name)
                        .SequenceEqual(physicalScope));

            if (!continuationPresent
                || !ownershipPresent)
            {
                throw Invalid("Installed workspace ownership or continuation metadata is incomplete.");
            }
        }
    }

    private IEntityType Query(
        string name
    )
    {
        var entity = Model.FindEntityType(name) ?? throw Invalid("A predeclared graph query row is missing.");

        // WHY: RuntimeEntityType omits the mutable/convention keyless flag after EF validates the model.
        if (entity.ClrType != typeof(Dictionary<string, object>)
            || entity.FindPrimaryKey() is not null
            || entity
                .GetKeys()
                .Any()
            || entity is IMutableEntityType { IsKeyless: false }
            || entity is IConventionEntityType { IsKeyless: false }
            || entity.GetTableName() is not null
            || entity.GetViewName() is not null)
        {
            throw Invalid("A graph query-only row acquired an incompatible physical or CLR mapping.");
        }

        // WHY: These roots project an already admitted population. A Host filter on the
        // internal carrier would silently narrow that population and invalidate exact counts.
        for (IReadOnlyEntityType? current = entity; current is not null; current = current.BaseType)
        {
            if (current.GetDeclaredQueryFilters()
                    .Count
                != 0)
            {
                throw Invalid("A graph query-only row cannot acquire a Host query filter.");
            }
        }

        return entity;
    }

    private static void Components(
        IEntityType entity,
        string prefix,
        GraphKeyDescriptor? key
    )
    {
        if (key is null)
        {
            return;
        }

        for (var index = 0; index < key.Components.Count; index++)
        {
            RequireProperty(
                entity,
                prefix + index.ToString(CultureInfo.InvariantCulture),
                key.Components[index].ClrType);
        }
    }

    private static void RequireProperty(
        IEntityType entity,
        string name,
        Type type
    )
    {
        if (entity.FindProperty(name) is not { } property
            || property.ClrType != type
            || property.IsNullable)
        {
            throw Invalid("A graph query-row component differs from its declared typed shape.");
        }
    }

    internal static void RequireOperational(
        IEntityType entity,
        string name,
        Type type
    )
    {
        RequireProperty(entity, name, type);
        var property = entity.FindProperty(name)!;

        if (property.FindAnnotation(OperationalAnnotationName)
                ?.Value is not true
            || (property.GetProviderClrType() is { } provider && provider != type)
            || (property.GetValueConverter() is { } converter && converter.ProviderClrType != type))
        {
            throw Invalid("A private workset operational field inherited a host representation.");
        }
    }

    private static void RequireKey(
        IEntityType entity,
        IReadOnlyList<string> identity
    )
    {
        var key = entity.FindPrimaryKey();

        if (entity.GetTableName() is null
            || key is null
            || entity is IMutableEntityType { IsKeyless: true }
            || entity is IConventionEntityType { IsKeyless: true }
            || !key
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(identity))
        {
            throw Invalid("An installed workset identity differs from its full operation and graph scope.");
        }
    }

    private static GraphMappingException Invalid(
        string message
    ) => new(GraphMappingFailureReason.InvalidManifest, message);

    internal static string Name(
        string identity
    ) => "Doka.Graph.Workset."
        + Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(identity)));

    /// <summary>Associates one finite source field with its query-only model carrier, never a raw operand.</summary>
    internal sealed record AddressField(
        IProperty Origin,
        IProperty Carrier
    );

    private sealed record AddressKey<TProperty>(
        GraphEndpointBindingKind Kind,
        IReadOnlyList<TProperty> Direct,
        IReadOnlyList<TProperty> Dependent
    )
        where TProperty : class, IReadOnlyProperty;
}
