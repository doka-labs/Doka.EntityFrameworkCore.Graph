namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Checks genuine cleanup command policy after the forward execution was canceled.</summary>
public sealed class GraphCleanupHostTimeoutTests
{
    private readonly GraphDatabaseFixture _fixture;

    public GraphCleanupHostTimeoutTests(
        GraphDatabaseFixture fixture
    )
    {
        _fixture = fixture;
    }

    /// <summary>Checks the native default, unlimited and finite Host policy for both storage lifetimes.</summary>
    public static TheoryData<string, bool, int?> Cases
    {
        get
        {
            var cases = new TheoryData<string, bool, int?>();

            var selectedTargets = MariaDbTarget.Selected();

            // WHY: Preserve catalog order when generating each selected native target's test cases.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var targetIndex = 0; targetIndex < selectedTargets.Count; targetIndex++)
            {
                var target = selectedTargets[targetIndex];
                foreach (var installed in new[] { false, true })
                {
                    cases.Add(target.Alias, installed, null);
                    cases.Add(target.Alias, installed, 0);
                    cases.Add(target.Alias, installed, 67);
                }
            }

            return cases;
        }
    }

    /// <summary>Retains Host timeout and original native ownership without another Graph wallclock deadline.</summary>
    [Theory]
    [MemberData(nameof(Cases))]
    public async Task Cancel_Canceled_ForwardScopeDoesNotCancelOrRetimeOwnedCleanup(
        string target,
        bool installed,
        int? configuredTimeout
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            model =>
            {
                NativeGraphDefinitions.ConfigureScalar(model);

                if (installed)
                {
                    model.HasGraph<NativeDirectedGraph>(graph => graph.UseInstalledWorksets("CleanupPolicy"));
                }
            },
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        var capture = new CleanupCapture();
        await using var context = database.CreateContext(interceptor: capture);
        context.Database.SetCommandTimeout(configuredTimeout);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        using var forward = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        // WHY: Unlimited executions omit retained-state accounting; this check explicitly
        // enables that account so successful cleanup must prove a balanced zero.
        var execution = new GraphExecutionScope(
            new GraphQueryOptions { MaxRetainedSearchStates = 4096 },
            forward.Token);

        await using var session = await MySqlGraphSession.OpenAsync(
            GraphBinding.Create(context, typeof(NativeDirectedGraph)),
            execution,
            true,
            forward.Token);

        await using var tables = new MySqlGraphSetTable(session, GraphInstanceKey.Of(7L));
        capture.Address = await tables.CreateAsync(forward.Token);
        int nativeDefault;

        await using (var command = context
            .Database
            .GetDbConnection()
            .CreateCommand())
        {
            nativeDefault = command.CommandTimeout;
        }

        // Act
        // WHY: The test synchronously interrupts the pending native actor before releasing or inspecting cleanup.
        // ReSharper disable once MethodHasAsyncOverload
        forward.Cancel();
        capture.Enabled = true;

        // WHY: The Act phase deliberately closes tables and session before Assert.NotEmpty(capture.Commands); and the
        // subsequent native-state/cleanup assertions; the using declaration remains a failure-path owner if the Act
        // phase throws.
        // ReSharper disable once DisposeOnUsingVariable
        await tables.DisposeAsync();

        // WHY: Act closes the session before the assertions; the using declaration only covers failure paths.
        // ReSharper disable once DisposeOnUsingVariable
        await session.DisposeAsync();

        // Assert
        Assert.NotEmpty(capture.Commands);
        Assert.All(
            capture.Commands,
            command =>
            {
                Assert.Equal(configuredTimeout ?? nativeDefault, command.Timeout);
                Assert.False(command.Token.CanBeCanceled);
            });

        Assert.True(forward.IsCancellationRequested);
        Assert.Equal(0L, execution.RetainedRecords);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.Empty(context.ChangeTracker.Entries());
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private sealed class CleanupCapture : DbCommandInterceptor
    {
        internal string? Address { get; set; }
        internal bool Enabled { get; set; }
        internal List<(int Timeout, CancellationToken Token)> Commands { get; } = [];

        public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<int> result,
            CancellationToken cancellationToken = default
        )
        {
            if (Enabled
                && Address is { } address
                && command.CommandText.Contains(address, StringComparison.Ordinal)
                && (command.CommandText.StartsWith("DELETE ", StringComparison.Ordinal)
                    || command.CommandText.StartsWith("DROP ", StringComparison.Ordinal)))
            {
                Commands.Add((command.CommandTimeout, cancellationToken));
            }

            return ValueTask.FromResult(result);
        }
    }
}
