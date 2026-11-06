using System.Runtime.CompilerServices;

namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphOnlineRebuildTests
{
    private static async Task<FailureResult> FailureAsync<TEdgeKey>(
        NativeDatabase database,
        Func<NativeContext, long, GraphScope<long, string, TEdgeKey>> scope,
        string scenario,
        CancellationToken token
    )
        where TEdgeKey : notnull
    {
        await using var caller = database.CreateContext(interceptor: ObservationFault.Shared);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
        var expected = new InvalidOperationException("The native online fixture deliberately interrupts this phase.");
        var observation = ObservationFault.Attach(caller, expected);
        var phases = new List<GraphRebuildPhaseKind>();
        Exception? caught = null;
        var abortCanceled = false;
        var failure = await Record.ExceptionAsync(() => scope(caller, 7L)
            .Maintenance()
            .RebuildOnlineAsync(
                async (phase, phaseToken) =>
                {
                    phases.Add(phase.Kind);

                    if (scenario is "not-executed")
                    {
                        return;
                    }

                    if (phase.Kind is GraphRebuildPhaseKind.Abort)
                    {
                        abortCanceled = phaseToken.IsCancellationRequested;

                        if (scenario is "lost-invocation")
                        {
                            // WHY: Leave the proved committed capture for a fresh independent caller.
                            // This models lost invocation state, not an actual OS process termination.
                            throw new InvalidOperationException("The abandoned Host runner cannot perform recovery.");
                        }
                    }

                    if (scenario is "cleanup-failure"
                        && phase.Kind is GraphRebuildPhaseKind.Cleanup)
                    {
                        throw expected;
                    }

                    await using var host = database.CreateContext();
                    await using var transaction = await host.Database.BeginTransactionAsync(
                        phase.RequiredIsolation,
                        phaseToken);

                    if (scenario is "wrong-bind" or "swallowed-failure")
                    {
                        caught = await Record.ExceptionAsync(() => phase.ExecuteAsync(scope(host, 99L), phaseToken));
                        await transaction.RollbackAsync(phaseToken);

                        if (scenario is "wrong-bind")
                        {
                            GraphReadCleanup.Throw(caught);
                        }

                        return;
                    }

                    await phase.ExecuteAsync(scope(host, 7L), phaseToken);

                    if (scenario is "no-commit")
                    {
                        await transaction.RollbackAsync(phaseToken);

                        return;
                    }

                    await transaction.CommitAsync(phaseToken);

                    if (phase.Kind is GraphRebuildPhaseKind.PrepareCapture)
                    {
                        if (scenario is "cancel")
                        {
                            await cancellation.CancelAsync();
                        }

                        if (scenario is "lost-invocation")
                        {
                            throw expected;
                        }
                    }

                    if (scenario is "unknown-observation"
                        && phase.Kind is GraphRebuildPhaseKind.Activate)
                    {
                        // WHY: Activation has actually committed. Fail the real independent observation,
                        // then require a fresh caller to establish whether cleanup or abort is safe.
                        observation.Armed = true;
                    }
                },
                cancellation.Token));

        // WHY: Recovery deliberately borrows neither the lost invocation nor its canceled/faulted caller.
        await using var recovery = database.CreateContext();
        var before = await scope(recovery, 7L)
            .Maintenance()
            .InspectOnlineRebuildAsync(token);

        var after = await scope(recovery, 7L)
            .Maintenance()
            .RecoverOnlineRebuildAsync(
                (phase, phaseToken) => ExecuteAsync(database, scope, phase, phaseToken),
                token);

        return new FailureResult(
            failure,
            GraphFailures.Inspect(failure!)
                ?.OnlineRebuild,
            expected,
            caught,
            phases.ToArray(),
            before,
            after,
            abortCanceled,
            observation.Failures);
    }

    /// <summary>Owns one fixture fault without retaining a request or context in a singleton interceptor.</summary>
    private sealed class ObservationFault : DbCommandInterceptor
    {
        private static readonly ConditionalWeakTable<DbContext, FaultState>
            s_states = new();

        internal static ObservationFault Shared { get; } = new();

        internal static FaultState Attach(
            DbContext context,
            Exception failure
        )
        {
            var state = new FaultState(failure);
            s_states.Add(context, state);

            return state;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken
        )
        {
            if (eventData.Context is { } context
                && s_states.TryGetValue(context, out var fault)
                && fault.Armed
                && command.CommandText.StartsWith("SELECT ", StringComparison.Ordinal)
                && command.CommandText.Contains("`OnlineToken`", StringComparison.Ordinal)
                && command.CommandText.Contains("`OnlinePreviousGeneration`", StringComparison.Ordinal)
                && command.CommandText.Contains("`Maint_Scope`", StringComparison.Ordinal))
            {
                fault.Failures++;

                throw fault.Failure;
            }

            return ValueTask.FromResult(result);
        }
    }

    private sealed class FaultState
    {
        public FaultState(
            Exception failure
        )
        {
            Failure = failure;
        }

        internal Exception Failure { get; }
        internal bool Armed { get; set; }
        internal int Failures { get; set; }
    }

    private sealed record FailureResult(
        Exception? Failure,
        GraphOnlineRebuildFailure? Boundary,
        Exception Expected,
        Exception? Caught,
        GraphRebuildPhaseKind[] Phases,
        GraphOnlineRebuildStatus Before,
        GraphOnlineRebuildStatus After,
        bool AbortWasCanceled,
        int ObservationFaults
    );
}
