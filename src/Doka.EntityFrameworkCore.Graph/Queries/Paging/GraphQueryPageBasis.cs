namespace Doka.EntityFrameworkCore.Graph;

// WHY: Release awaits owned asynchronous resources, such as readers, enumerators, sessions or cleanup commands, and
// keeps original and cleanup failures in order; a synchronous Dispose would have to block on that work, so the type
// offers only DisposeAsync.
/// <summary>Stores one complete composed native scalar projection for count and ordered page reuse.</summary>
/// <remarks>
/// Unsupported output carriers retain the direct reference; no CLR ordering or filtering is substituted.
/// </remarks>
internal sealed partial class GraphQueryPageBasis<TResult> : IAsyncDisposable
{
    private readonly string _address;
    private readonly bool _copyDirect;
    private readonly GraphRelationalInputProjectionLayout _layout;
    private readonly IReadOnlyList<GraphQueryOrder> _order;
    private readonly GraphQueryPageBasisPlatform _platform;
    private bool _created;
    private bool _disposed;
    private long _retained = 1;
    private bool _uncertain;

    private GraphQueryPageBasis(
        GraphQueryPageBasisPlatform platform,
        GraphRelationalInputProjectionLayout layout,
        IReadOnlyList<GraphQueryOrder> order,
        bool copyDirect
    )
    {
        _platform = platform;
        _layout = layout;
        _order = order;
        _copyDirect = copyDirect;
        _address = platform.Sql.DelimitIdentifier(
            "dg_basis_"
            + Guid
                .NewGuid()
                .ToString("N"));

        platform.Execution.Retain(1);
    }

    internal long Count { get; private set; }
    internal bool HasOrderIndex { get; private set; }

    /// <inheritdoc />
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
            if (_created)
            {
                _ = await GraphResultBasisCommand
                    .RunCleanupAsync(
                        _platform.Command(_platform.Drop(_address), true),
                        async command =>
                        {
                            await CompleteAsync(command, CancellationToken.None)
                                .ConfigureAwait(false);

                            return true;
                        })
                    .ConfigureAwait(false);

                _created = false;
            }
        }
        catch (Exception cleanup)
        {
            failure = cleanup;
        }

        failure = GraphReadCleanup.Release(_platform.Execution, _retained, failure);
        _retained = 0;

        if (_uncertain || failure is not null)
        {
            var state = new GraphQueryException(
                GraphQueryFailureReason.CleanupRequiresHostAbort,
                "Result-basis ownership or cleanup is uncertain; abort the Host work unit and discard its session.")
            {
                Data =
                {
                    ["RequiresHostAbort"] = true,
                    ["RequiresSessionDiscard"] = true,
                },
            };

            GraphReadCleanup.Throw(
                failure is null
                    ? state
                    : new AggregateException(state, failure));
        }
    }

    private string ColumnList() => string.Join(
        ", ",
        Enumerable
            .Range(0, _layout.StoreTypes.Length)
            .Select(Column));
}
