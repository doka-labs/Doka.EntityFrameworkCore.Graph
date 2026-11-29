namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Selects mapped properties consumed by graph roles and storage qualification.</summary>
internal static class GraphModelFactSelection
{
    private static readonly PresenceCondition s_emptyPresence = new([], []);

    internal static IReadOnlyList<IReadOnlyProperty> SelectedProperties(
        GraphBoundDefinition definition
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();

        // WHY: Keep ordered index access to collect the frozen source footprint in its existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < definition.Sources.Count; sourceIndex++)
        {
            var source = definition.Sources[sourceIndex];
            AddSourceProperties(
                properties,
                source.EntityType,
                new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                    .Concat(source.Roles.Select(role => role.KeyBinding))
                    .OfType<GraphBoundKey>()
                    .Select(key => new ConsumedKey(
                        key.Properties,
                        key.DependentForeignKey ?? [],
                        key.PrincipalKey ?? [],
                        key.CanonicalPrincipalKey ?? [])),
                source.Order.Select(order => order.Property),
                source.Roles.SelectMany(role => role.Properties),
                source.EdgeKind,
                source
                    .Roles
                    .Select(role => role.Navigation)
                    .OfType<IReadOnlyNavigation>());

            if (source.PrivateProofs is not null)
            {
                AddProof(
                    properties,
                    source.EntityType.Model,
                    GraphConstraintReconciler.ProofEntityName(definition.Identity, source.Path));
            }
        }

        if (definition.PrivateInstanceProofs is not null
            && (definition.Sources.Count == 0
                ? null
                : definition.Sources[0].EntityType.Model) is { } model)
        {
            AddProof(properties, model, GraphConstraintReconciler.ProofEntityName(definition.Identity, null));
        }

        if (definition.Adjacency is { } adjacency)
        {
            properties.UnionWith(adjacency.Tables.Values.SelectMany(entity => entity.GetProperties()));
            properties.UnionWith(adjacency.Originals.SelectMany(original => original.Principal));
            properties.UnionWith(adjacency.Endpoints.SelectMany(endpoint => endpoint.Principal));
        }

        foreach (var dependency in definition.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            // WHY: A finite dependency declaration covers all mapped writes, not guessed predicate columns.
            properties.UnionWith(dependency.EntityType.GetProperties());
            properties.UnionWith(PhysicalLocator(dependency.EntityType));
            properties.UnionWith(dependency.DomainKey.Properties);
            properties.UnionWith(
                dependency
                    .EntityType
                    .GetForeignKeys()
                    .SelectMany(key => key.Properties));

            properties.UnionWith(
                dependency
                    .EntityType
                    .GetForeignKeys()
                    .SelectMany(key => key.PrincipalKey.Properties));
        }

        properties.UnionWith(
            GraphWorksetDescriptor
                .InstalledObservedEntitiesFor(definition)
                .Concat(GraphWorksetDescriptor.InstalledResultStorageEntitiesFor(definition))
                .Concat(GraphWorksetDescriptor.NodeStorageEntitiesFor(definition))
                .SelectMany(entity => entity.GetProperties()));

        foreach (var index in definition.NodeIndexes)
        {
            foreach (var source in index.Sources)
            {
                properties.UnionWith(source.Properties);
            }

            if (index.Tables is { } tables)
            {
                var indexModel = definition.Sources[0].EntityType.Model;
                properties.UnionWith(
                    new[] { tables.HeaderEntityName, tables.GenerationEntityName, tables.NodeEntityName }
                        .SelectMany(name => indexModel.FindEntityType(name)!.GetProperties()));
            }
            else if (index.RevisionOwner is { } owner)
            {
                properties.UnionWith(
                    definition
                        .Sources[0]
                        .EntityType
                        .Model
                        .FindEntityType(owner.EntityName)!
                        .GetProperties());
            }
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }

    internal static IReadOnlyList<IReadOnlyProperty> SelectedProperties(
        GraphModelDescriptor descriptor
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();

        // WHY: Keep ordered index access to collect the frozen source footprint in its existing order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < descriptor.Sources.Count; sourceIndex++)
        {
            var source = descriptor.Sources[sourceIndex];
            properties.UnionWith(SelectedProperties(source));

            if (source.PrivateProofs is not null)
            {
                AddProof(
                    properties,
                    source.Metadata.Model,
                    GraphConstraintReconciler.ProofEntityName(descriptor.Identity, source.Path));
            }
        }

        if (descriptor.PrivateInstanceProofs is not null
            && (descriptor.Sources.Count == 0
                ? null
                : descriptor.Sources[0].Metadata.Model) is { } model)
        {
            AddProof(properties, model, GraphConstraintReconciler.ProofEntityName(descriptor.Identity, null));
        }

        if (descriptor.Adjacency is { } adjacency)
        {
            var adjacencyModel = descriptor.Sources[0].Metadata.Model;
            properties.UnionWith(
                adjacency.Tables.SelectMany(table =>
                    adjacencyModel.FindEntityType(table.EntityName)!.GetProperties()));

            properties.UnionWith(
                adjacency
                    .Originals
                    .SelectMany(original => original.ScopedPrincipalTuple)
                    .Select(property => property.Metadata));

            properties.UnionWith(
                adjacency
                    .Endpoints
                    .SelectMany(endpoint => endpoint.PrincipalTuple)
                    .Select(property => property.Metadata));
        }

        foreach (var dependency in descriptor.HostReadProofs.SelectMany(proof => proof.Dependencies))
        {
            properties.UnionWith(dependency.WriteProperties.Select(property => property.Metadata));
            properties.UnionWith(dependency.PhysicalLocator.Select(property => property.Metadata));
            properties.UnionWith(dependency.DomainKey.Properties.Select(property => property.Metadata));
            properties.UnionWith(
                dependency
                    .Metadata
                    .GetForeignKeys()
                    .SelectMany(key => key.Properties));

            properties.UnionWith(
                dependency
                    .Metadata
                    .GetForeignKeys()
                    .SelectMany(key => key.PrincipalKey.Properties));
        }

        properties.UnionWith(
            descriptor
                .Workset
                .InstalledObservedEntities
                .Concat(descriptor.Workset.InstalledResultStorageEntities)
                .Concat(descriptor.Workset.NodeStorageEntities)
                .SelectMany(entity => entity.GetProperties()));

        foreach (var index in descriptor.NodeIndexes)
        {
            properties.UnionWith(
                index
                    .Sources
                    .SelectMany(source => source.Properties)
                    .Select(property => property.Metadata));

            properties.UnionWith(
                index
                    .StorageEntities(descriptor.Sources[0].Metadata.Model)
                    .SelectMany(entity => entity.GetProperties()));
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }

    /// <summary>Shares one source's consumed write footprint with native facts and proof-domain routing.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> SelectedProperties(
        GraphSourceDescriptor source
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();
        AddSourceProperties(
            properties,
            source.Metadata,
            new[] { source.GraphKey, source.Key, source.SourceKey, source.TargetKey }
                .Concat(source.Roles.Select(role => role.KeyBinding))
                .OfType<GraphKeyDescriptor>()
                .Select(key => new ConsumedKey(
                    key.Properties.Select(property => property.Metadata),
                    key.DependentForeignKey.Select(property => property.Metadata),
                    key.PrincipalKey.Select(property => property.Metadata),
                    key.CanonicalPrincipalKey.Select(property => property.Metadata))),
            source.Order.Select(order => order.Property.Metadata),
            source.Roles.SelectMany(role => role.Properties.Select(property => property.Metadata)),
            source.EdgeKind?.Metadata,
            source
                .Roles
                .Where(role => role.NavigationName is not null)
                .Select(role => source.Metadata.FindNavigation(role.NavigationName!))
                .OfType<IReadOnlyNavigation>());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }

    /// <summary>Owns the source footprint once for convention and finalized EF metadata.</summary>
    private static void AddSourceProperties(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyEntityType metadata,
        IEnumerable<ConsumedKey> keys,
        IEnumerable<IReadOnlyProperty> order,
        IEnumerable<IReadOnlyProperty> roles,
        IReadOnlyProperty? edgeKind,
        IEnumerable<IReadOnlyNavigation> navigations
    )
    {
        properties.UnionWith(PhysicalLocator(metadata));

        foreach (var key in keys)
        {
            properties.UnionWith(key.Mapped);
            properties.UnionWith(key.Dependent);
            properties.UnionWith(key.Principal);
            properties.UnionWith(key.CanonicalPrincipal);
        }

        properties.UnionWith(order);
        properties.UnionWith(roles);

        if (edgeKind is not null)
        {
            properties.Add(edgeKind);
        }

        foreach (var navigation in navigations)
        {
            AddNavigation(properties, navigation);
        }

        AddQueryFilters(properties, metadata);
        properties.UnionWith(ImplicitPresenceProperties(metadata));

        if (metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            // WHY: EF consumes typed-root discrimination even without an explicit Graph filter.
            properties.Add(discriminator);
        }
    }

    /// <summary>Selects instance identity and participation inputs without unrelated proof/data roles.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> ParticipationProperties(
        GraphSourceDescriptor source
    )
    {
        var properties = new HashSet<IReadOnlyProperty>();

        if (source.GraphKey is { } graphKey)
        {
            properties.UnionWith(graphKey.Properties.Select(property => property.Metadata));
        }

        if (source.Key is { } key)
        {
            properties.UnionWith(key.Properties.Select(property => property.Metadata));
        }

        // WHY: Keep ordered index access to collect selected filter properties in their stored role order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < source.Roles.Count; index++)
        {
            var role = source.Roles[index];

            if (role.Kind is GraphRoleKind.SourceFilter)
            {
                properties.UnionWith(role.Properties.Select(property => property.Metadata));
            }
        }

        AddQueryFilters(properties, source.Metadata);
        properties.UnionWith(ImplicitPresenceProperties(source.Metadata));

        if (source.Metadata.FindDiscriminatorProperty() is { } discriminator)
        {
            properties.Add(discriminator);
        }

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        return Array.AsReadOnly(properties.ToArray());
    }

    /// <summary>Selects the physical address actually consumed by bounded source and writer reads.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> PhysicalLocator(
        IReadOnlyEntityType entity
    ) => entity.FindPrimaryKey()
            ?.Properties
        ?? entity
            .GetKeys()
            .FirstOrDefault()
            ?.Properties
        ?? [];

    /// <summary>Selects the actual row-sharing inputs used by EF's optional-dependent presence condition.</summary>
    internal static IReadOnlyList<IReadOnlyProperty> ImplicitPresenceProperties(
        IReadOnlyEntityType entity
    )
    {
        var condition = ImplicitPresence(entity);

        if (condition.Required.Count == 0)
        {
            return condition.AnyNonNull.Count == 0
                ? Array.Empty<IReadOnlyProperty>()
                : condition.AnyNonNull;
        }

        return condition.AnyNonNull.Count == 0
            ? condition.Required
            : Array.AsReadOnly(
                condition
                    .Required
                    .Concat(condition.AnyNonNull)

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray());
    }

    /// <summary>Preserves EF's required conjunction and nullable alternatives at their sole fact owner.</summary>
    internal static PresenceCondition ImplicitPresence(
        IReadOnlyEntityType entity
    )
    {
        if (entity.FindDiscriminatorProperty() is not null
            || entity.FindPrimaryKey() is null
            || entity.GetRootType() != entity
            || entity.GetMappingStrategy() is "TPC"
            || StoreObjectIdentifier.Create(entity, StoreObjectType.Table) is not { } table)
        {
            return s_emptyPresence;
        }

        if (entity
            .FindRowInternalForeignKeys(table)
            .All(static key => !key.IsUnique))
        {
            return s_emptyPresence;
        }

        var principals = new HashSet<IReadOnlyEntityType>();
        var optional = new Dictionary<IReadOnlyEntityType, bool>();

        if (!IsOptional(entity))
        {
            return s_emptyPresence;
        }

        AddPrincipals(entity);
        var nonKey = entity
            .GetProperties()
            .Where(property => !property.IsPrimaryKey()
                && property.GetColumnName(table) is not null)
            .ToArray();

        var unshared = nonKey
            .Where(property => principals.All(principal => principal
                .GetProperties()
                .All(candidate => candidate.GetColumnName(table) != property.GetColumnName(table))))
            .ToArray();

        var required = nonKey
            .Where(property => !property.IsNullable)
            .ToArray();

        var alternatives = unshared.Length > 0 && unshared.All(property => property.IsNullable)
            ? unshared
            : [];

        return required.Length == 0 && alternatives.Length == 0
            ? s_emptyPresence
            : new PresenceCondition(Array.AsReadOnly(required), Array.AsReadOnly(alternatives));

        bool IsOptional(
            IReadOnlyEntityType current
        )
        {
            if (optional.TryGetValue(current, out var captured))
            {
                return captured;
            }

            // WHY: Cold convention capture must not create or finalize a relational model.
            // EF propagates optionality through the actual unique row-internal FK graph;
            // any required path from a present principal keeps this population required.
            optional.Add(current, false);
            var links = current
                .FindRowInternalForeignKeys(table)
                .Where(key => key.IsUnique)
                .ToArray();

            var result = links.Length > 0
                && links.All(key => !key.IsRequiredDependent
                    || IsOptional(key.PrincipalEntityType));

            optional[current] = result;

            return result;
        }

        void AddPrincipals(
            IReadOnlyEntityType current
        )
        {
            foreach (var link in current
                .FindRowInternalForeignKeys(table)
                .Where(key => key.IsUnique))
            {
                if (principals.Add(link.PrincipalEntityType))
                {
                    AddPrincipals(link.PrincipalEntityType);
                }
            }
        }
    }

    private static void AddNavigation(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyNavigation navigation
    )
    {
        properties.UnionWith(navigation.ForeignKey.Properties);
        properties.UnionWith(navigation.ForeignKey.PrincipalKey.Properties);
    }

    private static void AddQueryFilters(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyEntityType source
    )
    {
        // WHY: EF applies base-declared and named filters to participation even when no
        // Graph WhereSource role exists. Their actual row inputs share the role-expression reader.
        for (var declaring = source; declaring is not null; declaring = declaring.BaseType)
        {
            foreach (var filter in declaring.GetDeclaredQueryFilters())
            {
                if (filter.Expression is { } expression)
                {
                    var inputs = new GraphExpressionProperties(source, expression.Parameters[0]);
                    inputs.Visit(expression.Body);
                    properties.UnionWith(inputs.Properties);
                }
            }
        }
    }

    private static void AddProof(
        HashSet<IReadOnlyProperty> properties,
        IReadOnlyModel model,
        string entityName
    )
    {
        if (model.FindEntityType(entityName) is { } entity)
        {
            properties.UnionWith(entity.GetProperties());
        }
    }

    /// <summary>Projects lifecycle-specific key metadata into the shared consumed-property rules.</summary>
    private readonly record struct ConsumedKey(
        IEnumerable<IReadOnlyProperty> Mapped,
        IEnumerable<IReadOnlyProperty> Dependent,
        IEnumerable<IReadOnlyProperty> Principal,
        IEnumerable<IReadOnlyProperty> CanonicalPrincipal
    );

    /// <summary>Describes mapped presence inputs; native producers qualify their actual facts separately.</summary>
    internal sealed record PresenceCondition(
        IReadOnlyList<IReadOnlyProperty> Required,
        IReadOnlyList<IReadOnlyProperty> AnyNonNull
    );
}
