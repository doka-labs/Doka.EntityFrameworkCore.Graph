namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

public sealed partial class GraphHostOwnerAbsenceTests
{
    /// <summary>Cannot supply native truth; forwarding retains only the actual independent cleanup owner.</summary>
    private sealed class HiddenOwnerReader : ForwardingDbDataReader
    {
        private readonly string _mode;

        public HiddenOwnerReader(
            DbDataReader inner,
            string mode
        )
            : base(inner)
        {
            _mode = mode;
        }

        internal int ManagedReadCalls { get; private set; }
        internal int ManagedValueCalls { get; private set; }
        internal int ManagedComparisonCalls { get; private set; }

        /// <inheritdoc />
        public override bool Read()
        {
            ManagedReadCalls++;

            return _mode is "existence"
                ? ManagedReadCalls == 1
                : _mode is not "hide" && Inner.Read();
        }

        /// <inheritdoc />
        public override Task<bool> ReadAsync(
            CancellationToken cancellationToken
        )
        {
            ManagedReadCalls++;

            return _mode switch
            {
                "existence" => Task.FromResult(ManagedReadCalls == 1),
                "hide" => Task.FromResult(false),
                _ => Inner.ReadAsync(cancellationToken),
            };
        }

        /// <inheritdoc />
        public override long GetInt64(
            int ordinal
        )
        {
            ManagedValueCalls++;

            return ordinal == 1 && _mode is "value"
                ? 999L
                : Inner.GetInt64(ordinal);
        }

        /// <inheritdoc />
        public override object GetValue(
            int ordinal
        )
        {
            ManagedValueCalls++;

            return ordinal == 1 && _mode is "value"
                ? 999L
                : Inner.GetValue(ordinal);
        }

        /// <inheritdoc />
        public override bool GetBoolean(
            int ordinal
        )
        {
            ManagedComparisonCalls++;

            return _mode is "comparison" || Inner.GetBoolean(ordinal);
        }
    }
}
