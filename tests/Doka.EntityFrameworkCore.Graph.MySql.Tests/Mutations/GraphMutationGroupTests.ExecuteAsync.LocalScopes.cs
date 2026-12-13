namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphMutationGroupTests
{
    /// <summary>Group children reuse physical locks but recheck originals after writes.</summary>
    [Theory]
    [MemberData(nameof(GraphDirectReadTests.SelectedTargets), MemberType = typeof(GraphDirectReadTests))]
    public async Task ExecuteAsync_RepeatedLocalAdd_LocksNodeRangeOnceAndReadsCurrentOriginal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await _fixture.CreateDatabaseAsync(
            target,
            GraphLocalEdgeMutationTests.Configure,
            hostFilters: false,
            accessRuleFilter: false,
            cancellationToken: cancellationToken);

        await using var setup = database.CreateContext();
        await GraphLocalEdgeMutationTests.SeedAsync(setup, cancellationToken);
        var capture = new NodeScopeCapture(database.Target.IsMariaDb);
        await using var host = database.CreateContext(interceptor: capture);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        var writer = host
            .Graph<GraphLocalEdgeMutationTests.LocalGraph>()
            .InGraph(7L)
            .Mutations();

        // Act
        var receipt = await writer.ExecuteAsync(
            async (children, callbackCancellationToken) =>
            {
                await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
                await children.AddEdgeAsync(1L, 2L, callbackCancellationToken);
            },
            cancellationToken);

        var stored = await host
            .Set<NativeEdge>()
            .CountAsync(cancellationToken);

        // Assert
        Assert.Equal(2L, receipt.CompletedOperationCount);
        Assert.Equal(1, stored);
        Assert.Equal(1, capture.Ranges);
        Assert.Equal(1, capture.IndexReadsBeforeLock);
        Assert.Equal(1, capture.IndexReadsAfterLock);
    }

    /// <summary>Counts physical node range acquisitions separately from endpoint point probes.</summary>
    private sealed class NodeScopeCapture : DbCommandInterceptor
    {
        private readonly string _rangePrefix;

        internal NodeScopeCapture(
            bool mariaDb
        )
        {
            // WHY: The MySQL range plan preserves multi-range costing with USE. MariaDB requires FORCE.
            _rangePrefix = mariaDb
                ? "SELECT COUNT(*) FROM `NativeNodes` FORCE INDEX"
                : "SELECT 1 FROM `NativeNodes` USE INDEX";
        }

        internal int Ranges { get; private set; }
        internal int IndexReadsBeforeLock { get; private set; }
        internal int IndexReadsAfterLock { get; private set; }

        /// <inheritdoc />
        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (command.CommandText.Contains("FROM information_schema.STATISTICS", StringComparison.Ordinal)
                && command
                    .Parameters
                    .Cast<DbParameter>()
                    .Any(parameter => parameter.Value is "NativeNodes"))
            {
                if (Ranges is 0)
                {
                    IndexReadsBeforeLock++;
                }
                else
                {
                    IndexReadsAfterLock++;
                }
            }

            if (command.CommandText.StartsWith(_rangePrefix, StringComparison.Ordinal)
                && command.CommandText.Contains("FOR UPDATE", StringComparison.Ordinal)
                && command.Parameters.Count == 1)
            {
                Ranges++;
            }

            return ValueTask.FromResult(result);
        }
    }
}
