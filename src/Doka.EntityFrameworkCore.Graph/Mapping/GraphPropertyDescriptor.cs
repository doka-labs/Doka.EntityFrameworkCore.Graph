namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Reads only finalized EF metadata and preserves facets removed from runtime metadata.</summary>
internal sealed class GraphPropertyDescriptor
{
    internal GraphPropertyDescriptor(
        IProperty metadata,
        IReadOnlyList<GraphNativePropertyFacts> nativeFacts
    )
    {
        Metadata = metadata;

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        NativeFacts = Array.AsReadOnly(nativeFacts.ToArray());
    }

    internal IProperty Metadata { get; }
    internal string EntityName => Metadata.DeclaringType.Name;
    internal string Name => Metadata.Name;
    internal Type ClrType => Metadata.ClrType;
    internal bool IsNullable => Metadata.IsNullable;
    internal bool IsShadow => Metadata.IsShadowProperty();
    internal bool IsField => Metadata.FieldInfo is not null;
    internal ValueGenerated ValueGenerated => Metadata.ValueGenerated;
    internal IReadOnlyList<GraphNativePropertyFacts> NativeFacts { get; }

    internal GraphPropertyDescriptor Rebind(
        IModel model
    )
    {
        var property = model
                .FindEntityType(EntityName)
                ?.FindProperty(Name)
            ?? throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                $"The actual model does not contain mapped property '{EntityName}.{Name}'.");

        if (property.ClrType != ClrType)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.CanonicalKeyTypeMismatch,
                $"The actual property '{EntityName}.{Name}' changed its CLR value type.");
        }

        return new GraphPropertyDescriptor(property, NativeFacts);
    }
}
