namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphAdjacencyStore
{
    private static void Validate(
        MySqlGraphWriteProtection protection,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root
    )
    {
        protection.Validate();

        if (protection.Descriptor.Adjacency is null
            || source.Kind is not GraphSourceKind.Edge
            || protection.Descriptor.Sources.All(candidate => !ReferenceEquals(candidate, source)))
        {
            throw Invalid("Derived maintenance requires an actual configured original source from this graph.");
        }

        root.ValidateOwner(protection.Frame, source, protection.GraphKey, protection);
    }

    private static bool Has(
        GraphAdjacencyDescriptor adjacency,
        GraphAdjacencyTableRole role
    ) => adjacency.Tables.Any(table => table.Role == role);

    private static Dictionary<IProperty, object?> Scope(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation
    )
    {
        var values = protection.ScopeValues(table);
        values.Add(table.Property("Generation"), generation);

        return values;
    }

    private static void Logical(
        Dictionary<IProperty, object?> values,
        MySqlGraphMutationTable table,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row
    )
    {
        var key = source.Key ?? throw Invariant("A named original lost its complete canonical identity.");
        var reader = new NativeRowValues(null, table, source, root, row);
        GraphAdjacencyRowEncoding.AddCanonicalExact(
            values,
            "L",
            key.Components.Count,
            reader.CanonicalValues(),
            reader);
    }

    /// <summary>Binds one exact original witness or scoped compact reference using the selected model role.</summary>
    private static Dictionary<IProperty, object?> OriginalValues(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        ulong? reference
    )
    {
        var values = OriginalHeaderValues(
            protection,
            table,
            generation,
            source,
            root,
            row,
            reference);

        if (reference is not null)
        {
            return values;
        }

        var decoder = protection.Descriptor.Adjacency!.Originals.Single(original =>
            original.SourcePaths.Contains(source.Path));

        GraphAdjacencyRowEncoding.AddOriginalWitness(
            values,
            decoder,
            new NativeRowValues(protection, table, source, root, row));

        return values;
    }

    private static Dictionary<IProperty, object?> OriginalHeaderValues(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        ulong generation,
        GraphSourceDescriptor source,
        MySqlGraphWriterSourceQuery.BoundRoot root,
        object?[] row,
        ulong? reference
    )
    {
        var values = Scope(protection, table, generation);

        var decoder = reference is null
            ? protection.Descriptor.Adjacency!.Originals.Single(original =>
                original.SourcePaths.Contains(source.Path))
            : null;

        var reader = new NativeRowValues(protection, table, source, root, row);
        GraphAdjacencyRowEncoding.AddOriginalHeader(
            values,
            protection.Descriptor.IsMultigraph,
            reference,
            reference is not null
                ? table.Property("Original")
                : null,
            decoder,
            reader);

        return values;
    }

    private static ValueTask<ulong> NodeAsync(
        MySqlGraphWriteProtection protection,
        ulong generation,
        MySqlGraphWriteProtection.ProtectedRow node,
        CancellationToken cancellationToken
    ) => MySqlGraphCompactReferences.ResolveNodeAsync(
        protection,
        generation,
        node.Source,
        node.Root,
        node.Values,
        cancellationToken);

    /// <summary>Copies the selected physical witness and canonical coordinates without reinterpreting a key.</summary>
    internal static void AddEndpointValues(
        Dictionary<IProperty, object?> values,
        MySqlGraphWriteProtection protection,
        MySqlGraphWriteProtection.ProtectedRow node,
        GraphAdjacencyEndpointSide side
    )
    {
        var decoder = MySqlGraphCompactReferences.EndpointDescriptor(protection, node.Source, side);
        GraphAdjacencyRowEncoding.AddEndpoint(
            values,
            decoder,
            new NativeRowValues(protection, null, node.Source, node.Root, node.Values));
    }

    /// <summary>Retains native protected-row access and decoder selection outside shared composition.</summary>
    private readonly struct NativeRowValues
        : IGraphAdjacencyEndpointValues
    {
        private readonly MySqlGraphWriteProtection? _protection;
        private readonly MySqlGraphMutationTable? _table;
        private readonly GraphSourceDescriptor _source;
        private readonly MySqlGraphWriterSourceQuery.BoundRoot _root;
        private readonly object?[] _row;

        // WHY: Column values and key components of one row carry different CLR types; EF Core and ADO.NET exchange them
        // as object.
        public NativeRowValues(
            MySqlGraphWriteProtection? protection,
            MySqlGraphMutationTable? table,
            GraphSourceDescriptor source,
            MySqlGraphWriterSourceQuery.BoundRoot root,
            object?[] row
        )
        {
            _protection = protection;
            _table = table;
            _source = source;
            _root = root;
            _row = row;
        }

        /// <inheritdoc />
        public IProperty Property(
            string name
        ) => _table!.Property(name);

        /// <inheritdoc />
        public IProperty? FindProperty(
            string name
        ) => _table!.Metadata.FindProperty(name);

        /// <inheritdoc />
        public IProperty WitnessColumn(
            IProperty selected
        ) => selected;

        /// <inheritdoc />
        public object? PrincipalValue(
            IProperty property,
            StoreObjectIdentifier address
        ) => _root.Value(_row, property);

        /// <inheritdoc />
        public object?[] CanonicalValues() => _root.Components(
            _source.Key
            ?? throw Invariant("A named original lost its complete canonical identity."),
            _row);

        /// <inheritdoc />
        public GraphAdjacencyEndpointWitnessDescriptor Endpoint(
            GraphAdjacencyEndpointSide side
        ) => MySqlGraphCompactReferences.EndpointDescriptor(_protection!, _source, side);
    }
}
