namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_JournalInventory_ReservesObservationThroughReaderDisposal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var database = await CreateAsync(target, cancellationToken);
        var interceptor = new InventoryObserver();
        await using var host = database.CreateContext(interceptor: interceptor);
        await InstallAsync(host, cancellationToken);
        await using var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
        interceptor.Binding = host
            .Graph<Membership>()
            .InGraph("graph")
            .Binding;

        var result = new Result();

        // Act
        await Capture(host)
            .AddEdgeAsync("b", "a", result.ReadAsync, cancellationToken);

        // Assert
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(interceptor.AtRead)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(interceptor.AtDisposal)
                .Reason);
    }

    private sealed class InventoryObserver : DbCommandInterceptor
    {
        internal GraphBinding? Binding { get; set; }
        internal Exception? AtRead { get; private set; }
        internal Exception? AtDisposal { get; private set; }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default
        )
        {
            if (IsInventory(command))
            {
                AtRead = Attempt(cancellationToken);
            }

            return ValueTask.FromResult(result);
        }

        public override InterceptionResult DataReaderDisposing(
            DbCommand command,
            DataReaderDisposingEventData eventData,
            InterceptionResult result
        )
        {
            if (IsInventory(command))
            {
                AtDisposal = Attempt(CancellationToken.None);
            }

            return result;
        }

        private static bool IsInventory(
            DbCommand command
        ) => command.CommandText.Contains(
            "TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)",
            StringComparison.Ordinal);

        private Exception? Attempt(
            CancellationToken cancellationToken
        )
        {
            var group = MySqlGraphMutationGroup.Find(Binding ?? throw new InvalidOperationException())
                ?? throw new InvalidOperationException();

            return Record.Exception(() =>
            {
                using var observation = group.Scope.BeginNativeScalarObservation(cancellationToken);
            });
        }
    }
}
