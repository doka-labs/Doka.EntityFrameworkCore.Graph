namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns the closed immutable adjacency layout without a context, allocator or current generation.</summary>
internal sealed class GraphAdjacencyDescriptor
{
    internal const string AnnotationName = "Doka:Graph:Adjacency";
    internal const string OperationalAnnotationName = "Doka:Graph:AdjacencyOperational";

    internal const string GuardedOriginalProvider = "Doka:Graph:GuardedOriginalProvider";

    internal GraphAdjacencyDescriptor(
        GraphAdjacencyDeclaration declaration,
        IReadOnlyList<GraphAdjacencyTableDescriptor> tables,
        IReadOnlyList<GraphAdjacencyOriginalDescriptor> originals,
        IReadOnlyList<GraphAdjacencyEndpointWitnessDescriptor> endpoints,
        GraphStorageShape? storageShape = null,
        IReadOnlyList<GraphStorageCheckFacts>? checks = null
    )
    {
        Declaration = declaration;
        Tables = Freeze(tables);
        Originals = Freeze(originals);
        Endpoints = Freeze(endpoints);
        StorageShape = storageShape;
        Checks = Freeze(checks ?? []);
    }

    internal GraphAdjacencyDeclaration Declaration { get; }
    internal IReadOnlyList<GraphAdjacencyTableDescriptor> Tables { get; }
    internal IReadOnlyList<GraphAdjacencyOriginalDescriptor> Originals { get; }
    internal IReadOnlyList<GraphAdjacencyEndpointWitnessDescriptor> Endpoints { get; }
    internal GraphStorageShape? StorageShape { get; }
    internal IReadOnlyList<GraphStorageCheckFacts> Checks { get; }

    /// <summary>Keeps edge ownership restrictive when the mapped provider installs explicit cleanup.</summary>
    internal static DeleteBehavior OriginalDelete(
        IReadOnlyModel model,
        string providerName
    ) => model.FindAnnotation(GuardedOriginalProvider)
            ?.Value is string provider
        && provider == providerName
            ? DeleteBehavior.Restrict
            : DeleteBehavior.Cascade;

    internal GraphAdjacencyDescriptor Rebind(
        IModel model,
        string providerName
    )
    {
        RequireRoles();
        RequireTables(model);

        // WHY: Use indexed traversal of the original list to validate captured tables and witnesses before rebinding
        // the adjacency descriptor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var originalIndex = 0; originalIndex < Originals.Count; originalIndex++)
        {
            var original = Originals[originalIndex];

            ValidateWitness(
                model,
                original.ScopedPrincipalTuple,
                original.WitnessTuple,
                original.PrincipalTable,
                OriginalDelete(model, providerName));
        }

        var compactNodeMap = Tables.FirstOrDefault(table => table.Role is GraphAdjacencyTableRole.CompactNode)
            ?.EntityName;

        // WHY: Use indexed traversal of the endpoint list to validate captured tables and witnesses before rebinding
        // the adjacency descriptor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var endpointIndex = 0; endpointIndex < Endpoints.Count; endpointIndex++)
        {
            var endpoint = Endpoints[endpointIndex];

            ValidateWitness(
                model,
                endpoint.PrincipalTuple,
                endpoint.WitnessTuple,
                endpoint.PrincipalTable,
                GraphAdjacencyEndpointDeletion.For(
                    providerName,
                    endpoint.WitnessTuple.Count > 0 && endpoint.WitnessTuple[0].EntityName == compactNodeMap));
        }

        return new GraphAdjacencyDescriptor(
            Declaration,
            Tables,
            Originals
                .Select(original => original.Rebind(model))
                .ToArray(),
            Endpoints
                .Select(endpoint => endpoint.Rebind(model))
                .ToArray(),
            StorageShape,
            Checks);
    }

    private void RequireRoles()
    {
        var roles = Tables
            .Select(table => table.Role)
            .ToHashSet();

        if (roles.Count != Tables.Count
            || !roles.Contains(GraphAdjacencyTableRole.Scope)
            || !roles.Contains(GraphAdjacencyTableRole.Generation)
            || roles.Contains(GraphAdjacencyTableRole.SimpleArc)
            == (roles.Contains(GraphAdjacencyTableRole.MultiOwner)
                || roles.Contains(GraphAdjacencyTableRole.MultiArc))
            || roles.Contains(GraphAdjacencyTableRole.MultiOwner) != roles.Contains(GraphAdjacencyTableRole.MultiArc)
            || (!Declaration.CompactNodes && roles.Contains(GraphAdjacencyTableRole.CompactNode))
            || (!Declaration.CompactOriginals && roles.Contains(GraphAdjacencyTableRole.CompactOriginal)))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The selected adjacency family omits or duplicates a required closed table role.");
        }
    }

    private void RequireTables(
        IModel model
    )
    {
        // WHY: Use indexed traversal of the table list to validate captured tables and witnesses before rebinding the
        // adjacency descriptor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var tableIndex = 0; tableIndex < Tables.Count; tableIndex++)
        {
            var table = Tables[tableIndex];

            var entity = model.FindEntityType(table.EntityName)
                ?? throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "An adjacency table binding is absent from the actual model.");

            if (entity.GetTableName() != table.TableName
                || entity.GetSchema() != table.Schema
                || entity.FindAnnotation(AnnotationName)
                    ?.Value is not string marker
                || marker != table.EntityName)
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "An adjacency table binding changed physical address or lost its ownership marker.");
            }
        }
    }

    private static void ValidateWitness(
        IModel model,
        IReadOnlyList<GraphPropertyDescriptor> principal,
        IReadOnlyList<GraphPropertyDescriptor> witness,
        StoreObjectIdentifier principalTable,
        DeleteBehavior deleteBehavior
    )
    {
        if (principal.Count == 0
            || witness.Count != principal.Count)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "A native witness must preserve its entire scoped physical principal tuple.");
        }

        var target = model.FindEntityType(principal[0].EntityName);
        var dependent = model.FindEntityType(witness[0].EntityName);
        var targetProperties = principal
            .Select(property => property.Rebind(model)
                .Metadata)
            .ToArray();

        var dependentProperties = witness
            .Select(property => property.Rebind(model)
                .Metadata)
            .ToArray();

        if (target is null
            || dependent is null
            || StoreObjectIdentifier.Create(target, StoreObjectType.Table) != principalTable
            || dependent
                .GetForeignKeys()
                .All(key => !(key.PrincipalEntityType == target
                    && key.Properties.SequenceEqual(dependentProperties)
                    && key.PrincipalKey.Properties.SequenceEqual(targetProperties)
                    && key.DeleteBehavior == deleteBehavior)))
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The actual model no longer contains its complete selected native witness relationship.");
        }
    }

    // WHY: Keep this eager materialization explicit instead of using a spread.
    // ReSharper disable once UseCollectionExpression
    internal static IReadOnlyList<T> Freeze<T>(
        IReadOnlyList<T> values
    ) => Array.AsReadOnly(values.ToArray());
}
