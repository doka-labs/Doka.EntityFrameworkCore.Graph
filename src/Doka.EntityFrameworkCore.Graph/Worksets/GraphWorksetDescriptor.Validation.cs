namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphWorksetDescriptor
{
    internal void Validate(
        IReadOnlyList<GraphSourceDescriptor> sources
    )
    {
        ValidateQueryHeader();
        var key = sources.FirstOrDefault(source =>
                source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            ?.Key;

        if (key is null)
        {
            return;
        }

        var graph = sources.FirstOrDefault(source => source.GraphKey is not null)
            ?.GraphKey;

        ValidateQueryNode(graph, key);
        ValidateQueryAddresses(sources);

        if (IsInstalled)
        {
            ValidateInstalledNodes(graph, key);
        }
    }

    /// <summary>Checks the query-only operation header before any source-dependent carrier is examined.</summary>
    private void ValidateQueryHeader()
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
    }

    /// <summary>Checks the complete graph and node coordinates of the ordinary query carrier.</summary>
    private void ValidateQueryNode(
        GraphKeyDescriptor? graph,
        GraphKeyDescriptor key
    )
    {
        var query = Query(NodeEntityName);
        RequireOperational(query, "OperationId", typeof(Guid));
        RequireOperational(query, "Sequence", typeof(long));
        Components(query, "G", graph);
        Components(query, "K", key);
    }

    /// <summary>Checks every existing edge carrier against its complete physical locator.</summary>
    private void ValidateQueryAddresses(
        IReadOnlyList<GraphSourceDescriptor> sources
    )
    {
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

            // WHY: Each carrier alias is the ordinal of the corresponding locator component.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < locator.Properties.Count; index++)
            {
                RequireProperty(
                    address,
                    "L" + index.ToString(CultureInfo.InvariantCulture),
                    locator.Properties[index].ClrType);
            }
        }
    }

    /// <summary>Checks installed role keys and continuation ownership after query carriers have passed.</summary>
    private void ValidateInstalledNodes(
        GraphKeyDescriptor? graph,
        GraphKeyDescriptor key
    )
    {
        var owner = Model.FindEntityType(OwnerEntityName)!;
        var physicalScope = RequireInstalledScope(owner, graph);
        var identity = physicalScope
            .Concat(
                key.Components.Select((_, index) =>
                    "K" + index.ToString(CultureInfo.InvariantCulture)))
            .ToArray();

        foreach (var name in new[] { VisitedEntityName, CurrentEntityName, NextEntityName })
        {
            ValidateInstalledNode(name, owner, physicalScope, identity);
        }
    }

    /// <summary>Returns only the existing owner identity after its graph-scope contract is verified.</summary>
    private static string[] RequireInstalledScope(
        IEntityType owner,
        GraphKeyDescriptor? graph
    )
    {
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

        return physicalScope;
    }

    /// <summary>Checks one installed node role with the same captured identity for both metadata predicates.</summary>
    private void ValidateInstalledNode(
        string name,
        IEntityType owner,
        IReadOnlyList<string> physicalScope,
        IReadOnlyList<string> identity
    )
    {
        // WHY: Keep the continuation and ownership predicates together to share their one role-local capture.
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
}
