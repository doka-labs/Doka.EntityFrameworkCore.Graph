namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyRead
{
    private async Task QualifyAsync(
        CancellationToken cancellationToken
    )
    {
        await _session
            .RuntimeFacts
            .EnsureTransactionalAsync(_session, _tables.Values, cancellationToken)
            .ConfigureAwait(false);

        var expected = GraphRelationalAdjacencyShape.For(
            _session.Descriptor.StorageShape
            ?? throw Invalid("The configured adjacency has no complete storage shape."));

        var headerType = Table(GraphAdjacencyTableRole.Scope);
        var header = Expression.Parameter(headerType.ClrType, "adjacencyHeader");
        var generationType = Table(GraphAdjacencyTableRole.Generation);
        var row = Expression.Parameter(generationType.ClrType, "adjacencyGeneration");
        var document = Property(generationType, row, "ShapeDocument");

        // WHY: Bound materialized shape bytes by the expected immutable document length before
        // reading them. A matching digest alone does not establish the complete decoder contract.
        var bounded = MySqlGraphSourceQuery.Where(
            Root(generationType, includeGeneration: false),
            Expression.Lambda(
                Expression.Equal(Expression.ArrayLength(document), Expression.Constant(expected.Document.Length)),
                row));

        var projection = Expression.New(
            typeof(ActiveGeneration)
                .GetConstructors()
                .Single(),
            Property(headerType, header, "ActiveGeneration"),
            Property(headerType, header, "ActiveProof"),
            Property(headerType, header, "ActiveShape"),
            Property(generationType, row, "ShapeFormat"),
            Property(generationType, row, "ShapeDigest"),
            document,
            Property(generationType, row, "CoverageValidated"));

        var headerRoot = Root(headerType, includeGeneration: false);

        // WHY: One native join binds activation and the selected generation in the same read
        // view without a second round trip or a second retained-row collection. Each root
        // already carries the complete mapped scope; only the active generation remains to join.
        var joined = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Join),
            [headerType.ClrType, generationType.ClrType, typeof(ulong?), typeof(ActiveGeneration)],
            headerRoot.Expression,
            bounded.Expression,
            Expression.Quote(Expression.Lambda(Property(headerType, header, "ActiveGeneration"), header)),
            Expression.Quote(
                Expression.Lambda(
                    Expression.Convert(
                        Property(generationType, row, "Generation"),
                        typeof(ulong?)),
                    row)),
            Expression.Quote(Expression.Lambda(projection, header, row)));

        using var rows = await MySqlGraphRows<ActiveGeneration>
            .ReadAsync(
                headerRoot.Provider.CreateQuery<ActiveGeneration>(joined),
                _session.Execution,
                2,
                cancellationToken)
            .ConfigureAwait(false);

        if (rows is null
            || rows.Count != 1
            || rows[0].Generation is not { } generation
            || generation == 0
            || rows[0].Proof != 1
            || rows[0].Shape is not { } digest
            || !digest
                .AsSpan()
                .SequenceEqual(expected.Digest)
            || rows[0].Coverage != 1
            || rows[0].Format != expected.Format
            || !rows[0]
                .Digest
                .AsSpan()
                .SequenceEqual(expected.Digest)
            || !rows[0]
                .Document
                .AsSpan()
                .SequenceEqual(expected.Document))
        {
            throw Invalid("The adjacency has no compatible active generation with complete validated coverage.");
        }

        _generation = generation;
        _session.Validate(cancellationToken);
        await QualifyOriginalArcIndexAsync(cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>Observes the complete actual named-arc PK before selecting its logical-original lookup.</summary>
    private async Task QualifyOriginalArcIndexAsync(
        CancellationToken cancellationToken
    )
    {
        if (!_session.Descriptor.IsMultigraph)
        {
            return;
        }

        var metadata = Table(GraphAdjacencyTableRole.MultiArc);
        var primary = metadata.FindPrimaryKey();
        var table = StoreObjectIdentifier.Create(metadata, StoreObjectType.Table);
        var logical = _session.Descriptor.Sources.First(source => source.Kind is GraphSourceKind.Edge)
            .Key!.Components.Count;

        var expected = Enumerable
            .Range(0, _scope.Length)
            .Select(index => metadata.FindProperty("ScopeSlot")
                is not null
                ? "ScopeSlot"
                : "S" + index.ToString(CultureInfo.InvariantCulture))
            .Append("Generation")
            .Concat(
                Enumerable
                    .Range(0, logical)
                    .Select(index => "L" + index.ToString(CultureInfo.InvariantCulture)))
            .Concat(["Kind", "Orientation"])
            .ToArray();

        if (primary is null
            || table is not { } store
            || !primary
                .Properties
                .Select(property => property.Name)
                .SequenceEqual(expected))
        {
            return;
        }

        var observed = 0;
        var qualified = true;
        await MySqlGraphNativeIndexFacts
            .ReadAsync(
                _session,
                metadata,
                row =>
                {
                    if (row.Name != "PRIMARY")
                    {
                        return;
                    }

                    var ordinal = observed++;
                    qualified &= ordinal < primary.Properties.Count
                        && row.Position == ordinal + 1
                        && row.Column
                        == primary
                            .Properties[ordinal]
                            .GetColumnName(store)
                        && row is { Unique: true, Prefix: null, Type: "BTREE", Direction: "A", Ignored: "NO" };
                },
                () =>
                {
                    if (qualified && observed == primary.Properties.Count)
                    {
                        _originalArcIndex = "PRIMARY";
                    }
                },
                cancellationToken)
            .ConfigureAwait(false);
    }

    private Expression Endpoint(
        IEntityType arcType,
        Expression arc,
        IReadOnlyList<Expression> anchor,
        GraphTraversalDirection direction
    )
    {
        var prefix = direction is GraphTraversalDirection.Forward
            ? "F"
            : "T";

        if (!_tables.TryGetValue(GraphAdjacencyTableRole.CompactNode, out var mapType))
        {
            if (_layout.Declaration.CompactNodes)
            {
                // WHY: A suitable narrow Host PK is reused instead of allocating a map. Its
                // value need not equal the public canonical key, even when both CLR types match.
                return NativeAnchor(arcType, arc, anchor, direction);
            }

            return Components(arcType, arc, prefix, anchor);
        }

        var map = Expression.Parameter(mapType.ClrType, "adjacencyNode");
        var pointer = direction is GraphTraversalDirection.Forward
            ? "FromNode"
            : "ToNode";

        var match = MySqlGraphProjection.Equal(Property(mapType, map, "Node"), Property(arcType, arc, pointer));
        match = Expression.AndAlso(match, Components(mapType, map, "N", anchor));

        return MySqlGraphSourceQuery.Any(Root(mapType), Expression.Lambda(match, map));
    }

    private Expression NativeAnchor(
        IEntityType arcType,
        Expression arc,
        IReadOnlyList<Expression> anchor,
        GraphTraversalDirection direction
    )
    {
        var side = direction is GraphTraversalDirection.Forward
            ? GraphAdjacencyEndpointSide.From
            : GraphAdjacencyEndpointSide.To;

        Expression present = Expression.Constant(false);

        // WHY: NativeAnchor folds _layout.Endpoints operands into the native expression tree in their current order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _layout.Endpoints.Count; index++)
        {
            var endpoint = _layout.Endpoints[index];

            if (endpoint.Side != side)
            {
                continue;
            }

            var source = _session.Descriptor.Sources.Single(source => source.Path == endpoint.NodeSourcePath);
            var node = Expression.Parameter(source.Metadata.ClrType, "nativeAdjacencyNode");
            Expression match = Expression.Constant(true);

            for (var component = 0; component < anchor.Count; component++)
            {
                match = Expression.AndAlso(
                    match,
                    MySqlGraphProjection.Equal(
                        MySqlGraphProjection.Component(endpoint.CanonicalKey.Components[component], node),
                        anchor[component]));
            }

            for (var component = 0; component < endpoint.PrincipalTuple.Count; component++)
            {
                match = Expression.AndAlso(
                    match,
                    MySqlGraphProjection.Equal(
                        Property(arcType, arc, endpoint.WitnessTuple[component].Name),
                        MySqlGraphProjection.Property(node, endpoint.PrincipalTuple[component])));
            }

            present = Expression.OrElse(
                present,
                MySqlGraphSourceQuery.Any(
                    MySqlGraphSourceQuery.Root(_session.Context, source, _graphKey),
                    Expression.Lambda(match, node)));
        }

        return present;
    }
}
