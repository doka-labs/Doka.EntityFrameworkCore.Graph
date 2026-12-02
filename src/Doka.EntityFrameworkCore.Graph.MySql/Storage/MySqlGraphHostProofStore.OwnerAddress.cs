namespace Doka.EntityFrameworkCore.Graph.MySql;

internal static partial class MySqlGraphHostProofStore
{
    /// <summary>Retains actual scalar owner identity without a binding, DbContext or tracked entry.</summary>
    internal sealed class OwnerAddress
    {
        private readonly IProperty[] _properties;

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        private readonly object?[] _values;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        internal OwnerAddress(
            IEntityType metadata,
            StoreObjectIdentifier store,
            string database,
            IReadOnlyList<IProperty> properties,
            IReadOnlyList<object?> values
        )
        {
            if (properties.Count == 0
                || properties.Count != values.Count)
            {
                throw new ArgumentException("A retained owner requires its complete nonempty physical tuple.");
            }

            Metadata = metadata;
            Store = store;
            Database = database;

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            _properties = properties.ToArray();
            _values = new object?[values.Count];
            Properties = Array.AsReadOnly(_properties);

            for (var index = 0; index < _values.Length; index++)
            {
                _values[index] = Snapshot(_properties[index], values[index]);
            }
        }

        internal IEntityType Metadata { get; }
        internal string Database { get; }
        internal StoreObjectIdentifier Store { get; }

        internal IReadOnlyList<IProperty> Properties { get; }

        // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and
        // ADO.NET exchange them as object.
        internal IReadOnlyList<object?> Values => Array.AsReadOnly(CopyValues());

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        private object?[] CopyValues()
        {
            var copy = new object?[_values.Length];

            for (var index = 0; index < copy.Length; index++)
            {
                copy[index] = Snapshot(_properties[index], _values[index]);
            }

            return copy;
        }
    }
}
