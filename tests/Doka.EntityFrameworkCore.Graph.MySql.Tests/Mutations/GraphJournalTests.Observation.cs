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
        await using var observed = await ObservationCase.CreateAsync(
            this,
            target,
            "TABLE_NAME IN (@instanceTable, @nodeTable, @edgeTable)",
            cancellationToken);

        // Act
        await Capture(observed.Host)
            .AddEdgeAsync("b", "a", observed.Result.ReadAsync, cancellationToken);

        // Assert
        AssertObservationRejected(observed.Interceptor);
    }

    [Theory(SkipTestWithoutData = true)]
    [MemberData(nameof(MariaDbTargets))]
    public async Task ExecuteAsync_ProjectionCount_ReservesObservationThroughReaderDisposal(
        string target
    )
    {
        // Arrange
        var cancellationToken = TestContext.Current.CancellationToken;
        await using var observed = await ObservationCase.CreateAsync(
            this,
            target,
            "SELECT dg_rows, dg_kind;",
            cancellationToken);

        // Act
        await Capture(observed.Host)
            .AddEdgeAsync("b", "a", observed.Result.ReadAsync, cancellationToken);

        // Assert
        AssertObservationRejected(observed.Interceptor);
    }

    private static void AssertObservationRejected(
        ReceiptObserver interceptor
    )
    {
        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(interceptor.AtRead)
                .Reason);

        Assert.Equal(
            GraphMutationRejectionReason.StateInvariantViolation,
            Assert.IsType<GraphMutationRejectedException>(interceptor.AtDisposal)
                .Reason);
    }

    /// <summary>
    /// Owns the database, the observed Host context and its open transaction of one observation case.
    /// </summary>
    private sealed class ObservationCase : IAsyncDisposable
    {
        private readonly NativeDatabase _database;
        private readonly IDbContextTransaction _transaction;

        private ObservationCase(
            NativeDatabase database,
            NativeContext host,
            IDbContextTransaction transaction,
            ReceiptObserver interceptor
        )
        {
            _database = database;
            Host = host;
            _transaction = transaction;
            Interceptor = interceptor;
        }

        internal NativeContext Host { get; }
        internal ReceiptObserver Interceptor { get; }
        internal Result Result { get; } = new();

        public async ValueTask DisposeAsync()
        {
            await _transaction.DisposeAsync();
            await Host.DisposeAsync();
            await _database.DisposeAsync();
        }

        internal static async Task<ObservationCase> CreateAsync(
            GraphJournalTests tests,
            string target,
            string fragment,
            CancellationToken cancellationToken
        )
        {
            var database = await tests.CreateAsync(target, cancellationToken);
            var interceptor = new ReceiptObserver(fragment);
            var host = database.CreateContext(interceptor: interceptor);
            await InstallAsync(host, cancellationToken);
            var transaction = await host.Database.BeginTransactionAsync(cancellationToken);
            interceptor.Binding = host
                .Graph<Membership>()
                .InGraph("graph")
                .Binding;

            return new ObservationCase(database, host, transaction, interceptor);
        }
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
