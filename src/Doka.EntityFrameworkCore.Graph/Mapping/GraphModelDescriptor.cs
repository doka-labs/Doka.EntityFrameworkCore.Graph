namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Connects declarations to convention metadata for the bounded schema pass only.</summary>
internal sealed class GraphBoundDefinition
{
    internal GraphBoundDefinition(
        GraphDefinitionDeclaration declaration,
        Type graphKeyType,
        Type nodeKeyType,
        Type edgeKeyType,
        IReadOnlyList<GraphBoundSource> sources,
        GraphPrivateProofDescriptor? privateInstanceProofs
    )
    {
        Declaration = declaration;
        GraphKeyType = graphKeyType;
        NodeKeyType = nodeKeyType;
        EdgeKeyType = edgeKeyType;
        Sources = sources;
        PrivateInstanceProofs = privateInstanceProofs;
    }

    internal GraphDefinitionDeclaration Declaration { get; }
    internal Type AccessType => Declaration.AccessType;
    internal string Identity => Declaration.Identity ?? AccessType.FullName ?? AccessType.Name;

    internal GraphKind Kind => Declaration.Kind
        ?? throw new GraphMappingException("A graph definition must select its structural kind explicitly.");

    internal bool IsMultigraph => Declaration.IsMultigraph;
    internal bool AllowSelfEdges => Declaration.AllowSelfEdges;
    internal Type GraphKeyType { get; }
    internal Type NodeKeyType { get; }
    internal Type EdgeKeyType { get; }
    internal GraphInstanceKey? FixedInstanceKey => Declaration.FixedInstance?.Instance;
    internal IReadOnlyList<GraphBoundSource> Sources { get; }
    internal GraphPrivateProofDescriptor? PrivateInstanceProofs { get; }
    internal GraphBoundAdjacency? Adjacency { get; set; }
    internal IReadOnlyList<GraphBoundHostReadProof> HostReadProofs { get; set; } = [];
    internal IReadOnlyList<GraphBoundNodeIndex> NodeIndexes { get; set; } = [];
}

/// <summary>Owns a finalized model binding without a context, tenant, connection, or operation cache.</summary>
internal sealed class GraphModelDescriptor
{
    internal GraphModelDescriptor(
        Type accessType,
        string identity,
        GraphRules rules,
        Type graphKeyType,
        Type nodeKeyType,
        Type edgeKeyType,
        GraphInstanceKey? fixedInstanceKey,
        IReadOnlyList<GraphSourceDescriptor> sources,
        GraphPrivateProofDescriptor? privateInstanceProofs,
        GraphProviderModelFacts? nativeFacts,
        GraphTimePolicy? timePolicy,
        LambdaExpression? timeConverter,
        bool hasOpaqueTimeConverter,
        IReadOnlyList<GraphSchemaIntegrityObligation> integrityObligations,
        GraphAdjacencyDescriptor? adjacency = null,
        IReadOnlyList<GraphHostReadProofDescriptor>? hostReadProofs = null,
        GraphStorageShape? storageShape = null,
        IReadOnlyList<GraphStorageCheckFacts>? storageChecks = null,
        IReadOnlyList<GraphNodeIndexDescriptor>? nodeIndexes = null
    )
    {
        AccessType = accessType;
        Identity = identity;
        Rules = rules;
        GraphKeyType = graphKeyType;
        NodeKeyType = nodeKeyType;
        EdgeKeyType = edgeKeyType;
        FixedInstanceKey = fixedInstanceKey;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Sources = Array.AsReadOnly(sources.ToArray());
        PrivateInstanceProofs = privateInstanceProofs;
        NativeFacts = nativeFacts;
        TimePolicy = timePolicy;
        TimeConverter = timeConverter;
        HasOpaqueTimeConverter = hasOpaqueTimeConverter;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        IntegrityObligations = Array.AsReadOnly(integrityObligations.ToArray());
        Workset = new GraphWorksetDescriptor(identity, Sources[0].Metadata.Model, Sources, nativeFacts, this);
        Adjacency = adjacency;
        NodeIndexes = nodeIndexes is { Count: > 0 }

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            ? Array.AsReadOnly(nodeIndexes.ToArray())
            : Array.Empty<GraphNodeIndexDescriptor>();

        HostReadProofs = hostReadProofs is { Count: > 0 }
            ? Array.AsReadOnly(
                hostReadProofs
                    .Select(proof => proof.BindOwner(Sources, PrivateInstanceProofs))

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    .ToArray())
            : Array.Empty<GraphHostReadProofDescriptor>();

        GraphModelValidator.ValidateHostReadProofs(this);
        var retainedStorage = HostReadProofs.Count > 0
            || NodeIndexes.Any(index => index.Tables is not null || index.RevisionOwner is not null)
            || GraphManifestCodeGenerator.HasNativeCreation(this)
            || GraphManifestCodeGenerator.HasPrivateProofs(this)
            || GraphManifestCodeGenerator.HasLiteralCarriers(this)
            || GraphManifestCodeGenerator.HasInstalledObserved(this)
            || GraphManifestCodeGenerator.HasInstalledResults(this);

        // WHY: The current manifest carries one complete storage record for adjacency too.
        // Its CHECK inventory must be retained even without an independent read-proof feature.
        StorageChecks = retainedStorage || adjacency is not null
            ? Array.AsReadOnly(
                (storageChecks
                    ?? (adjacency?.StorageShape is not null
                        ? adjacency.Checks

                        // WHY: Keep this eager materialization explicit instead of using a spread.
                        // ReSharper disable once UseCollectionExpression
                        : GraphManifestCodeGenerator.StorageChecks(this))).ToArray())
            : Array.Empty<GraphStorageCheckFacts>();

        StorageShape = adjacency is null && !retainedStorage
            ? null
            : adjacency?.StorageShape ?? storageShape ?? GraphManifestCodeGenerator.StorageShape(this);

        if (adjacency is not null
            && adjacency.StorageShape is null)
        {
            // WHY: Runtime/compiled EF metadata omits CHECK definitions. The same captured full
            // document crosses that boundary after ordinary native-facet verification.
            Adjacency = new GraphAdjacencyDescriptor(
                adjacency.Declaration,
                adjacency.Tables,
                adjacency.Originals,
                adjacency.Endpoints,
                StorageShape,
                GraphManifestCodeGenerator.StorageChecks(this));
        }
    }

    internal Type AccessType { get; }
    internal string Identity { get; }
    internal GraphRules Rules { get; }
    internal GraphKind Kind => Rules.Kind;
    internal bool IsMultigraph => Rules.IsMultigraph;
    internal bool AllowSelfEdges => Rules.AllowSelfLoops;
    internal Type GraphKeyType { get; }
    internal Type NodeKeyType { get; }
    internal Type EdgeKeyType { get; }
    internal GraphInstanceKey? FixedInstanceKey { get; }
    internal IReadOnlyList<GraphSourceDescriptor> Sources { get; }
    internal GraphPrivateProofDescriptor? PrivateInstanceProofs { get; }
    internal GraphProviderModelFacts? NativeFacts { get; }
    internal string? ProviderName => NativeFacts?.ProviderName;
    internal GraphTimePolicy? TimePolicy { get; }
    internal LambdaExpression? TimeConverter { get; }
    internal bool HasOpaqueTimeConverter { get; }
    internal IReadOnlyList<GraphSchemaIntegrityObligation> IntegrityObligations { get; }
    internal GraphWorksetDescriptor Workset { get; }
    internal GraphAdjacencyDescriptor? Adjacency { get; }
    internal GraphStorageShape? StorageShape { get; }
    internal IReadOnlyList<GraphHostReadProofDescriptor> HostReadProofs { get; }
    internal IReadOnlyList<GraphNodeIndexDescriptor> NodeIndexes { get; }

    /// <summary>Gets expected CHECK SQL retained before EF strips ordinary runtime constraint metadata.</summary>
    internal IReadOnlyList<GraphStorageCheckFacts> StorageChecks { get; }

    internal ValueComparer? GraphKeyComparer => Sources
        .Select(source => source.GraphKey)
        .FirstOrDefault(key => key?.Components.Count == 1
            && key.Properties.Count == 1
            && key.CanonicalType == key.Properties[0].ClrType)
        ?.Properties[0]
        .Metadata
        .GetKeyValueComparer();

    /// <summary>
    /// Uses the existing mapped private instance address as the fixed canonical key comparison authority.
    /// </summary>
    internal ValueComparer FixedInstanceComparer() => FixedInstanceComparer(
        Sources[0].Metadata.Model,
        Identity,
        GraphKeyType,
        NativeFacts?.FixedInstanceKey);

    /// <summary>
    /// Shares actual fixed-key comparison between ordinary capture and closed generated-model reading.
    /// </summary>
    internal static ValueComparer FixedInstanceComparer(
        IModel model,
        string identity,
        Type keyType,
        GraphNativeValueFacts? capturedAddress = null
    )
    {
        var entity = model.FindEntityType(GraphConstraintReconciler.ProofEntityName(identity, null));
        var property = entity?.FindProperty("GraphAddress0");
        var comparer = property?.FindTypeMapping() is not null
            ? property.GetKeyValueComparer()
            : capturedAddress?.Mapping?.KeyComparer;

        if (property is null
            || property.ClrType != keyType
            || comparer is null
            || comparer.Type != keyType
            || entity
                ?.FindPrimaryKey()
                ?.Properties
                .Contains(property) is not true)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "A fixed host-read domain requires its existing mapped instance key comparison authority.");
        }

        return comparer;
    }

    internal GraphModelDescriptor Rebind(
        IModel model
    )
    {
        var rebound = new GraphModelDescriptor(
            AccessType,
            Identity,
            Rules,
            GraphKeyType,
            NodeKeyType,
            EdgeKeyType,
            FixedInstanceKey,
            Sources
                .Select(source => source.Rebind(model))
                .ToArray(),
            PrivateInstanceProofs,
            NativeFacts,
            TimePolicy,
            TimeConverter,
            HasOpaqueTimeConverter,
            IntegrityObligations,
            Adjacency?.Rebind(model),
            HostReadProofs
                .Select(proof => proof.Rebind(model))
                .ToArray(),
            StorageShape,
            StorageChecks,
            NodeIndexes
                .Select(index => index.Rebind(model))
                .ToArray());

        rebound.Workset.ValidateAddresses(rebound);
        rebound.Workset.ValidateInstalledObserved(rebound);

        return rebound;
    }
}
