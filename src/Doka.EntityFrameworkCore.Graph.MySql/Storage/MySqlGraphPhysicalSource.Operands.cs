namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Retains actual native seek operands and point groups without borrowing disposed page values.</summary>
internal static partial class MySqlGraphPhysicalSource
{
    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Retains an authentic native seek tuple independently of decoded row values.</summary>
    internal sealed class ProviderPosition : IReadOnlyList<object?>
    {
        private readonly RelationalTypeMapping[] _mappings;
        private readonly Cursor _owner;

        private readonly IReadOnlyList<IProperty> _properties;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _values;
        private bool _cleared;

        private ProviderPosition(
            Cursor owner
        )
        {
            _owner = owner;
            _properties = owner.Range.Table.Metadata.FindPrimaryKey()!.Properties;
            _values = new object?[_properties.Count];
            _mappings = new RelationalTypeMapping[_properties.Count];
        }

        public int Count => _values.Length;

        public object? this[
            int index
        ] => _values[index];

        public IEnumerator<object?> GetEnumerator() => ((IEnumerable<object?>)_values).GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        internal static ProviderPosition Capture(
            Cursor owner,
            Page page,
            int row
        )
        {
            owner.RequirePosition(page);
            var position = new ProviderPosition(owner);

            try
            {
                position.Replace(owner, page, row);

                return position;
            }
            catch
            {
                position.Clear();

                throw;
            }
        }

        internal void Replace(
            Cursor owner,
            Page page,
            int row
        )
        {
            owner.RequirePosition(page);

            if (_cleared || !ReferenceEquals(owner, _owner))
            {
                throw Invariant("A native provider position cannot be replaced by another actual cursor.");
            }

            for (var index = 0; index < _values.Length; index++)
            {
                var value = page.ProviderValue(row, _properties[index]);
                _mappings[index] = value.Mapping;
                _values[index] = GraphHostProofValueSnapshots.Snapshot(
                    value.Mapping.ProviderValueComparer,
                    value.Value);
            }
        }

        internal void Require(
            IReadOnlyList<IProperty> properties
        )
        {
            ObjectDisposedException.ThrowIf(_cleared, this);
            _owner.Range.RequireCurrent(_owner.Frame);

            if (!_properties.SequenceEqual(properties))
            {
                throw Invariant("The native provider position omitted or replaced an actual primary-key coordinate.");
            }
        }

        internal MySqlGraphParameter Parameter(
            int index,
            string name
        )
        {
            Require(_properties);
            var mapping = _mappings[index];

            return MySqlGraphParameter.ForComparison(
                name,
                mapping,
                GraphHostProofValueSnapshots.Snapshot(mapping.ProviderValueComparer, _values[index]),
                false,
                native: true);
        }

        internal void Clear()
        {
            if (_cleared)
            {
                return;
            }

            _cleared = true;
            Array.Clear(_values);
            Array.Clear(_mappings);
        }
    }
}
