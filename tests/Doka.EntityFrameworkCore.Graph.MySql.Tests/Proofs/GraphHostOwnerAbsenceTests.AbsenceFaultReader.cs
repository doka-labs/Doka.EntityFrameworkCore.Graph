namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    /// <summary>Uses the shared ordinary forwarding foundation and owns only explicit test fault behavior.</summary>
    private sealed class AbsenceFaultReader
        : ForwardingDbDataReader
    {
        private readonly Exception _cleanupFailure;
        private readonly Exception _managedFailure;

        public AbsenceFaultReader(
            DbDataReader inner,
            Exception managedFailure,
            Exception cleanupFailure
        )
            : base(inner)
        {
            _managedFailure = managedFailure;
            _cleanupFailure = cleanupFailure;
        }

        internal int ManagedReadCalls { get; private set; }
        internal bool InnerDisposed { get; private set; }

        /// <inheritdoc />
        public override bool Read()
        {
            ManagedReadCalls++;

            throw _managedFailure;
        }

        /// <inheritdoc />
        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ManagedReadCalls++;

            return Task.FromException<bool>(_managedFailure);
        }

        /// <inheritdoc />
        protected override async ValueTask DisposeReaderAsync()
        {
            await Inner.DisposeAsync();
            InnerDisposed = true;

            throw _cleanupFailure;
        }

        /// <inheritdoc />
        protected override void DisposeReader(
            bool disposing
        )
        {
            if (disposing)
            {
                Inner.Dispose();
                InnerDisposed = true;

                throw _cleanupFailure;
            }
        }
    }
}
