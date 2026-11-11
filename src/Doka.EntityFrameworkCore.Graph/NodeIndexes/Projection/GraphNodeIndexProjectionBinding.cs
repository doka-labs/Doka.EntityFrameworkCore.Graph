namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares one native view between captured index rows and explicitly requested current Host data.</summary>
/// <typeparam name="TResult">The captured index result type.</typeparam>
internal sealed class GraphNodeIndexProjectionBinding<TResult>
{
    internal GraphNodeIndexProjectionBinding(
        GraphBinding host,
        object graphKey,
        GraphNodeIndexDescriptor index,
        GraphRelationalReadPlatform platform,
        Func<TResult, object> nodeKey,
        Func<GraphRelationalReadSession, GraphExecutionScope, CancellationToken,
            IAsyncEnumerable<TResult>> readInSession
    )
    {
        Host = host;
        GraphKey = graphKey;
        Index = index;
        Platform = platform;
        NodeKey = nodeKey;
        ReadInSession = readInSession;
    }

    internal GraphBinding Host { get; }
    internal object GraphKey { get; }
    internal GraphNodeIndexDescriptor Index { get; }
    internal GraphRelationalReadPlatform Platform { get; }
    internal Func<TResult, object> NodeKey { get; }

    internal Func<GraphRelationalReadSession, GraphExecutionScope, CancellationToken,
        IAsyncEnumerable<TResult>> ReadInSession { get; }
}
