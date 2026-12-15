namespace Doka.EntityFrameworkCore.Graph.Tests;

public sealed partial class GraphRelationalWorkspaceCommandTests
{
    // WHY: Releasing it runs database I/O (ending the session and transaction and closing the context), which this code
    // performs only through asynchronous APIs; a synchronous Dispose could only block on that I/O.
    private sealed class NativeFixture : IAsyncDisposable
    {
        private NativeFixture(
            CountContext context,
            IDbContextTransaction transaction,
            GraphRelationalReadSession session,
            GraphExecutionScope execution
        )
        {
            Context = context;
            Transaction = transaction;
            Session = session;
            Execution = execution;
        }

        internal CountContext Context { get; }

        internal IDbContextTransaction Transaction { get; }

        internal GraphRelationalReadSession Session { get; }

        internal GraphExecutionScope Execution { get; }

        public async ValueTask DisposeAsync()
        {
            var failure = await GraphReadCleanup.CaptureAsync(Session, null);
            failure = await GraphReadCleanup.CaptureAsync(Transaction, failure);
            GraphReadCleanup.Throw(await GraphReadCleanup.CaptureAsync(Context, failure));
        }

        internal static async Task<NativeFixture> OpenAsync(
            CancellationToken cancellationToken
        )
        {
            var options = new DbContextOptionsBuilder<CountContext>().UseSqlite(
                    "Data Source=:memory:",
                    provider => provider.UseGraphs())
                .Options;

            var context = new CountContext(options);
            IDbContextTransaction? transaction = null;
            GraphRelationalReadSession? session = null;

            try
            {
                await context.Database.OpenConnectionAsync(cancellationToken);
                await context.Database.EnsureCreatedAsync(cancellationToken);
                await context.Database.ExecuteSqlRawAsync(
                    "INSERT INTO \"CountRows\" (\"Id\") VALUES (1),(2),(3)",
                    cancellationToken);

                transaction = await context.Database.BeginTransactionAsync(
                    IsolationLevel.Serializable,
                    cancellationToken);

                var execution = new GraphExecutionScope(new GraphQueryOptions(), cancellationToken);
                var platform = SqliteGraphReadPlatform.Instance;
                session = await platform.OpenSessionAsync(
                    GraphBinding.Create(context, typeof(CountGraph)),
                    execution,
                    cancellationToken);

                await session.RequireReadViewAsync(
                    [context.Model.FindEntityType(typeof(CountRow))!],
                    cancellationToken);

                return new NativeFixture(context, transaction, session, execution);
            }
            catch (Exception primary)
            {
                var failure = await GraphReadCleanup.CaptureAsync(session, primary);
                failure = await GraphReadCleanup.CaptureAsync(transaction, failure);
                GraphReadCleanup.Throw(await GraphReadCleanup.CaptureAsync(context, failure));

                throw;
            }
        }

        internal async Task<long> CountAsync(
            CancellationToken cancellationToken
        )
        {
            await using var command = Context
                .Database
                .GetDbConnection()
                .CreateCommand();

            command.Transaction = Transaction.GetDbTransaction();
            command.CommandText = CountSql;

            return Convert.ToInt64(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture);
        }
    }
}
