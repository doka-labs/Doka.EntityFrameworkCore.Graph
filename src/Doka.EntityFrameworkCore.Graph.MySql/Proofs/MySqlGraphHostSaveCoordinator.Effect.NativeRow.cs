namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphHostSaveCoordinator
{
    private sealed partial class Effect
    {
        /// <summary>
        /// Publishes detached scalars only after genuine native reading, cleanup and table completion.
        /// </summary>
        private sealed class NativeRow
            : IDisposable
        {
            private readonly bool[]? _matches;
            private readonly MySqlGraphNativeProtectionRead _producer;
            private readonly long _reserved;
            private readonly MySqlGraphMutationScope _scope;
            private readonly MySqlGraphMutationTable _table;
            private readonly Group[] _types;
            private readonly object?[]? _values;

            private bool _disposed;

            // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange
            // them as object.
            public NativeRow(
                MySqlGraphMutationScope scope,
                MySqlGraphMutationTable table,
                MySqlGraphNativeProtectionRead producer,
                object?[]? values,
                bool[]? matches,
                Group[] types,
                long reserved
            )
            {
                _scope = scope;
                _table = table;
                _producer = producer;
                _values = values;
                _matches = matches;
                _types = types;
                _reserved = reserved;
            }

            internal bool Exists => _values is not null;

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;

                if (_values is not null)
                {
                    Array.Clear(_values);
                }

                if (_matches is not null)
                {
                    Array.Clear(_matches);
                }

                Array.Clear(_types);
                GraphReadCleanup.Throw(
                    MySqlGraphMutationCleanup.Release(
                        _scope.Boundary,
                        _scope.Execution,
                        _reserved,
                        null));
            }

            internal void RequireCurrent()
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                _producer.RequireCompletedTable(_scope, _table);
            }

            internal object? Value(
                int index,
                IProperty property
            )
            {
                RequireCurrent();

                return MySqlGraphProjection.Snapshot(
                    property,
                    (_values
                        ?? throw Invariant("An absent native row has no retained scalar values."))[index]);
            }

            internal bool Applies(
                int binding
            )
            {
                RequireCurrent();
                var group = _types[binding];

                if (!Exists)
                {
                    return false;
                }

                if (group.Unconditional)
                {
                    return true;
                }

                for (var index = group.Start; index < group.Start + group.Count; index++)
                {
                    if (_matches![index])
                    {
                        return true;
                    }
                }

                return false;
            }

            internal bool All(
                Group group
            )
            {
                RequireCurrent();

                if (!Exists)
                {
                    return false;
                }

                for (var index = group.Start; index < group.Start + group.Count; index++)
                {
                    if (!_matches![index])
                    {
                        return false;
                    }
                }

                return true;
            }
        }
    }
}
