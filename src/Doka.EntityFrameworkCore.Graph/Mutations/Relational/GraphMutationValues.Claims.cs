namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphMutationValues
{
    /// <summary>Owns detached supplied scalar values and the corresponding execution reservations.</summary>
    internal sealed class Claims : IDisposable
    {
        private readonly GraphExecutionScope _execution;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly Dictionary<IProperty, object?> _values;
        private bool _disposed;

        internal Claims(
            GraphExecutionScope execution
        )
        {
            execution.Retain(1);
            _execution = execution;
            _values = [];
        }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        /// <summary>Gets explicitly supplied values; omission adds no destination or implicit default.</summary>
        internal IReadOnlyDictionary<IProperty, object?> Values => _values;

        /// <summary>Releases only client snapshots and reservations, never Host rows or native locks.</summary>
        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _execution.Release(_values.Count + 1L);
            _values.Clear();
        }

        /// <summary>Rejects use after its captured snapshots and reservations have been returned.</summary>
        internal void RequireCurrent() => ObjectDisposedException.ThrowIf(_disposed, this);

        // WHY: A mapped column value carries the CLR type of its EF Core property; EF Core and ADO.NET exchange it as
        // object.
        internal void Add(
            IProperty property,
            object? value
        )
        {
            if (value is null
                && !property.IsNullable)
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.InvalidRequest,
                    "A required mapped data destination cannot receive an explicit null.");
            }

            _execution.Retain(1);

            try
            {
                _values.Add(property, GraphRelationalProjection.Snapshot(property, value));
            }
            catch
            {
                _execution.Release(1);

                throw;
            }
        }
    }
}
