namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeReaderViewTests
{
    /// <summary>Owns one native reader view and releases it before its frame, transaction and database.</summary>
    private sealed class ViewRun : IAsyncDisposable
    {
        private readonly MySqlCommand _command;
        private readonly NativeContext _context;
        private readonly NativeDatabase _database;
        private readonly MySqlGraphMutationScope _frame;
        private readonly IDbContextTransaction _transaction;

        public ViewRun(
            NativeDatabase database,
            NativeContext context,
            IDbContextTransaction transaction,
            MySqlGraphMutationScope frame,
            MySqlCommand command,
            MySqlGraphNativeReaderView view,
            CountingOwner owner
        )
        {
            _database = database;
            _context = context;
            _transaction = transaction;
            _frame = frame;
            _command = command;
            View = view;
            Owner = owner;
        }

        internal MySqlGraphNativeReaderView View { get; }
        internal CountingOwner Owner { get; }

        public async ValueTask DisposeAsync()
        {
            await View.DisposeAsync();
            await _command.DisposeAsync();
            await _frame.CompleteAsync(CancellationToken.None);
            await _frame.DisposeAsync();
            await _transaction.DisposeAsync();
            await _context.DisposeAsync();
            await _database.DisposeAsync();
        }
    }
}
