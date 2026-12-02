namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphWriterSourceQuery
{
    internal sealed partial class BoundRoot
    {
        private (Dictionary<IProperty, object?> Values,
            IReadOnlyList<MySqlGraphNativeProtectionRead.Comparison> Comparisons) NativePoint()
        {
            var values = _scopePrefix is { } scoped
                ? new Dictionary<IProperty, object?>(scoped.BindValues(_frame, _table))
                : new Dictionary<IProperty, object?>();

            List<MySqlGraphNativeProtectionRead.Comparison> comparisons = [];

            if (_scopePrefix is null
                && _source.GraphKey is { } graph)
            {
                var parts = _graphKey.Split(graph);

                // WHY: Bind physical graph components in canonical component order before creating the native point
                // range.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < graph.Components.Count; index++)
                {
                    var component = graph.Components[index];

                    if (component.Property is { } property)
                    {
                        Add(property.Metadata, parts[component.Index]);
                    }
                }
            }

            for (var index = 0; index < _address.Length; index++)
            {
                Add(_address[index], _values[index]);
            }

            return (values, comparisons);

            void Add(
                IProperty property,
                object? value
            )
            {
                if (!values.TryAdd(property, value))
                {
                    // WHY: The actual column, including its collation, compares repeated graph
                    // and address roles. The first real point remains scoped; logical SQL keeps both ANDs.
                    comparisons.Add(new MySqlGraphNativeProtectionRead.Comparison(property, property, value));
                }
            }
        }

        /// <summary>Borrows the genuine native owner without transferring its current model page.</summary>
        internal MySqlGraphOrdinarySourceRead.Page BorrowNativePage(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphRows<object?[]> rows
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(rows, _pageRows))
            {
                throw Invariant("The model view does not belong to this actual native source page.");
            }

            var native = _nativePage ?? throw Invariant("The actual native source page is absent.");
            native.RequireCurrent(_frame, _source);

            return native;
        }

        /// <summary>Transfers only the genuine native owner behind this exact returned joint model view.</summary>
        internal MySqlGraphOrdinarySourceRead.Page TakeNativePage(

            // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
            // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Global
            MySqlGraphRows<object?[]> rows
        )
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            if (!ReferenceEquals(rows, _pageRows))
            {
                throw Invariant("The model view does not belong to this actual native source page.");
            }

            var native = _nativePage ?? throw Invariant("The actual native source page is absent.");
            native.RequireCurrent(_frame, _source);
            _nativePage = null;
            _pageRows = null;

            return native;
        }

        /// <summary>Releases the untransferred joint owner, preserving an earlier failure.</summary>
        internal Exception? ReleaseReadPage(
            Exception? failure = null
        )
        {
            var native = _nativePage;
            _nativePage = null;
            _pageRows = null;

            return CaptureCleanup(native, failure);
        }

        private Exception? CaptureCleanup(
            IDisposable? owner,
            Exception? failure
        )
        {
            var cleanup = GraphReadCleanup.Capture(owner, null);

            return cleanup is null
                ? failure
                : MySqlGraphMutationCleanup.Append(_frame.Boundary, failure, cleanup);
        }

        private void ReleasePosition()
        {
            _after?.Dispose();
            _after = null;

            if (_positionReserved)
            {
                _positionReserved = false;
                _frame.Execution.Release(1);
            }
        }

        /// <summary>Owns detached native coordinates under the root's one retained cursor reservation.</summary>
        private sealed class NativePosition : IReadOnlyList<object?>, IDisposable
        {
            private readonly MySqlGraphMutationScope _frame;
            private readonly MySqlGraphPhysicalSource.ProviderOperand?[] _operands;
            private readonly IProperty[] _properties;
            private readonly GraphSourceDescriptor _source;
            private bool _disposed;

            private NativePosition(
                MySqlGraphMutationScope frame,
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator
            )
            {
                _frame = frame;
                _source = source;

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                _properties = locator.ToArray();
                _operands = new MySqlGraphPhysicalSource.ProviderOperand[locator.Count];
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                Array.Clear(_operands);
            }

            public int Count => _properties.Length;

            public object this[
                int index
            ] => _operands[index]
                ?? throw Invariant("The native source cursor has no completed observed coordinate.");

            public IEnumerator<object?> GetEnumerator()
            {
                for (var index = 0; index < Count; index++)
                {
                    yield return this[index];
                }
            }

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

            internal static NativePosition Capture(
                MySqlGraphMutationScope frame,
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator,
                MySqlGraphOrdinarySourceRead.Page page
            )
            {
                page.RequireCurrent(frame, source);

                return new NativePosition(frame, source, locator);
            }

            internal void MoveAfter(
                MySqlGraphOrdinarySourceRead.Page page
            )
            {
                RequireCurrent(_frame, _source, _properties);
                page.RequireCurrent(_frame, _source);

                if (page.Count == 0)
                {
                    throw Invariant("A native source cursor requires an actual final page row.");
                }

                for (var index = 0; index < _properties.Length; index++)
                {
                    _operands[index] = page
                        .ProviderOperand(page.Count - 1, _properties[index])
                        .Snapshot(_frame);
                }
            }

            internal void RequireCurrent(
                MySqlGraphMutationScope frame,

                // WHY: The caller presents its owner; the check rejects one that is not this instance's own.
                // ReSharper disable once ParameterOnlyUsedForPreconditionCheck.Local
                GraphSourceDescriptor source,
                IReadOnlyList<IProperty> locator
            )
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (!ReferenceEquals(frame, _frame)
                    || !ReferenceEquals(source, _source)
                    || locator.Count != _properties.Length)
                {
                    throw Invariant("The native source cursor belongs to another actual frame or source.");
                }

                frame.Validate(frame.Execution.CancellationToken);

                for (var index = 0; index < locator.Count; index++)
                {
                    if (!ReferenceEquals(locator[index], _properties[index]))
                    {
                        throw Invariant("The native source cursor lost its complete actual locator.");
                    }

                    _operands[index]
                        ?.RequireCurrent(frame);
                }
            }
        }
    }
}
