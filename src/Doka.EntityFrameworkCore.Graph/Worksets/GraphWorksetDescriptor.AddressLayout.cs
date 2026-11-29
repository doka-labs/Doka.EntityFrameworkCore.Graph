namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphWorksetDescriptor
{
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

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
    }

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
