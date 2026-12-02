namespace Doka.EntityFrameworkCore.Graph;

internal static partial class GraphRelationalAdjacencyState
{
    /// <summary>Keeps alias codec rebinding and source selection in the relational physical backend.</summary>
    private readonly struct RelationalRowValues : IGraphAdjacencyEndpointValues
    {
        private readonly GraphRelationalMutationStore? _store;
        private readonly GraphSourceDescriptor? _table;
        private readonly GraphRelationalMutationRow? _row;

        public RelationalRowValues(
            GraphRelationalMutationStore? store,
            GraphSourceDescriptor? table,
            GraphRelationalMutationRow? row
        )
        {
            _store = store;
            _table = table;
            _row = row;
        }

        /// <inheritdoc />
        public IProperty Property(
            string name
        ) => GraphRelationalAdjacencyState.Property(_table!, name);

        /// <inheritdoc />
        public IProperty? FindProperty(
            string name
        ) => _table!.Metadata.FindProperty(name);

        /// <inheritdoc />
        public IProperty? WitnessColumn(
            IProperty selected
        ) => _table!.Metadata.FindProperty(selected.Name);

        /// <inheritdoc />
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier address
        ) => GraphRelationalAdjacencyIdentity.Value(_row!, property, address);

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        /// <inheritdoc />
        public object?[] CanonicalValues()
        {
            var key = _row!.Source.Key!;
            var value = _row.TryGetKey(key, out var captured)
                ? captured!
                : throw Invalid("A derived row needs its native canonical coordinates captured first.");

            return GraphRelationalProjection.Split(key, value);
        }

        /// <inheritdoc />
        public GraphAdjacencyEndpointWitnessDescriptor Endpoint(
            GraphAdjacencyEndpointSide side
        )
        {
            var definition = _store!.Binding.Descriptor;
            var source = _row!.Source;

            return definition.Adjacency!.Endpoints.FirstOrDefault(item =>
                    item.NodeSourcePath == source.Path && item.Side == side)
                ?? definition.Adjacency.Endpoints.Single(item => item.Side == side
                    && GraphRelationalAdjacencyIdentity.SameCanonicalShape(
                        source,
                        definition.Sources.Single(candidate => candidate.Path == item.NodeSourcePath)));
        }
    }
}
