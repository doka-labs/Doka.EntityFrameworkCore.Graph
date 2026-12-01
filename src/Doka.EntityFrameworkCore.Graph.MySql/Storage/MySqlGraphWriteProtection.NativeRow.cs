namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    private sealed class NativeRow
        : IDisposable
    {
        private readonly GraphExecutionScope _execution;

        private readonly MySqlGraphMutationTable _table;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _values;

        private bool _disposed;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public NativeRow(
            MySqlGraphMutationTable table,
            object?[] values,
            GraphExecutionScope execution
        )
        {
            _table = table;
            _values = values;
            _execution = execution;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            Array.Clear(_values);
            _execution.Release(1);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal object? Value(
            string name
        ) => _values[Array.IndexOf(_table.Properties, _table.Property(name))];

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal Dictionary<IProperty, object?> Snapshot()
        {
            var result = new Dictionary<IProperty, object?>(_table.Properties.Length);

            for (var index = 0; index < _table.Properties.Length; index++)
            {
                var property = _table.Properties[index];
                result.Add(
                    property,
                    property
                        .GetKeyValueComparer()
                        .Snapshot(_values[index]));
            }

            return result;
        }
    }
}
