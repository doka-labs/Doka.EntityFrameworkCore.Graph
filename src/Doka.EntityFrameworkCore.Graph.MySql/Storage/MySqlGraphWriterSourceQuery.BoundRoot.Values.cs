namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphWriterSourceQuery
{
    internal sealed partial class BoundRoot
    {
        /// <summary>Borrows the one post-MDL witness acquired for this root's exact finite source columns.</summary>
        private MySqlGraphNativeColumnFacts.ProtectedColumns? SourceColumns
        {
            get
            {
                ObjectDisposedException.ThrowIf(_disposed, this);

                if (_owner is { } owner)
                {
                    return owner.RequireSourceColumns(_source);
                }

                var binding = _sourceRead?.Binding ?? _frame.Binding;
                var selected = MySqlGraphPhysicalReadBasis.RequiredColumns(binding, _source);

                if (selected.Count == 0)
                {
                    return null;
                }

                var locator = _sourceLocator
                    ?? throw Invariant("Prepare this source's complete locator before borrowing its native columns.");

                locator.RequireCurrent(_frame, _source.Metadata);
                var columns = _sourceColumns
                    ?? throw Invariant("Prepare this source's native columns before composing its query.");

                columns.RequireCurrent(_frame);

                foreach (var property in selected)
                {
                    _ = columns.RequireSource(_frame, _definition, _source, property);
                }

                return columns;
            }
        }

        /// <summary>Checks the exact source authority without granting current read or lock permission.</summary>
        private static void RequireSourceShape(
            MySqlGraphMutationScope frame,
            GraphSourceDescriptor source,
            MySqlGraphWriteProtection? owner,
            MySqlGraphNativeProofGuard.SourceRead? sourceRead,
            MySqlGraphWriteProtection.CanonicalPrincipalRead? canonical
        )
        {
            if (canonical is not null)
            {
                canonical.ValidateCurrent(frame, source);
                _ = InspectCanonicalShape(canonical.Binding, source);
            }
            else if (owner?.Initialization is { } initialization)
            {
                initialization.RequireCurrent(frame, owner.Binding);
                _ = InspectShape(owner.Binding, source);
            }
            else if (sourceRead is null)
            {
                ValidateShape(source);
            }
            else
            {
                _ = InspectShape(sourceRead.Binding, source);
                sourceRead.ValidateCurrent(frame, source);
            }
        }

        /// <summary>Chooses client scalars while preserving the complete physical locator for native seeking.</summary>
        private static IProperty[] SelectProperties(
            IReadOnlyList<IProperty>? selected,
            IProperty[] physicalProperties,
            IReadOnlyList<IProperty> locator
        )
        {
            if (selected is null)
            {
                return physicalProperties;
            }

            if (selected.Any(property => !physicalProperties.Contains(property)))
            {
                throw Unsupported("A narrow writer projection requires actual mapped properties of its source.");
            }

            // WHY: EF retains its complete physical filter root; only the outer client projection is narrow.
            return selected
                .Concat(locator)
                .Distinct()

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray();
        }

        /// <summary>Freezes typed address operands before any asynchronous read or native lock acquisition.</summary>
        private void CaptureAddressValues(
            IReadOnlyList<IProperty> address,
            IReadOnlyList<object?> values
        )
        {
            for (var index = 0; index < address.Count; index++)
            {
                if (!_physicalProperties.Contains(address[index]))
                {
                    throw Unsupported("A writer address is not a scalar property of its actual physical source.");
                }

                if (values[index] is null
                    && !address[index].IsNullable)
                {
                    throw new GraphQueryException(
                        GraphQueryFailureReason.InvalidRequest,
                        "A required writer address coordinate cannot be null.");
                }

                _values[index] = address[index]
                    .GetKeyValueComparer()
                    .Snapshot(values[index]);
            }
        }

        /// <summary>Reads one mapped value without materializing or retaining the corresponding host entity.</summary>
        internal object? Value(
            object?[] row,
            IProperty property
        )
        {
            var index = Array.IndexOf(_properties, property);

            if (index < 0
                || (row.Length != _properties.Length
                    && (row.Length != _properties.Length + 1 || row[^1] is not int)))
            {
                throw new ArgumentException("The scalar row or property does not belong to this writer root.");
            }

            return row[index];
        }

        /// <summary>Reconstructs direct coordinates using the existing component facts, including literals.</summary>
        internal object?[] Components(
            GraphKeyDescriptor key,
            object?[] row
        )
        {
            if (key.BindingKind is not GraphEndpointBindingKind.Direct)
            {
                throw Unsupported("Joined canonical endpoints require their separately protected principal row.");
            }

            var values = new object?[key.Components.Count];

            for (var index = 0; index < values.Length; index++)
            {
                var component = key.Components[index];
                values[index] = component.Property is { } property
                    ? Value(row, property.Metadata)
                    : component.Literal!.Value;
            }

            return values;
        }
    }
}
