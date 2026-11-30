namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares one native view between captured index rows and explicitly requested current Host data.</summary>
/// <typeparam name="TResult">The captured index result type.</typeparam>
internal sealed class GraphNodeIndexProjectionBinding<TResult>
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    internal GraphNodeIndexProjectionBinding(
        GraphBinding host,
        GraphInstanceKey graphKey,
        GraphNodeIndexDescriptor index,
        GraphRelationalReadPlatform platform,
        Func<TResult, GraphKeyDescriptor, object?[]> splitNodeKey,
        Func<GraphRelationalReadSession, GraphExecutionScope, CancellationToken,
            IAsyncEnumerable<TResult>> readInSession
    )
    {
        Host = host;
        GraphKey = graphKey;
        Index = index;
        Platform = platform;
        SplitNodeKey = splitNodeKey;
        ReadInSession = readInSession;
    }

    internal GraphBinding Host { get; }
    internal GraphInstanceKey GraphKey { get; }
    internal GraphNodeIndexDescriptor Index { get; }

    internal GraphRelationalReadPlatform Platform { get; }

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Splits the typed node key of one result into the mapped values of the given key descriptor.</summary>
    internal Func<TResult, GraphKeyDescriptor, object?[]> SplitNodeKey { get; }

    internal Func<GraphRelationalReadSession, GraphExecutionScope, CancellationToken,
        IAsyncEnumerable<TResult>> ReadInSession { get; }
}
