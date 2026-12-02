namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Retains complete scalar values and their actual current-source decoder.</summary>
    internal sealed class ProtectedRow : IDisposable
    {
        private readonly GraphExecutionScope _execution;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly Dictionary<IProperty, object?>? _nativeValues;

        private readonly bool _ownsRoot;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _values;
        private bool _disposed;

        // WHY: Mapped values carry the CLR types of their EF Core properties, which differ within one map; EF Core and
        // ADO.NET exchange them as object.
        internal ProtectedRow(
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] values,
            GraphExecutionScope execution,
            Dictionary<IProperty, object?>? nativeValues,
            bool ownsRoot = true
        )
        {
            Source = source;
            Root = root;
            _values = values;
            _execution = execution;
            _nativeValues = nativeValues;
            _ownsRoot = ownsRoot;
        }

        /// <summary>Gets the actual source, including its alias and complete physical key mapping.</summary>
        internal GraphSourceDescriptor Source { get; }

        /// <summary>Gets the current-row decoder borrowed by compact/original store consumers.</summary>
        internal MySqlGraphWriterSourceQuery.BoundRoot Root { get; }

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        /// <summary>Gets this owner's scalar snapshot; no Host entity was materialized.</summary>
        internal object?[] Values
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                return _values;
            }
        }

        /// <summary>Releases its actual cursor and scalar-row reservation once.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;

            // WHY: A qualified generated batch owns its shared root separately; disposing one
            // borrowed scalar row must not invalidate the remaining rows from that same native read.
            var failure = _ownsRoot
                ? GraphReadCleanup.Capture(Root, null)
                : null;

            Array.Clear(_values);
            if (_nativeValues is not null)
            {
                foreach (var value in _nativeValues.Values)
                {
                    if (value is byte[] bytes)
                    {
                        Array.Clear(bytes);
                    }
                }

                _nativeValues.Clear();
            }

            try
            {
                _execution.Release(
                    _nativeValues is null
                        ? 1
                        : 2);
            }
            catch (Exception cleanup)
            {
                failure = GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Reads a mapped property from the retained complete current row.</summary>
        internal object? Value(
            IProperty property
        ) => Root.Value(Values, property);

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Reads only a genuine native scalar captured before this source page was released.</summary>
        internal object? NativeValue(
            IProperty property
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            return _nativeValues is not null && _nativeValues.TryGetValue(property, out var value)
                ? value
                : throw Invariant("The actual protected row did not capture this required native proof scalar.");
        }
    }
}
