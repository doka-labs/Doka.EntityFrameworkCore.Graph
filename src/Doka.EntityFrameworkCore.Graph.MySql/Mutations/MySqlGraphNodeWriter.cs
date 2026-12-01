namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Owns actual node participation writes and explicit Host lifecycle callbacks.</summary>
internal static partial class MySqlGraphNodeWriter
{
    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphNodeMutationOperation operation,
        string? dataName,
        Type? dataType
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var support = GraphQueryQualification.Combine(
            GraphMutationExecutor.InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                GraphEdgeMutationOperation.Ensure,
                null,
                null),
            MySqlGraphEdgeWriter.Inspect(
                binding,
                requireOriginalSource: false));

        if (dataName is not null
            && (operation is not GraphNodeMutationOperation.Ensure
                || binding.Descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Node
                        or GraphSourceKind.HostNode
                    && source.Roles.Any(role => role.Kind is GraphRoleKind.DataAssignment
                        && role.Name == dataName
                        && role.ValueType == dataType)))))
        {
            return GraphQueryQualification.Combine(
                support,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedNodeDataRequired")]));
        }

        if (binding.Descriptor.Sources.All(source =>
            source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode)))
        {
            return GraphQueryQualification.Combine(
                support,
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MappedNodePopulationRequired")]));
        }

        return support;
    }

    internal static Task<GraphNodeAddReceipt<TGraphKey, TNodeKey>> EnsureAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        GraphMutationValues.IInput? input,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphQueryQualification.EnsureExecutable(
            Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                request.Operation,
                input?.Name,
                input?.DataType));

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                input,
                cancellationToken),
            cancellationToken);
    }

    internal static Task<GraphNodeRemoveReceipt<TGraphKey, TNodeKey>> RemoveAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphNodeRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        GraphQueryQualification.EnsureExecutable(
            Inspect<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                request.Operation,
                null,
                null));

        return MySqlGraphMutationBoundaryRunner.RunAsync(
            new RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>(
                request,
                cancellationToken),
            cancellationToken);
    }
}
