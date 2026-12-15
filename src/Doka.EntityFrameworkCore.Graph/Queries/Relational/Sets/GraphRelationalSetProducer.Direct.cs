namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalSetProducer<TGraphKey, TNodeKey, TEdgeKey>
{
    private bool HasDirectOrientation => Request.Binding.Descriptor.Kind is GraphKind.Directed
        && Identity.Nodes.Count == 1
        && EdgeSources is
        [
            {
                EdgeKind: null,
                SourceKey.BindingKind: not GraphEndpointBindingKind.PrincipalJoin,
                TargetKey.BindingKind: not GraphEndpointBindingKind.PrincipalJoin,
            },
        ];

    private GraphKeyDescriptor IncidentKey(
        GraphSourceDescriptor source
    ) => Request.Direction is GraphTraversalDirection.Forward
        ? source.SourceKey!
        : source.TargetKey!;

    /// <summary>Projects the opposite endpoint of each unique simple edge directly into the result role.</summary>
    private async Task ProduceNeighborsAsync(
        CancellationToken cancellationToken
    )
    {
        var inspected = await InspectNodeAsync(Request.Anchors[0], Execution, cancellationToken)
            .ConfigureAwait(false);

        if (!inspected.Exists)
        {
            throw new GraphReferenceException(
                GraphReferenceRole.Node,
                "A required anchor is absent from its qualified node population.");
        }

        // WHY: A single fixed endpoint and direction uniquely identify the opposite endpoint in a simple
        // graph. The original source scan still verifies claims, node admission and edge admission.
        _visited = await Tables
            .CreateLookupAsync([Columns("K")], cancellationToken)
            .ConfigureAwait(false);

        _next = _visited;

        if (inspected.IsAdmitted)
        {
            await ReadEdgesAsync(null, cancellationToken)
                .ConfigureAwait(false);
        }
    }
}
