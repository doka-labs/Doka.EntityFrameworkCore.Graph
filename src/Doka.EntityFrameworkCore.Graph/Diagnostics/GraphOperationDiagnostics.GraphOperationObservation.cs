namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphOperationDiagnostics
{
    /// <summary>Retains only diagnostic categories and monotonic timing for one observed operation.</summary>
    internal sealed class GraphOperationObservation : IDisposable
    {
        private readonly Activity? _activity;
        private readonly string _operation;
        private readonly Activity? _previousActivity;
        private readonly string _provider;
        private readonly long _started = Stopwatch.GetTimestamp();
        private Exception? _boundaryFailure;
        private string? _budget;
        private bool _cleanupFailed;
        private bool _completed;
        private bool _disposed;
        private string _outcome = "incomplete";
        private string? _rollback;

        internal GraphOperationObservation(
            string operation,
            string provider,
            Activity? activity,
            Activity? previousActivity
        )
        {
            _operation = operation;
            _provider = provider;
            _activity = activity;
            _previousActivity = activity is null
                ? null
                : previousActivity;

            // WHY: Numeric ledgers are opt-in independently of tracing and operation timing.
            // Independent Core budget scopes share this fixed aggregate, not each other's limits.
            ExecutionObservations = s_executionMetrics.IsEnabled
                ? new GraphExecutionObservations(aggregateScopes: true)
                : null;

            try
            {
                _activity?.SetTag("graph.operation", operation);
                _activity?.SetTag("graph.provider", provider);
            }
            catch (Exception)
            {
                // WHY: Host listener failures must not change a graph result or replace native failures.
            }
        }

        internal bool IsActive => !Volatile.Read(ref _disposed);
        internal GraphExecutionObservations? ExecutionObservations { get; }

        /// <summary>Stops this logical lifetime once and releases its ambient ownership.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            Volatile.Write(ref _disposed, true);
            _boundaryFailure = null;

            if (ReferenceEquals(s_current.Value, this))
            {
                s_current.Value = null;
                GraphExecutionObservationContext.Current = null;
            }

            var tags = new TagList
            {
                { "graph.operation", _operation },
                { "graph.provider", _provider },
                { "graph.outcome", _outcome },
            };

            if (_budget is not null)
            {
                tags.Add("graph.budget", _budget);
            }

            if (_rollback is not null)
            {
                tags.Add("graph.rollback", _rollback);
                tags.Add("graph.cleanup_failed", _cleanupFailed);
            }

            s_executionMetrics.Complete(ExecutionObservations, tags);

            // WHY: Every observation is optional. Listener exceptions must not break another
            // listener's completion or alter the original database/cleanup outcome.
            try
            {
                s_operations.Add(1, tags);
            }
            catch
            {
                // ignored
            }

            try
            {
                s_duration.Record(
                    Stopwatch.GetElapsedTime(_started)
                        .TotalSeconds,
                    tags);
            }
            catch
            {
                // ignored
            }

            if (_activity is not null)
            {
                StopActivity(_activity, _previousActivity);
            }
        }

        /// <summary>Records the known result only after the operation's required cleanup has completed.</summary>
        internal void Complete(
            Exception? failure,
            GraphStopReason stopReason = GraphStopReason.Completed,
            bool earlyDisposal = false
        )
        {
            if (_completed)
            {
                return;
            }

            _completed = true;
            _outcome = failure switch
            {
                OperationCanceledException => "cancelled",
                GraphBudgetExceededException => "budget_exceeded",
                null when stopReason is not GraphStopReason.Completed => "partial",
                null when earlyDisposal => "disposed",
                null => "completed",
                _ => "failed",
            };

            _budget = failure is GraphBudgetExceededException budget
                ? BudgetCategory(budget.StopReason)
                : BudgetCategory(stopReason);

            if (!ReferenceEquals(failure, _boundaryFailure))
            {
                _rollback = null;
                _cleanupFailed = false;
            }

            // WHY: Match the current completed boundary by identity, but do not retain an exception
            // (and its possible Host payloads) in a completed diagnostic execution context.
            _boundaryFailure = null;

            try
            {
                _activity?.SetTag("graph.outcome", _outcome);

                if (_budget is not null)
                {
                    _activity?.SetTag("graph.budget", _budget);
                }

                if (_rollback is not null)
                {
                    _activity?.SetTag("graph.rollback", _rollback);
                    _activity?.SetTag("graph.cleanup_failed", _cleanupFailed);
                }

                _activity?.SetStatus(
                    failure is null
                        ? ActivityStatusCode.Ok
                        : ActivityStatusCode.Error);
            }
            catch
            {
                // WHY: Diagnostics never replaces the original execution or cleanup exception.
            }
        }

        internal void RecordBoundary(
            Exception failure
        )
        {
            if (GraphFailures.Inspect(failure) is not { } boundary)
            {
                return;
            }

            _boundaryFailure = failure;
            _rollback = boundary.Disposition switch
            {
                GraphRollbackDisposition.NoRollbackNeededHostUsable => "not_needed_host_usable",
                GraphRollbackDisposition.ScopeRolledBackHostUsable => "scope_rolled_back_host_usable",
                GraphRollbackDisposition.HostRollbackRequired => "host_rollback_required",
                GraphRollbackDisposition.HostAlreadyRolledBack => "host_already_rolled_back",
                _ => "unknown",
            };

            _cleanupFailed = boundary.CleanupFailures.Count != 0;
        }

        /// <summary>Rebinds an open stream's context for resumed native work without owning a new activity.</summary>
        internal Activation Activate() => new(this);

        private static string? BudgetCategory(
            GraphStopReason reason
        ) => reason switch
        {
            GraphStopReason.Completed => null,
            GraphStopReason.ElapsedTimeLimit => "elapsed_time",
            GraphStopReason.TransitionLimit => "transitions",
            GraphStopReason.RetainedStateLimit => "retained_states",
            _ => "unspecified",
        };

        internal readonly struct Activation : IDisposable
        {
            private readonly GraphOperationObservation? _previous;
            private readonly Activity? _previousActivity;
            private readonly bool _changed;
            private readonly bool _changedActivity;
            private readonly GraphExecutionObservations? _previousObservations;

            internal Activation(
                GraphOperationObservation observation
            )
            {
                _previous = s_current.Value;
                _previousObservations = GraphExecutionObservationContext.Current;
                _previousActivity = Activity.Current;
                _changed = observation.IsActive && !ReferenceEquals(_previous, observation);
                _changedActivity = observation is { IsActive: true, _activity: not null }
                    && !ReferenceEquals(_previousActivity, observation._activity);

                if (_changed)
                {
                    s_current.Value = observation;
                    GraphExecutionObservationContext.Current = observation.ExecutionObservations;
                }

                if (_changedActivity)
                {
                    Activity.Current = observation._activity;
                }
            }

            public void Dispose()
            {
                if (_changed)
                {
                    s_current.Value = _previous;
                    GraphExecutionObservationContext.Current = _previousObservations;
                }

                if (_changedActivity)
                {
                    Activity.Current = _previousActivity;
                }
            }
        }
    }
}
