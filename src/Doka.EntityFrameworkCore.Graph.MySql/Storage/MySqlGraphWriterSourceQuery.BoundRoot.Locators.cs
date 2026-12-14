namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphWriterSourceQuery
{
    internal sealed partial class BoundRoot
    {
        private async Task EnsureLocatorAsync(
            CancellationToken cancellationToken
        )
        {
            if (_owner is not null)
            {
                await _owner
                    .EnsureSourceLocatorAsync(_source, cancellationToken)
                    .ConfigureAwait(false);

                await _owner
                    .EnsureSourceReadBasisAsync(_source, cancellationToken)
                    .ConfigureAwait(false);

                _sourceLocator = _owner.RequireSourceLocator(_source);
                _scopePrefix ??= _owner.TryRequireSourceScope(_source);
            }

            if (_pointPrefix is null
                && ((_scopePrefix is null
                        && (_address.Length != 0 || _source.GraphKey?.Properties.Count > 0))
                    || (_sourceLocator is null && !_frame.Boundary.HasQualifiedRollbackMarker)))
            {
                var (values, comparisons) = NativePoint();
                var acquired = await MySqlGraphWriteProtection
                    .AcquireCurrentLocatorAsync(
                        _frame,
                        _table,
                        values,
                        _locking,
                        comparisons,
                        cancellationToken)
                    .ConfigureAwait(false);

                _sourceLocator = acquired.Locator;
                _pointPrefix = acquired.Prefix;
            }
            else if (_sourceLocator is null)
            {
                if (_pointPrefix is not null)
                {
                    throw Invariant("The native source address lost its matching locator acquisition.");
                }

                _sourceLocator = await MySqlGraphWriteProtection
                    .AcquireMetadataLocatorAsync(
                        _frame,
                        _table,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            _scopePrefix?.RequireCurrent(_frame, _table);
            _pointPrefix?.RequireCurrent(_frame, _table);

            if (_scopePrefix is not null
                && _pointPrefix is null
                && _address.Length != 0
                && !_scopeAddressPrepared)
            {
                PrepareScopedAddress();
            }

            var locator = _sourceLocator
                ?? throw Invariant("The current source has no actual complete-primary certificate.");

            locator.RequireCurrent(_frame, _table);

            if (_owner is null
                && _sourceColumns is null)
            {
                var binding = _owner?.Binding ?? _sourceRead?.Binding ?? _frame.Binding;
                _sourceColumns = await MySqlGraphPhysicalReadBasis
                    .ReadSourceColumnsAsync(
                        _frame,
                        binding,
                        _source,
                        locator,
                        cancellationToken)
                    .ConfigureAwait(false);
            }

            RequireSourceBasis();
        }

        /// <summary>Normalizes the held scoped address once through the actual native parameter mapping.</summary>
        private void PrepareScopedAddress()
        {
            // WHY: The completed owner scope protects the entire range. Its narrower current
            // predicate still needs every address role. Reuse the owned operand array so preparation
            // retains neither a second tuple nor per-coordinate containers.
            using var binding = _frame.Lease.Connection.DbConnection.CreateCommand();

            for (var index = 0; index < _address.Length; index++)
            {
                var property = _address[index];
                object? input = null;

                if (_values[index] is { } value)
                {
                    var parameter = MySqlGraphParameter.ForComparison(
                        "address" + index.ToString(CultureInfo.InvariantCulture),
                        property.GetRelationalTypeMapping(),
                        value,
                        property.IsNullable);

                    var native = MySqlGraphCommand.BindNativeParameter(binding, parameter) as MySqlParameter
                        ?? throw Invariant("A scoped address requires its actual prepared native input.");

                    input = MySqlGraphNativeParameter
                        .CaptureNative(native)
                        .RetainInputValue();
                }

                _values[index] = input;
            }

            _scopeAddressPrepared = true;
        }
    }
}
