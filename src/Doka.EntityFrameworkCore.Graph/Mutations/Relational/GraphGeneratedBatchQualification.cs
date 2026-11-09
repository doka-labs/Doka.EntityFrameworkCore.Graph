namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares the qualified local generated-readback boundary across native mutation adapters.</summary>
internal static class GraphGeneratedBatchQualification
{
    /// <summary>Requires independent multiedges without a deferred derived/proof publication dependency.</summary>
    internal static bool IsLocal(
        GraphBinding binding,
        int versionPreconditions
    )
    {
        var definition = binding.Descriptor;
        var index = GraphModelMapping.GetHostProofIndex(binding.Context.Model);

        return definition is
                { IsMultigraph: true, Adjacency: null, HostReadProofs.Count: 0, PrivateInstanceProofs: null }
            && versionPreconditions == 0
            && definition.Sources.Count(source => source.Kind is GraphSourceKind.Edge) == 1
            && definition.Sources.All(source => source.PrivateProofs is null
                && !GraphPrivateProofSchema.HasMappedComponents(source)
                && (index.Find(source.Metadata)
                        ?.DomainBindings.Count
                    ?? 0)
                == 0);
    }
}
