namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks the shared native callback owner and exact source receipts on actual held leases.</summary>
public sealed partial class GraphNativeDiagnosticsSettlementTests
{
    private const string ExpectedSql = "SELECT 1";
    private readonly GraphDatabaseFixture _fixture;

    /// <summary>Uses the existing native database owner for callback and receipt qualification.</summary>
    /// <param name="fixture">The owner of isolated databases on the selected native profiles.</param>
    public GraphNativeDiagnosticsSettlementTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Gets both diagnostics routes with synchronous, completed and suspended callbacks.</summary>
    public static TheoryData<string, bool, string, string> CallbackCases
    {
        get
        {
            var cases = new TheoryData<string, bool, string, string>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var hostRoute in new[] { false, true })
                {
                    foreach (var mode in new[] { "sync", "completed", "pending" })
                    {
                        foreach (var outcome in new[] { "success", "failure", "rewrite" })
                        {
                            cases.Add(target.Alias, hostRoute, mode, outcome);
                        }
                    }
                }
            }

            return cases;
        }
    }

    /// <summary>Gets independent ordinary aggregation and mutation-boundary cleanup ownership.</summary>
    public static TheoryData<string, bool> CleanupCases
    {
        get
        {
            var cases = new TheoryData<string, bool>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                cases.Add(target.Alias, false);
                cases.Add(target.Alias, true);
            }

            return cases;
        }
    }

    private static object PrivateField(
        object owner,
        string name
    ) => owner
            .GetType()
            .GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)
            ?.GetValue(owner)
        ?? throw new InvalidOperationException("The actual private receipt owner is absent: " + name);

    private sealed class RejectedCommand : DbCommand
    {
        private readonly Exception _cleanup;

        internal RejectedCommand(
            Exception cleanup
        )
        {
            _cleanup = cleanup;
        }

        internal int DisposeCount { get; private set; }

        [AllowNull]
        public override string CommandText { get; set; } = ExpectedSql;

        public override int CommandTimeout { get; set; }
        public override CommandType CommandType { get; set; } = CommandType.Text;
        public override bool DesignTimeVisible { get; set; }
        public override UpdateRowSource UpdatedRowSource { get; set; }
        protected override DbConnection? DbConnection { get; set; }
        protected override DbTransaction? DbTransaction { get; set; }
        protected override DbParameterCollection DbParameterCollection => throw new InvalidOperationException();
        public override void Cancel() => throw new InvalidOperationException();
        public override void Prepare() => throw new InvalidOperationException();
        public override int ExecuteNonQuery() => throw new InvalidOperationException();
        public override object ExecuteScalar() => throw new InvalidOperationException();
        protected override DbParameter CreateDbParameter() => throw new InvalidOperationException();

        protected override DbDataReader ExecuteDbDataReader(
            CommandBehavior behavior
        ) => throw new InvalidOperationException();

        protected override void Dispose(
            bool disposing
        )
        {
            // WHY: Complete the framework lifecycle before injecting the fixture's independent
            // cleanup failure, so the original rejection still owns its exact later error object.
            base.Dispose(disposing);

            if (disposing)
            {
                DisposeCount++;

                throw _cleanup;
            }
        }
    }

    private sealed class CleanupReader : ForwardingDbDataReader
    {
        private readonly Exception _cleanup;

        internal CleanupReader(
            Exception cleanup
        ) : base(new DataTable().CreateDataReader())
        {
            _cleanup = cleanup;
        }

        internal int DisposeCount { get; private set; }
        internal TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        internal TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        protected override async ValueTask DisposeReaderAsync()
        {
            DisposeCount++;
            Entered.TrySetResult();
            await Release.Task;
            await Inner.DisposeAsync();

            throw _cleanup;
        }
    }
}
