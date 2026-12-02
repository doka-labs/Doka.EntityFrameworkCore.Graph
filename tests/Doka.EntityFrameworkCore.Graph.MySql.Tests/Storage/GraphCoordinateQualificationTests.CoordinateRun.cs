namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphCoordinateQualificationTests
{
    /// <summary>Owns one coordinate read session and releases it before its transaction and database.</summary>
    private sealed class CoordinateRun : IAsyncDisposable
    {
        private readonly NativeContext _context;
        private readonly NativeDatabase _database;
        private readonly IDbContextTransaction _transaction;

        public CoordinateRun(
            NativeDatabase database,
            NativeContext context,
            IDbContextTransaction transaction,
            GraphRelationalCoordinateReadSession session,
            GraphBinding binding,
            GraphKeyComponentDescriptor localComponent,
            GraphKeyComponentDescriptor kindComponent
        )
        {
            _database = database;
            _context = context;
            _transaction = transaction;
            Session = session;
            Binding = binding;
            LocalComponent = localComponent;
            KindComponent = kindComponent;
        }

        internal GraphRelationalCoordinateReadSession Session { get; }
        internal GraphBinding Binding { get; }
        internal GraphKeyComponentDescriptor LocalComponent { get; }
        internal GraphKeyComponentDescriptor KindComponent { get; }

        public async ValueTask DisposeAsync()
        {
            await Session.DisposeAsync();
            await _transaction.DisposeAsync();
            await _context.DisposeAsync();
            await _database.DisposeAsync();
        }
    }
}
