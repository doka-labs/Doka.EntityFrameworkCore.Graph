namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Runs one online rebuilding phase inside an explicitly completed Host transaction.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
/// <param name="phase">The current invocation-owned phase.</param>
/// <param name="cancellationToken">The phase token, independent for required recovery.</param>
/// <returns>A task completing after the Host commits or rolls back its phase transaction.</returns>
[PublicAPI]
public delegate Task GraphRebuildPhaseRunner<TGraphKey, TNodeKey, TEdgeKey>(
    GraphRebuildPhase<TGraphKey, TNodeKey, TEdgeKey> phase,
    CancellationToken cancellationToken
)
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull;

/// <summary>Describes one single-use online rebuild phase without exporting a durable job handle.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key type.</typeparam>
/// <typeparam name="TNodeKey">The canonical node-key type.</typeparam>
/// <typeparam name="TEdgeKey">The logical edge-key type.</typeparam>
/// <remarks>The Host owns transaction creation and completion; callback return alone never proves commit.</remarks>
[PublicAPI]
public sealed class GraphRebuildPhase<TGraphKey, TNodeKey, TEdgeKey>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphOnlinePhaseExecution _execution = new();
    private readonly GraphOnlineRebuildOperation _operation;
    private readonly GraphMutationBinding<TGraphKey> _origin;

    internal GraphRebuildPhase(
        GraphMutationBinding<TGraphKey> origin,
        GraphOnlineRebuildOperation operation,
        GraphRebuildPhaseKind kind
    )
    {
        _origin = origin;
        _operation = operation;
        Kind = kind;
    }

    /// <summary>Gets the original complete graph reference required by the phase.</summary>
    public GraphReference<TGraphKey> Graph => _origin.Graph;

    /// <summary>Gets this phase's maintenance responsibility.</summary>
    public GraphRebuildPhaseKind Kind { get; }

    /// <summary>Gets the qualified isolation the Host supplies for this bounded native phase.</summary>
    public IsolationLevel RequiredIsolation => (_origin.ResolveExecutor() as IGraphOnlineRebuildExecutor)
        ?.OnlineRebuildIsolation
        ?? throw new InvalidOperationException("The online executor is no longer available.");

    internal GraphOnlineRebuildObservation Result { get; private set; }

    /// <summary>Executes this phase once using the matching graph and an explicit Host transaction.</summary>
    /// <param name="phaseGraph">The complete matching unrestricted structural binding.</param>
    /// <param name="cancellationToken">The token appropriate to this phase.</param>
    /// <returns>A task for native work only; the Host still explicitly completes its transaction.</returns>
    public Task ExecuteAsync(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> phaseGraph,
        CancellationToken cancellationToken
    )
    {
        var pending = _execution.Begin(cancellationToken);
        _execution.Publish(ExecuteCoreAsync(phaseGraph, cancellationToken));

        return pending;
    }

    private async Task ExecuteCoreAsync(
        GraphScope<TGraphKey, TNodeKey, TEdgeKey> phaseGraph,
        CancellationToken cancellationToken
    )
    {
        var nativeInvoked = false;

        try
        {
            ArgumentNullException.ThrowIfNull(phaseGraph);
            var binding = phaseGraph.Maintenance()
                .Binding;

            if (binding.Context.Database.CurrentTransaction is not { } transaction)
            {
                throw new InvalidOperationException("The Host must begin the phase's explicit transaction.");
            }

            _operation.PhaseTransaction = transaction.GetDbTransaction();
            _origin.RequireSameGraph(binding);
            binding.HostBinding.ValidateReferenceAddress();
            var executor = binding.ResolveExecutor() as IGraphOnlineRebuildExecutor
                ?? throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "The selected native executor does not provide the online rebuilding protocol.");

            GraphQueryQualification.EnsureExecutable(
                executor.InspectOnlineRebuildSupport<TGraphKey, TNodeKey, TEdgeKey>(binding));

            // WHY: Compatible phase contexts may declare stricter Host caps. The shared parent
            // still charges the whole rebuild, while the participant enforces this Host boundary.
            using var participant = Kind is GraphRebuildPhaseKind.Abort
                ? null
                : _operation
                    .Execution
                    ?.Restrict(binding.Options)
                    .Activate();

            nativeInvoked = true;
            Result = await executor
                .ExecuteOnlineRebuildPhaseAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    binding,
                    _operation,
                    Kind,
                    cancellationToken)
                .ConfigureAwait(false);

            if (Kind is GraphRebuildPhaseKind.PrepareCapture)
            {
                // WHY: Provisional native identity permits recovery if the Host commits and then
                // loses its response. It authorizes no dependent work before committed observation.
                _operation.Generation = Result.Generation;
                _operation.PreviousGeneration = Result.PreviousGeneration;
            }
        }
        catch (Exception failure)
        {
            // WHY: A Host callback may catch ExecuteAsync's exception. The outer protocol must still
            // reject that failed phase instead of interpreting callback return as successful work.
            _execution.Fail(failure);

            if (nativeInvoked)
            {
                _operation.NativeFailure = failure;
                _operation.NativeFailureInfo = GraphFailures.Inspect(failure);
            }

            throw;
        }
    }

    /// <summary>Drains started native work before an outer callback failure can start recovery.</summary>
    internal async Task RequireCompletedAsync()
    {
        // WHY: Draining started native work is mandatory even after the forward operation is canceled.
        var closure = _execution.Seal();
        await closure.Pending.ConfigureAwait(false);

        if (_execution.Failure is { } failure)
        {
            GraphReadCleanup.Throw(failure);
        }

        if (!closure.Started
            || closure.WasRunning)
        {
            throw new InvalidOperationException("The Host phase runner did not await a successful phase execution.");
        }
    }

    /// <summary>Awaits only work that actually started without manufacturing a missing-execution failure.</summary>
    internal Task QuiesceAsync() => _execution.Seal()
        .Pending;

    /// <summary>Checks the actual borrowed phase transaction rather than only the origin context.</summary>
    internal void RequireTransactionCompleted()
    {
        if (_operation.HasUnfinishedPhaseTransaction)
        {
            throw new InvalidOperationException("The Host phase runner left its actual native transaction active.");
        }
    }
}
