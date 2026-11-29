namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names only table roles with actual schema and native execution consumers.</summary>
internal enum GraphAdjacencyTableRole
{
    Scope, Generation, SimpleArc, MultiOwner, MultiArc, CompactNode, CompactOriginal,
}

/// <summary>Identifies one exclusively owned physical adjacency table.</summary>
internal sealed record GraphAdjacencyTableDescriptor(
    GraphAdjacencyTableRole Role,
    string EntityName,
    string TableName,
    string? Schema
);

/// <summary>Preserves the full typed original decoder independently of simple or multigraph identity.</summary>
internal sealed class GraphAdjacencyOriginalDescriptor
{
    internal GraphAdjacencyOriginalDescriptor(
        int slot,
        IReadOnlyList<string> sourcePaths,
        StoreObjectIdentifier principalTable,
        IReadOnlyList<GraphPropertyDescriptor> scopeTuple,
        IReadOnlyList<GraphPropertyDescriptor> logicalTuple,
        IReadOnlyList<GraphPropertyDescriptor> physicalTuple,
        IReadOnlyList<GraphPropertyDescriptor> scopedPrincipalTuple,
        IReadOnlyList<GraphPropertyDescriptor> witnessTuple
    )
    {
        Slot = slot;
        SourcePaths = GraphAdjacencyDescriptor.Freeze(sourcePaths);
        PrincipalTable = principalTable;
        ScopeTuple = GraphAdjacencyDescriptor.Freeze(scopeTuple);
        LogicalTuple = GraphAdjacencyDescriptor.Freeze(logicalTuple);
        PhysicalTuple = GraphAdjacencyDescriptor.Freeze(physicalTuple);
        ScopedPrincipalTuple = GraphAdjacencyDescriptor.Freeze(scopedPrincipalTuple);
        WitnessTuple = GraphAdjacencyDescriptor.Freeze(witnessTuple);
    }

    internal int Slot { get; }
    internal IReadOnlyList<string> SourcePaths { get; }
    internal StoreObjectIdentifier PrincipalTable { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> ScopeTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> LogicalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> PhysicalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> ScopedPrincipalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> WitnessTuple { get; }

    internal GraphAdjacencyOriginalDescriptor Rebind(
        IModel model
    ) => new(
        Slot,
        SourcePaths,
        PrincipalTable,
        ScopeTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        LogicalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        PhysicalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        ScopedPrincipalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        WitnessTuple
            .Select(property => property.Rebind(model))
            .ToArray());
}

/// <summary>Preserves a selected native endpoint principal without inventing Host discriminator columns.</summary>
internal sealed class GraphAdjacencyEndpointWitnessDescriptor
{
    internal GraphAdjacencyEndpointWitnessDescriptor(
        int slot,
        string nodeSourcePath,
        string principalEntityName,
        StoreObjectIdentifier principalTable,
        GraphKeyDescriptor canonicalKey,
        IReadOnlyList<GraphPropertyDescriptor> principalTuple,
        IReadOnlyList<GraphPropertyDescriptor> witnessTuple,
        IReadOnlyList<GraphPropertyDescriptor> canonicalEqualityTuple,
        GraphConstantValue? selectedKind,
        GraphAdjacencyEndpointSide side = GraphAdjacencyEndpointSide.From
    )
    {
        Slot = slot;
        NodeSourcePath = nodeSourcePath;
        PrincipalEntityName = principalEntityName;
        PrincipalTable = principalTable;
        CanonicalKey = canonicalKey;
        PrincipalTuple = GraphAdjacencyDescriptor.Freeze(principalTuple);
        WitnessTuple = GraphAdjacencyDescriptor.Freeze(witnessTuple);
        CanonicalEqualityTuple = GraphAdjacencyDescriptor.Freeze(canonicalEqualityTuple);
        SelectedKind = selectedKind;
        Side = side;
    }

    internal int Slot { get; }
    internal string NodeSourcePath { get; }
    internal string PrincipalEntityName { get; }
    internal StoreObjectIdentifier PrincipalTable { get; }
    internal GraphKeyDescriptor CanonicalKey { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> PrincipalTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> WitnessTuple { get; }
    internal IReadOnlyList<GraphPropertyDescriptor> CanonicalEqualityTuple { get; }
    internal GraphConstantValue? SelectedKind { get; }
    internal GraphAdjacencyEndpointSide Side { get; }

    internal GraphAdjacencyEndpointWitnessDescriptor Rebind(
        IModel model
    ) => new(
        Slot,
        NodeSourcePath,
        PrincipalEntityName,
        PrincipalTable,
        CanonicalKey.Rebind(model),
        PrincipalTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        WitnessTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        CanonicalEqualityTuple
            .Select(property => property.Rebind(model))
            .ToArray(),
        SelectedKind,
        Side);
}

/// <summary>Owns the closed immutable adjacency layout without a context, allocator or current generation.</summary>
internal sealed class GraphAdjacencyDescriptor
{
    internal const string AnnotationName = "Doka:Graph:Adjacency";
    internal const string OperationalAnnotationName = "Doka:Graph:AdjacencyOperational";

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

    internal GraphAdjacencyDescriptor Rebind(
        IModel model
    )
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

        // WHY: Use indexed traversal of the original list to validate captured tables and witnesses before rebinding
        // the adjacency descriptor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var originalIndex = 0; originalIndex < Originals.Count; originalIndex++)
        {
            var original = Originals[originalIndex];

            ValidateWitness(original.ScopedPrincipalTuple, original.WitnessTuple, original.PrincipalTable);
        }

        // WHY: Use indexed traversal of the endpoint list to validate captured tables and witnesses before rebinding
        // the adjacency descriptor.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var endpointIndex = 0; endpointIndex < Endpoints.Count; endpointIndex++)
        {
            var endpoint = Endpoints[endpointIndex];

            ValidateWitness(endpoint.PrincipalTuple, endpoint.WitnessTuple, endpoint.PrincipalTable);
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

        void ValidateWitness(
            IReadOnlyList<GraphPropertyDescriptor> principal,
            IReadOnlyList<GraphPropertyDescriptor> witness,
            StoreObjectIdentifier principalTable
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
                        && key.DeleteBehavior == DeleteBehavior.Cascade)))
            {
                throw new GraphMappingException(
                    GraphMappingFailureReason.InvalidManifest,
                    "The actual model no longer contains its complete selected native witness relationship.");
            }
        }
    }

    // WHY: Keep this eager materialization explicit instead of using a spread.
    // ReSharper disable once UseCollectionExpression
    internal static IReadOnlyList<T> Freeze<T>(
        IReadOnlyList<T> values
    ) => Array.AsReadOnly(values.ToArray());
}

/// <summary>Separates the full deterministic storage description from its lookup and FK digest.</summary>
/// <remarks>
/// Opaque behavior is symbolic metadata, never executable stored code or proof of semantic equivalence.
/// The Host coordinates opaque converter/filter changes as mapping migrations. Consumers compare the
/// complete UTF8 document; its digest never replaces canonical identity or complete decoder equality.
/// </remarks>
internal sealed record GraphStorageShape(
    int Format,
    string Document,
    string DigestHex
);

/// <summary>Retains independently captured Graph CHECKs removed by EF's runtime metadata boundary.</summary>
internal sealed class GraphStorageCheckFacts
{
    public GraphStorageCheckFacts(
        string entityName,
        IReadOnlyList<string> sql
    )
    {
        EntityName = entityName;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Sql = Array.AsReadOnly(sql.ToArray());
    }

    internal string EntityName { get; }
    internal IReadOnlyList<string> Sql { get; }
}

/// <summary>Distinguishes the two arc endpoints from the canonical node mapping row.</summary>
internal enum GraphAdjacencyEndpointSide { From, To, Node }

/// <summary>Retains the actual copied native column until final immutable capture.</summary>
internal sealed record GraphAdjacencyColumnBinding(
    IConventionProperty Destination,
    IConventionProperty Source
);

/// <summary>Preserves an already bound native equality without reparsing a source expression.</summary>
internal sealed record GraphAdjacencyColumnEquality(
    IConventionProperty Left,
    IConventionProperty Right
);

/// <summary>Groups only aliases proved to share one complete native original address and role meaning.</summary>
internal sealed class GraphBoundAdjacencyOriginal
{
    internal GraphBoundAdjacencyOriginal(
        int slot,
        IReadOnlyList<GraphBoundSource> sources,
        StoreObjectIdentifier principalTable,
        IReadOnlyList<IConventionProperty> scope,
        IReadOnlyList<IConventionProperty> logical,
        IReadOnlyList<IConventionProperty> physical,
        IReadOnlyList<IConventionProperty> principal
    )
    {
        Slot = slot;
        Sources = GraphAdjacencyDescriptor.Freeze(sources);
        PrincipalTable = principalTable;
        Scope = GraphAdjacencyDescriptor.Freeze(scope);
        Logical = GraphAdjacencyDescriptor.Freeze(logical);
        Physical = GraphAdjacencyDescriptor.Freeze(physical);
        Principal = GraphAdjacencyDescriptor.Freeze(principal);
    }

    internal int Slot { get; }
    internal IReadOnlyList<GraphBoundSource> Sources { get; }
    internal IConventionEntityType PrincipalEntity => Sources[0].EntityType;
    internal StoreObjectIdentifier PrincipalTable { get; }
    internal IReadOnlyList<IConventionProperty> Scope { get; }
    internal IReadOnlyList<IConventionProperty> Logical { get; }
    internal IReadOnlyList<GraphBoundKeyComponent> LogicalComponents => Sources[0].Key?.Components ?? [];
    internal IReadOnlyList<IConventionProperty> Physical { get; }
    internal IReadOnlyList<IConventionProperty> Principal { get; }
    internal IReadOnlyList<IConventionProperty> Witness { get; set; } = [];
    internal IReadOnlyList<IConventionProperty> Selected { get; set; } = [];
    internal List<GraphAdjacencyColumnEquality> Equalities { get; } = [];
}

/// <summary>Retains a real node principal and its selected complete native witness.</summary>
internal sealed class GraphBoundAdjacencyEndpoint
{
    internal GraphBoundAdjacencyEndpoint(
        int slot,
        GraphBoundSource source,
        IReadOnlyList<IConventionProperty> scope,
        IReadOnlyList<IConventionProperty> principal
    )
    {
        Slot = slot;
        Source = source;
        Scope = GraphAdjacencyDescriptor.Freeze(scope);
        Principal = GraphAdjacencyDescriptor.Freeze(principal);
    }

    internal int Slot { get; }
    internal GraphBoundSource Source { get; }
    internal IConventionEntityType PrincipalEntity => Source.EntityType;
    internal IReadOnlyList<IConventionProperty> Scope { get; }
    internal IReadOnlyList<IConventionProperty> Principal { get; }
    internal GraphConstantValue? SelectedKind { get; init; }
    internal List<GraphBoundAdjacencyEndpointUse> Uses { get; } = [];
}

/// <summary>Binds a complete FK and its canonical equality columns at one actual dependent table.</summary>
internal sealed record GraphBoundAdjacencyEndpointUse(
    GraphAdjacencyEndpointSide Side,
    IConventionEntityType EntityType,
    IReadOnlyList<IConventionProperty> Witness,
    IReadOnlyList<IConventionProperty> Selected,
    IReadOnlyList<IConventionProperty> Equality,
    IReadOnlyList<GraphAdjacencyColumnEquality> Equalities,
    IReadOnlyList<IConventionProperty> Principal
);

/// <summary>Owns transient adjacency bindings inside the existing compiler and schema pipeline only.</summary>
internal sealed class GraphBoundAdjacency
{
    internal GraphBoundAdjacency(
        GraphBoundDefinition definition,
        GraphAdjacencyDeclaration declaration,
        IReadOnlyList<GraphBoundKeyComponent> scope,
        IReadOnlyList<GraphBoundKeyComponent> nodeReference,
        IReadOnlyList<GraphBoundAdjacencyOriginal> originals,
        IReadOnlyList<GraphBoundAdjacencyEndpoint> endpoints,
        bool compactNodes,
        bool compactOriginals
    )
    {
        Definition = definition;
        Declaration = declaration;
        Scope = GraphAdjacencyDescriptor.Freeze(scope);
        NodeReference = GraphAdjacencyDescriptor.Freeze(nodeReference);
        Originals = GraphAdjacencyDescriptor.Freeze(originals);
        Endpoints = GraphAdjacencyDescriptor.Freeze(endpoints);
        CompactNodes = compactNodes;
        CompactOriginals = compactOriginals;
    }

    internal GraphBoundDefinition Definition { get; }
    internal GraphAdjacencyDeclaration Declaration { get; }
    internal IReadOnlyList<GraphBoundKeyComponent> Scope { get; }
    internal IReadOnlyList<GraphBoundKeyComponent> NodeReference { get; private set; }
    internal IReadOnlyList<GraphBoundAdjacencyOriginal> Originals { get; }
    internal IReadOnlyList<GraphBoundAdjacencyEndpoint> Endpoints { get; }
    internal bool CompactNodes { get; private set; }
    internal bool CompactOriginals { get; private set; }
    internal Dictionary<GraphAdjacencyTableRole, IConventionEntityType> Tables { get; } = [];
    internal List<GraphAdjacencyColumnBinding> Columns { get; } = [];

    /// <summary>
    /// Owns the complete invariant inventory; the native policy supplies each required SQL predicate.
    /// </summary>
    internal IEnumerable<(IConventionEntityType Entity, string Purpose)> RequiredChecks()
    {
        foreach (var (role, entity) in Tables)
        {
            if (Scope.Count == 0)
            {
                yield return (entity, "ScopeSlot");
            }

            if (role is GraphAdjacencyTableRole.Scope)
            {
                foreach (var purpose in new[] { "NextGeneration", "ActiveTuple", "TargetTuple", "DistinctTarget" })
                {
                    yield return (entity, purpose);
                }

                if (Declaration.OnlineRebuild)
                {
                    yield return (entity, "OnlineTuple");
                }

                continue;
            }

            yield return (entity, "Generation");

            if (role is GraphAdjacencyTableRole.Generation)
            {
                yield return (entity, "ShapeFormat");
                yield return (entity, "CoverageProof");

                continue;
            }

            if (entity.FindProperty("FromNode") is not null
                || entity.FindProperty("ToNode") is not null)
            {
                yield return (entity, "NodeReference");
            }

            if (role is not GraphAdjacencyTableRole.CompactOriginal
                && entity.FindProperty("Original") is not null)
            {
                yield return (entity, "OriginalReference");
            }

            if (entity.FindProperty("Kind") is not null)
            {
                yield return (entity, "Kind");
            }

            if (role is GraphAdjacencyTableRole.SimpleArc or GraphAdjacencyTableRole.MultiArc)
            {
                yield return (entity, "Orientation");

                if (!Definition.AllowSelfEdges)
                {
                    yield return (entity, "NoSelf");
                }

                if (Originals.Count == 0)
                {
                    yield return (entity, "NoOriginalSource");
                }
            }

            if (Originals.Any(original => original.Witness.Count != 0 && original.Witness[0].DeclaringType == entity))
            {
                yield return (entity, "OriginalWitness");
            }

            foreach (var side in Enum.GetValues<GraphAdjacencyEndpointSide>())
            {
                if (Endpoints.Any(endpoint => endpoint.Uses.Any(use => use.EntityType == entity && use.Side == side)))
                {
                    yield return (entity, side + "Witness");
                }
            }
        }
    }

    internal void SelectReferences(
        IReadOnlyList<GraphBoundKeyComponent> nodeReference,
        bool compactNodes,
        bool compactOriginals
    )
    {
        NodeReference = GraphAdjacencyDescriptor.Freeze(nodeReference);
        CompactNodes = compactNodes;
        CompactOriginals = compactOriginals;
    }

    internal IConventionEntityType Table(
        GraphAdjacencyTableRole role
    ) => Tables.TryGetValue(role, out var entity)
        ? entity
        : throw new GraphMappingException(
            GraphMappingFailureReason.SchemaConflict,
            "A selected adjacency role is missing its actual model table.");

    internal IReadOnlyList<IConventionProperty> ScopeTuple(
        IConventionEntityType entity
    ) => Properties(
        entity,
        Scope.Count == 0
            ? ["ScopeSlot"]
            : Enumerable
                .Range(0, Scope.Count)
                .Select(index => "S" + index.ToString(CultureInfo.InvariantCulture))
                .ToArray());

    internal static IReadOnlyList<IConventionProperty> Properties(
        IConventionEntityType entity,
        IEnumerable<string> names
    ) => Array.AsReadOnly(
        names
            .Select(name => entity.FindProperty(name)
                ?? throw new GraphMappingException(
                    GraphMappingFailureReason.SchemaConflict,
                    $"An adjacency tuple lost its declared component '{name}'."))

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray());
}
