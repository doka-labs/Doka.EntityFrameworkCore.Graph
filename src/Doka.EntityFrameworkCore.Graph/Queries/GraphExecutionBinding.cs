namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds a context rental and graph reference to the resolved Host and call query budgets.</summary>
internal sealed class GraphExecutionBinding<TGraphKey>
    where TGraphKey : notnull
{
    internal GraphExecutionBinding(
        GraphBinding hostBinding,
        GraphReference<TGraphKey> graph,
        GraphQueryOptions? options
    )
    {
        graph.EnsureValid();

        if (graph.Domain is null
            || !graph.Domain.Equals(hostBinding.ReferenceDomain))
        {
            throw new ArgumentException("Execution requires the binding's complete graph reference.", nameof(graph));
        }

        HostBinding = hostBinding;
        Graph = graph;
        GraphInstance = GraphInstanceKey.Of(graph.Key);
        Options = GraphQueryOptions.Resolve(options, hostBinding.QueryDefaults, hostBinding.QueryLimits);
    }

    internal GraphBinding HostBinding { get; }
    internal GraphReference<TGraphKey> Graph { get; }

    /// <summary>Gets the typed native carrier of the same graph-instance key.</summary>
    internal GraphInstanceKey<TGraphKey> GraphInstance { get; }

    internal GraphQueryOptions Options { get; }
    internal DbContext Context => HostBinding.Context;
    internal GraphModelDescriptor Descriptor => HostBinding.Descriptor;

    /// <summary>Checks rental identity and model identity without starting an execution clock or database IO.</summary>
    internal void Validate() => HostBinding.Validate();

    /// <summary>Resolves the native executor only when a terminal or explicit support inspection needs it.</summary>
    internal GraphQueryExecutor ResolveExecutor()
    {
        Validate();
        var services = ((IInfrastructure<IServiceProvider>)Context).Instance;
        var executor = services.GetService<GraphQueryExecutor>()
            ?? throw new GraphQueryException(
                GraphQueryFailureReason.MissingExecutor,
                "Register the matching native graph query executor before executing graph queries.");

        if (!string.Equals(executor.ProviderName, Descriptor.ProviderName, StringComparison.Ordinal))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.ProviderMismatch,
                "The query executor does not match this graph binding's native provider.");
        }

        return executor;
    }
}
