namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Proves that frozen edge keys identify complete independent physical owners.</summary>
internal sealed record GraphIndependentEdgePlan(
    GraphSourceDescriptor Source,
    IProperty Graph,
    IProperty Edge
)
{
    /// <summary>Keeps mappings with per-owner side effects on the individual mutation path.</summary>
    internal static GraphIndependentEdgePlan? Resolve<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphExecutionScope execution,
        bool directEffects
    )
        where TGraphKey : notnull
    {
        if (directEffects
            || execution.RemainingRetainedRecords is not null
            || execution.RemainingTransitions is not null
            || binding.Descriptor.NodeIndexes.Count != 0
            || !GraphGeneratedBatchQualification.IsLocal(binding.HostBinding, binding.VersionPreconditions.Count)
            || binding.Descriptor.Sources.Any(source => GraphSourceScope.IsAuxiliary(source.Kind)
                || source.Roles.Any(role => role.Kind is GraphRoleKind.SourceFilter)
                || source.Metadata.GetDeclaredQueryFilters()
                    .Count
                != 0))
        {
            return null;
        }

        var source = binding.Descriptor.Sources.Single(candidate => candidate.Kind is GraphSourceKind.Edge);
        var metadata = source.Metadata;

        // WHY: A single unconverted integer graph/key pair must contain the entire primary key.
        // A shared physical row, an incoming dependency or a trigger can require ordered withdrawal.
        if (Scalar(source.GraphKey) is not { } graph
            || Scalar(source.Key) is not { } edge
            || graph == edge
            || metadata.FindPrimaryKey() is not { } primary
            || !primary.Properties.Contains(edge)
            || primary.Properties.Any(property => property != graph && property != edge)
            || metadata.BaseType is not null
            || metadata
                .GetDerivedTypes()
                .Any()
            || metadata.FindDiscriminatorProperty() is not null
            || GraphModelFactSelection.ImplicitPresenceProperties(metadata)
                .Count
            != 0
            || metadata
                .GetReferencingForeignKeys()
                .Any()
            || metadata
                .GetDeclaredTriggers()
                .Any()
            || metadata
                .GetTableMappings()
                .Count()
            != 1
            || metadata
                .GetTableMappings()
                .Single()
                .Table
                .EntityTypeMappings
                .Count()
            != 1)
        {
            return null;
        }

        return new GraphIndependentEdgePlan(source, graph, edge);
    }

    internal static IProperty? Scalar(
        GraphKeyDescriptor? key
    )
    {
        if (key is not { Properties.Count: 1, Components.Count: 1, Split: null, Compose: null }
            || key.BindingKind is not GraphEndpointBindingKind.Direct
            || key.Components[0].Literal is not null
            || key.Components[0].Path.Count != 0
            || key.Components[0].Property?.Metadata != key.Properties[0].Metadata)
        {
            return null;
        }

        var property = key.Properties[0].Metadata;

        return !property.IsNullable
            && property.ClrType == key.CanonicalType
            && (property.ClrType == typeof(long) || property.ClrType == typeof(int))
            && property.GetRelationalTypeMapping()
                .Converter is null
                ? property
                : null;
    }
}
