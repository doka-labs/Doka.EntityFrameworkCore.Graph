namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns one immutable source binding; participation and host population retain distinct kinds.</summary>
internal sealed class GraphSourceDescriptor
{
    internal GraphSourceDescriptor(
        string path,
        IEntityType metadata,
        GraphSourceKind kind,
        bool graphOwned,
        string? ownerPath,
        GraphKeyDescriptor? graphKey,
        GraphKeyDescriptor? key,
        GraphKeyDescriptor? sourceKey,
        GraphKeyDescriptor? targetKey,
        GraphPropertyDescriptor? edgeKind,
        IReadOnlyList<GraphOrderDescriptor> order,
        IReadOnlyList<GraphRoleDescriptor> roles,
        GraphPrivateProofDescriptor? privateProofs,
        IReadOnlyList<GraphCreationPropertyDescriptor> creationProperties
    )
    {
        Path = path;
        Metadata = metadata;
        Kind = kind;
        GraphOwned = graphOwned;
        OwnerPath = ownerPath;
        GraphKey = graphKey;
        Key = key;
        SourceKey = sourceKey;
        TargetKey = targetKey;
        EdgeKind = edgeKind;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Order = Array.AsReadOnly(order.ToArray());

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        Roles = Array.AsReadOnly(roles.ToArray());
        PrivateProofs = privateProofs;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        CreationProperties = Array.AsReadOnly(creationProperties.ToArray());
    }

    internal string Path { get; }
    internal IEntityType Metadata { get; }
    internal GraphSourceKind Kind { get; }
    internal bool GraphOwned { get; }
    internal string? OwnerPath { get; }
    internal GraphKeyDescriptor? GraphKey { get; }
    internal GraphKeyDescriptor? Key { get; }
    internal GraphKeyDescriptor? SourceKey { get; }
    internal GraphKeyDescriptor? TargetKey { get; }
    internal GraphPropertyDescriptor? EdgeKind { get; }
    internal IReadOnlyList<GraphOrderDescriptor> Order { get; }
    internal IReadOnlyList<GraphRoleDescriptor> Roles { get; }
    internal GraphPrivateProofDescriptor? PrivateProofs { get; }
    internal IReadOnlyList<GraphCreationPropertyDescriptor> CreationProperties { get; }

    internal GraphSourceDescriptor Rebind(
        IModel model
    ) => new(
        Path,
        model.FindEntityType(Metadata.Name)
        ?? throw new GraphMappingException(GraphMappingFailureReason.InvalidManifest, "A graph source is missing."),
        Kind,
        GraphOwned,
        OwnerPath,
        GraphKey?.Rebind(model),
        Key?.Rebind(model),
        SourceKey?.Rebind(model),
        TargetKey?.Rebind(model),
        EdgeKind?.Rebind(model),
        Order
            .Select(order => order with { Property = order.Property.Rebind(model) })
            .ToArray(),
        Roles
            .Select(role => role.Rebind(model))
            .ToArray(),
        PrivateProofs,
        CreationProperties
            .Select(item => new GraphCreationPropertyDescriptor(
                item.Property.Rebind(model),
                item.ValueSource,
                item.NativeCreation))
            .ToArray());
}
