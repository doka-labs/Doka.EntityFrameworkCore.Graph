namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Emits the primitive annotation consumed by the native snapshot and runtime-model generators.</summary>
internal static partial class GraphManifestCodeGenerator
{
    // WHY: The private serializer configuration is shared across immutable manifest encodings;
    // serialization freezes its options and reuses the associated metadata cache.
    private static readonly JsonSerializerOptions s_serializerOptions = new() { MaxDepth = 1024 };

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal static string Generate(
        IReadOnlyList<GraphModelDescriptor> descriptors
    )
    {
        var ambiguousAccesses = descriptors
            .GroupBy(
                descriptor =>
                    GraphCompiledModelBindings.TypeToken(descriptor.AccessType),
                StringComparer.Ordinal)
            .Where(group => group
                    .Select(descriptor => descriptor.AccessType)
                    .Distinct()
                    .Count()
                > 1)
            .Select(group => group.Key)
            .ToHashSet(StringComparer.Ordinal);

        return JsonSerializer.Serialize(
            new object?[]
            {
                GraphManifest.Version,
                descriptors
                    .OrderBy(
                        descriptor => GraphCompiledModelBindings.TypeToken(descriptor.AccessType),
                        StringComparer.Ordinal)
                    .Select(descriptor => new ProfileWriter(
                            descriptor,
                            ambiguousAccesses.Contains(GraphCompiledModelBindings.TypeToken(descriptor.AccessType)))
                        .Definition())
                    .ToArray(),
            },
            s_serializerOptions);
    }

    /// <summary>Selects creation transport from actual insertion facts independently of read proofs.</summary>
    internal static bool HasNativeCreation(
        GraphModelDescriptor descriptor
    ) => descriptor.Sources.Any(source =>
        source.CreationProperties.Any(property => property.RequiresCapturedNativeStorage));

    /// <summary>Selects retained expected storage for every explicitly declared private proof owner.</summary>
    internal static bool HasPrivateProofs(
        GraphModelDescriptor descriptor
    ) => descriptor.PrivateInstanceProofs is not null
        || descriptor.Sources.Any(source => source.PrivateProofs is not null);

    /// <summary>Retains the actual native parameter codecs introduced by query-only literal carriers.</summary>
    internal static bool HasLiteralCarriers(
        GraphModelDescriptor descriptor
    ) => descriptor.Workset.LiteralCarriers.Any();

    /// <summary>Retains actual migration-managed observed storage even without any private read proof.</summary>
    internal static bool HasInstalledObserved(
        GraphModelDescriptor descriptor
    ) => descriptor.Workset.InstalledObservedEntities.Any();

    /// <summary>Retains the complete explicitly installed operation-result inventory.</summary>
    internal static bool HasInstalledResults(
        GraphModelDescriptor descriptor
    ) => descriptor.Workset.InstalledResultEntities.Any();

    internal static GraphStorageShape StorageShape(
        GraphModelDescriptor descriptor
    )
    {
        var document = JsonSerializer.Serialize(
            new ProfileWriter(descriptor, false).Shape(),
            s_serializerOptions);

        return new GraphStorageShape(
            GraphManifest.StorageFormat,
            document,
            Convert.ToHexString(
                SHA256.HashData(Encoding.UTF8.GetBytes(document))));
    }

    /// <summary>Reconciles the entire captured storage description before a generated binding is published.</summary>
    internal static void ValidateStorageShape(
        GraphModelDescriptor descriptor
    )
    {
        if (descriptor.StorageShape is not { } shape)
        {
            return;
        }

        using var document = JsonDocument.Parse(
            shape.Document,
            new JsonDocumentOptions { MaxDepth = 1024 });

        var expected = JsonSerializer.Serialize(
            new ProfileWriter(descriptor, false).Shape(),
            s_serializerOptions);

        if (shape.Format != GraphManifest.StorageFormat
            || expected != shape.Document)
        {
            throw new GraphMappingException(
                GraphMappingFailureReason.InvalidManifest,
                "The complete storage document differs from the actual reconstructed graph and native layout.");
        }
    }

    private static IEntityType[] StorageEntities(
        GraphModelDescriptor descriptor
    )
    {
        var model = descriptor.Sources[0].Metadata.Model;

        return descriptor
            .Sources
            .Select(source => source.Metadata)
            .Concat(
                StorageProperties(descriptor)
                    .Select(property => model.FindEntityType(property.DeclaringType.Name)!))
            .Distinct()
            .OrderBy(entity => entity.GetSchema(), StringComparer.Ordinal)
            .ThenBy(entity => entity.GetTableName(), StringComparer.Ordinal)
            .ThenBy(entity => entity.Name, StringComparer.Ordinal)

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            .ToArray();
    }

    private static IReadOnlyProperty[] StorageProperties(
        GraphModelDescriptor descriptor
    ) => GraphModelFactSelection
        .SelectedProperties(descriptor)
        .Concat(descriptor.Workset.LiteralCarriers.SelectMany(entity => entity.GetProperties()))
        .Distinct()

        // WHY: Keep this eager materialization explicit instead of using a spread.
        // ReSharper disable once UseCollectionExpression
        .ToArray();

    internal static IReadOnlyList<GraphStorageCheckFacts> StorageChecks(
        GraphModelDescriptor descriptor
    )
    {
        var privateEntities = descriptor
            .Sources
            .Where(source => source.PrivateProofs is not null)
            .Select(source => GraphConstraintReconciler.ProofEntityName(descriptor.Identity, source.Path))
            .ToHashSet(StringComparer.Ordinal);

        if (descriptor.PrivateInstanceProofs is not null)
        {
            privateEntities.Add(GraphConstraintReconciler.ProofEntityName(descriptor.Identity, null));
        }

        privateEntities.UnionWith(descriptor.Workset.InstalledObservedEntities.Select(entity => entity.Name));
        privateEntities.UnionWith(descriptor.Workset.InstalledResultStorageEntities.Select(entity => entity.Name));
        privateEntities.UnionWith(descriptor.Workset.NodeStorageEntities.Select(entity => entity.Name));
        privateEntities.UnionWith(
            descriptor
                .NodeIndexes
                .SelectMany(index => index.StorageEntities(descriptor.Sources[0].Metadata.Model))
                .Select(entity => entity.Name));

        // WHY: A declared private table is qualified as a complete installed object, including
        // accepted Host CHECKs. Ordinary Host source checks remain outside Graph's schema authority.
        return Array.AsReadOnly(
            StorageEntities(descriptor)
                .Select(entity => new GraphStorageCheckFacts(
                    entity.Name,
                    entity
                        .GetCheckConstraints()
                        .Where(check => privateEntities.Contains(entity.Name)
                            || check.ModelName.StartsWith("DGAC_", StringComparison.Ordinal)
                            || check.ModelName.StartsWith("DGCK_", StringComparison.Ordinal)
                            || check.ModelName.StartsWith("DGCL_", StringComparison.Ordinal))
                        .Select(check => check.Sql)
                        .Order(StringComparer.Ordinal)
                        .ToArray()))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray());
    }
}
