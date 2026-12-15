namespace Doka.EntityFrameworkCore.Graph.Tests.Adjacency;

public sealed partial class GraphAdjacencyPhysicalPolicyTests
{
    private readonly struct OnlineRows : IGraphAdjacencyOnlinePhaseRows
    {
        private readonly OnlineProbe _probe;

        public OnlineRows(
            OnlineProbe probe
        )
        {
            _probe = probe;
        }

        public ValueTask<bool> BuildAsync(
            CancellationToken cancellationToken
        ) => ValueTask.FromResult(_probe.Complete);

        public ValueTask ActivateAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("activate");
            if (_probe.Failure is { } failure)
            {
                throw failure;
            }

            return ValueTask.CompletedTask;
        }

        public ValueTask WriteStageAsync(
            GraphOnlineRebuildStage stage,
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add(stage.ToString());
            return ValueTask.CompletedTask;
        }

        public ValueTask RetireTargetAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("delete-target");
            return ValueTask.CompletedTask;
        }

        public ValueTask<bool> CleanupAsync(
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("cleanup");
            return ValueTask.FromResult(_probe.Complete);
        }

        public ValueTask AdvanceRevisionAsync(
            ulong previous,
            CancellationToken cancellationToken
        )
        {
            _probe.Calls.Add("revision:" + previous);
            return ValueTask.CompletedTask;
        }

        public Exception Failure(
            string message
        ) => new InvalidOperationException(message);
    }
}
