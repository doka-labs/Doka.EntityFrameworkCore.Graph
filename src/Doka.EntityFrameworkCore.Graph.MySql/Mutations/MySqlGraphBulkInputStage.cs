namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: Releasing it runs database I/O (releasing the native workspace and its open readers), which this code performs
// only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
/// <summary>Completes finite input before authoritative effects, spilling typed scalars to native storage.</summary>
internal sealed partial class
    MySqlGraphBulkInputStage<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> : IAsyncDisposable
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
    where TCorrelation : notnull
{
    private const int DirectInputLimit = 128;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly List<object?[]> _direct = [];
    private readonly Queue<GraphRelationalMutationInputRow> _page = new();
    private readonly bool _references;
    private readonly GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> _request;
    private MySqlGraphWorksetContext _context;
    private bool _disposed;
    private long _lastNativeOrdinal;
    private long _nextReadPosition;
    private MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey>? _outputs;
    private long _retained;
    private MySqlGraphTemporaryWorkspace.Table? _table;
    private MySqlGraphTemporaryWorkspace? _workspace;

    internal MySqlGraphBulkInputStage(
        MySqlGraphMutationScope frame,
        GraphBulkRequest<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> request,
        bool references
    )
    {
        Frame = frame;
        _request = request;
        _references = references;
        Layout = new MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation>(
            request,
            references);
    }

    internal MySqlGraphMutationScope Frame { get; }
    internal GraphExecutionScope Execution => Frame.Execution;
    internal MySqlGraphBulkInputLayout<TGraphKey, TNodeKey, TEdgeKey, TInput, TData, TCorrelation> Layout { get; }
    internal long Count { get; private set; }

    /// <summary>Gets whether a returned scalar array is newly read rather than borrowed from direct capture.</summary>
    internal bool ReadsNativeSnapshots => _table is not null;

    internal MySqlGraphDirectEffects<TGraphKey, TNodeKey, TEdgeKey> Outputs => _outputs
        ?? throw Invalid("This execution did not request generated output publication.");

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        Exception? failure = null;

        try
        {
            if (_workspace is not null)
            {
                await _workspace
                    .CleanupAsync(CancellationToken.None)
                    .ConfigureAwait(false);
            }
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        failure = await GraphReadCleanup
            .CaptureAsync(_outputs, failure)
            .ConfigureAwait(false);

        try
        {
            Layout.ReleaseDomains();
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        try
        {
            Execution.Release(_retained);
        }
        catch (Exception cleanup)
        {
            failure = GraphReadCleanup.Combine(failure, cleanup);
        }

        _retained = 0;
        _direct.Clear();
        _page.Clear();

        GraphReadCleanup.Throw(failure);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
