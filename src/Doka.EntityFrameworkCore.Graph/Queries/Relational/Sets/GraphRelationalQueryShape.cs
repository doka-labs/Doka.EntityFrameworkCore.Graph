namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Qualifies the shared complete EF source shape before any native connection is acquired.</summary>
internal static class GraphRelationalQueryShape
{
    internal static void Validate<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        request.Binding.Validate();
        var descriptor = request.Binding.Descriptor;
        var hasNodes = false;

        // WHY: Inspect indexed source declarations and their structural query prerequisites in declaration order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < descriptor.Sources.Count; index++)
        {
            var source = descriptor.Sources[index];

            if (source.Kind is not (GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge))
            {
                continue;
            }

            if (source.Kind is not GraphSourceKind.Instance)
            {
                _ = GraphRelationalSourceQuery.Locator(source);
            }

            if (source.Kind is GraphSourceKind.Node or GraphSourceKind.HostNode)
            {
                hasNodes = true;

                if (source.Key?.Read is null)
                {
                    throw Unsupported("A node population requires its complete canonical key projection.");
                }
            }

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            if (source.SourceKey is null
                || source.TargetKey is null
                || (descriptor.IsMultigraph && source.Key?.Read is null))
            {
                throw Unsupported("An edge source requires its complete native identity and endpoint bindings.");
            }

            ValidateEndpoint(source.SourceKey);
            ValidateEndpoint(source.TargetKey);
        }

        if (!hasNodes)
        {
            throw Unsupported("Relational execution requires a mapped node population.");
        }
    }

    private static void ValidateEndpoint(
        GraphKeyDescriptor endpoint
    )
    {
        if (endpoint.BindingKind is GraphEndpointBindingKind.PrincipalJoin
            && (endpoint.PrincipalSourcePath is null
                || endpoint.DependentForeignKey.Count == 0
                || endpoint.DependentForeignKey.Count != endpoint.PrincipalKey.Count))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "The joined endpoint lacks its complete qualified physical and canonical principal tuples.");
        }
    }

    private static GraphQueryException Unsupported(
        string message
    ) => new(GraphQueryFailureReason.UnsupportedCombination, message);
}
