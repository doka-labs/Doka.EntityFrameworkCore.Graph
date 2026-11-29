namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the explicit lifecycle operation being qualified for a named node index.</summary>
[PublicAPI]
public enum GraphNodeIndexOperation
{
    /// <summary>Opens or reads an already initialized index generation.</summary>
    Read,

    /// <summary>Builds and publishes a new complete generation.</summary>
    Refresh,

    /// <summary>Explicitly removes a nonactive persisted generation.</summary>
    Retire,

    /// <summary>Ends active publication and removes index-owned persisted data.</summary>
    Drop,
}

/// <summary>
/// Reports index-specific metadata prerequisites without opening a connection or evaluating source values.
/// </summary>
internal static class GraphNodeIndexSupport
{
    internal static GraphSupport Inspect<TGraphKey, TNodeKey>(
        GraphNodeIndexBinding<TGraphKey, TNodeKey> binding,
        GraphMutationBinding<TGraphKey> mutation,
        GraphNodeIndexOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
    {
        binding.Validate();

        if (!Enum.IsDefined(operation))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var descriptor = binding.Descriptor;

        if (operation is GraphNodeIndexOperation.Read or GraphNodeIndexOperation.Refresh
            && descriptor.Kind is GraphNodeIndexKind.Ordered)
        {
            var native = GraphNodeIndexKeyOrder.InspectNative(
                descriptor.Sources[0].SortKey
                ?? throw new GraphMappingException("An ordered index has no captured sort-key mapping."),
                binding.Execution.Descriptor.ProviderName
                ?? throw new GraphMappingException("The selected node index has no qualified native provider."));

            if (native.Status is not GraphSupportStatus.Supported)
            {
                return native;
            }
        }

        if (operation is GraphNodeIndexOperation.Retire
            && descriptor.Storage is GraphNodeIndexStorage.Process)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("NodeIndexProcessReadersOwnTheirLifetime")]);
        }

        if (operation is GraphNodeIndexOperation.Refresh
            && descriptor is { Kind: GraphNodeIndexKind.Ordered, Storage: GraphNodeIndexStorage.Process })
        {
            var order = GraphNodeIndexKeyOrder.Inspect(
                descriptor.Sources[0].SortKey
                ?? throw new GraphMappingException("An ordered index has no captured sort-key mapping."),
                descriptor.NullOrder,
                binding.Execution.Descriptor.ProviderName
                ?? throw new GraphMappingException("The selected node index has no qualified native provider."));

            if (order.Status is GraphSupportStatus.Unsupported or GraphSupportStatus.Undetermined)
            {
                return order;
            }

            if (order.Status is GraphSupportStatus.Conditional)
            {
                return new GraphSupport(
                    GraphSupportStatus.Conditional,
                    [.. order.Requirements, new GraphSupportRequirement("NodeIndexCompatibleHostViewRequired")]);
            }
        }

        var write = operation is not GraphNodeIndexOperation.Read
            && descriptor is not { Storage: GraphNodeIndexStorage.Process, Visibility: GraphNodeIndexVisibility.Fixed };

        if (write && mutation.ResolveExecutor() is not IGraphNodeIndexLifecycleExecutor)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("NodeIndexProtectedLifecycleExecutorRequired")]);
        }

        // WHY: Resolving the existing platform checks the actual registered provider, without inspecting any rows.
        _ = binding.Platform;

        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [
                new GraphSupportRequirement(
                    write
                        ? "NodeIndexCompatibleProtectedHostTransactionRequired"
                        : "NodeIndexCompatibleHostViewRequired"),
            ]);
    }
}
