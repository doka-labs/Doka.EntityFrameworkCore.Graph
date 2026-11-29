namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>Preserves foreign source failures across the public native exploratory coordinator.</summary>
public sealed class GraphForeignBudgetFailureTests
{
    private readonly GraphDatabaseFixture _fixture;
    private readonly ITestOutputHelper _output;

    /// <summary>Borrows the existing isolated native servers and test diagnostics.</summary>
    public GraphForeignBudgetFailureTests(
        GraphDatabaseFixture fixture,
        ITestOutputHelper output
    )
    {
        _fixture = fixture;
        _output = output;
    }

    /// <summary>Replays an actual earlier operation's exception through the next native source boundary.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExploreAsync_PublicExploration_PropagatesTheSameForeignBudgetExceptionFromItsNativeSource(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            configure: null,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await GraphDirectReadTests.SeedLiteralAsync(database, cancellationToken);
        var interceptor = new ForeignBudgetInterceptor();
        await using var context = database.CreateContext(interceptor: interceptor);
        await using var transaction = await context.Database.BeginTransactionAsync(
            IsolationLevel.RepeatableRead,
            cancellationToken);

        var original = context
            .Graph<NativeDirectedGraph>()
            .InGraph(7)
            .Structural();

        var captured = await CaptureRetainedFailureAsync(
            original
                .WithQueryOptions(new GraphQueryOptions { MaxRetainedSearchStates = 0 })
                .ReachabilityBetween(1, 4),
            cancellationToken);

        interceptor.Arm(captured);
        GraphReachabilityExploration? result = null;
        using var observation = database.Probe.Observe();

        // Act
        var error = await Record.ExceptionAsync(async () => result = await original
            .ReachabilityBetween(1, 4)
            .ExploreAsync(cancellationToken));

        var hostPreserved = ReferenceEquals(transaction, context.Database.CurrentTransaction);
        _output.WriteLine(
            "capturedBudget="
            + captured.Budget
            + "; interceptorThrows="
            + interceptor.ThrowCount
            + "; error="
            + (error?.GetType()
                    .FullName
                ?? "none")
            + "; resultComplete="
            + (result?.IsComplete.ToString() ?? "none")
            + "; resultStop="
            + (result?.StopReason.ToString() ?? "none")
            + "; openReaders="
            + database.Probe.OpenReaders
            + "; hostTransactionPreserved="
            + hostPreserved);

        // Assert
        Assert.Same(captured, error);
        Assert.Equal(1, interceptor.ThrowCount);
        Assert.Null(result);
        Assert.Equal(0, database.Probe.OpenReaders);
        Assert.True(hostPreserved);
        Assert.Same(transaction, context.Database.CurrentTransaction);
    }

    private static async Task<GraphBudgetExceededException> CaptureRetainedFailureAsync(
        GraphReachabilityQuery query,
        CancellationToken cancellationToken
    )
    {
        try
        {
            await query.ExecuteAsync(cancellationToken);
        }
        catch (GraphBudgetExceededException error)
        {
            if (error.Budget is not GraphBudgetKind.RetainedSearchStates)
            {
                throw new InvalidOperationException("The setup query did not hit its selected retained limit.", error);
            }

            return error;
        }

        throw new InvalidOperationException("The setup query unexpectedly completed with a zero retained limit.");
    }

    private sealed class ForeignBudgetInterceptor : DbCommandInterceptor
    {
        private GraphBudgetExceededException? _armed;
        private int _throwCount;

        internal int ThrowCount => Volatile.Read(ref _throwCount);

        internal void Arm(
            GraphBudgetExceededException error
        )
        {
            if (Interlocked.CompareExchange(ref _armed, error, null) is not null)
            {
                throw new InvalidOperationException("The source failure is already armed.");
            }
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            var error = Interlocked.Exchange(ref _armed, null);

            if (error is not null)
            {
                Interlocked.Increment(ref _throwCount);

                throw error;
            }

            return ValueTask.FromResult(result);
        }
    }
}
