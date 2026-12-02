namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphNativeReaderViewTests
{
    /// <summary>Counts every data access, which the view must never forward to the Host owner.</summary>
    private sealed class CountingOwner : ForwardingDbDataReader
    {
        public CountingOwner(
            DbDataReader inner
        )
            : base(inner) { }

        internal int Reads { get; private set; }

        public override bool Read()
        {
            Reads++;

            return Inner.Read();
        }

        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            Reads++;

            return Inner.ReadAsync(cancellationToken);
        }

        public override object GetValue(
            int ordinal
        )
        {
            Reads++;

            return Inner.GetValue(ordinal);
        }

        public override long GetInt64(
            int ordinal
        )
        {
            Reads++;

            return Inner.GetInt64(ordinal);
        }

        public override string GetString(
            int ordinal
        )
        {
            Reads++;

            return Inner.GetString(ordinal);
        }
    }
}
