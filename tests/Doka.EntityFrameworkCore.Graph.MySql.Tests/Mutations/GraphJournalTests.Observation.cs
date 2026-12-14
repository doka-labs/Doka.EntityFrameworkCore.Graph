namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphJournalTests
{
    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(Targets))]
    public async Task ExecuteAsync_JournalInventory_ReservesObservationThroughReaderDisposal(
        string target
    )
    {
        await VerifyObservationAsync(
            target,
            "TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)",
            TestContext.Current.CancellationToken);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task ExecuteAsync_ProjectionCount_ReservesObservationThroughReaderDisposal(
        string target
    ) => await VerifyObservationAsync(target, "SELECT dg_rows, dg_kind;", TestContext.Current.CancellationToken);

    private async Task VerifyObservationAsync(
        string target,
        string fragment,
        CancellationToken cancellationToken
    )
    {
        // Arrange
        await using var database = await CreateAsync(target, cancellationToken);
        var interceptor = new ReceiptObserver(fragment);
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

    private sealed class ReceiptObserver : DbCommandInterceptor
    {
        private readonly string _fragment;

        internal ReceiptObserver(
            string fragment
        )
        {
            _fragment = fragment;
        }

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
            if (Matches(command))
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
            if (Matches(command))
            {
                AtDisposal = Attempt(CancellationToken.None);
            }

            return result;
        }

        private bool Matches(
            DbCommand command
        ) => command.CommandText.Contains(_fragment, StringComparison.Ordinal);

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
