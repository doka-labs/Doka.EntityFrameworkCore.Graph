using System.Diagnostics;

namespace Doka.EntityFrameworkCore.Graph.Benchmarks;

public partial class NativeNodeIndexMaintenanceBenchmarks
{
    private sealed class DriverExecutions : IDisposable
    {
        // WHY: The driver callback that counts executions is shared by the process and receives no benchmark context;
        // AsyncLocal scopes the count to the current benchmark's asynchronous flow.
        private static readonly AsyncLocal<DriverExecutions?> s_current = new();
        private readonly ActivityListener _listener;
        private readonly DriverExecutions? _previous;
        private long _count;

        internal DriverExecutions()
        {
            _previous = s_current.Value;
            s_current.Value = this;
            _listener = new ActivityListener
            {
                ShouldListenTo = static source => source.Name is "MySqlConnector",

                // WHY: Execute activities include raw ADO storage writes that EF interception cannot observe.
                // Propagation-only sampling needs no SQL/connection tags; the observer retains just a count.
                Sample = static (ref _)
                    => ActivitySamplingResult.PropagationData,
                ActivityStopped = Observe,
            };

            ActivitySource.AddActivityListener(_listener);
        }

        internal long Count => Volatile.Read(ref _count);

        public void Dispose()
        {
            s_current.Value = _previous;
            _listener.Dispose();
        }

        private void Observe(
            Activity activity
        )
        {
            if (ReferenceEquals(s_current.Value, this)
                && activity.OperationName is "Execute")
            {
                Interlocked.Increment(ref _count);
            }
        }
    }
}
