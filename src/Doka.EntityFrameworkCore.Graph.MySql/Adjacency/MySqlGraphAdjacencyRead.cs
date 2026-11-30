namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Consumes one validated adjacency generation inside the operation's existing Host read view.</summary>
/// <remarks>
/// This owner never creates coverage, allocates compact references or acquires writer locks.
/// Original source/admission queries remain authoritative for payloads, participation and provenance.
/// </remarks>
internal sealed class MySqlGraphAdjacencyRead
{
    private readonly GraphInstanceKey _graphKey;

    private readonly GraphAdjacencyDescriptor _layout;

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    private readonly object?[] _scope;
    private readonly MySqlGraphSession _session;
    private readonly Dictionary<GraphAdjacencyTableRole, IEntityType> _tables = [];
    private ulong _generation;
    private string? _originalArcIndex;

    private MySqlGraphAdjacencyRead(
        MySqlGraphSession session,
        GraphInstanceKey graphKey
    )
    {
        _session = session;
        _graphKey = graphKey;
        _layout = session.Descriptor.Adjacency
            ?? throw Invalid("An adjacency read requires its actual configured layout.");

        var scopeKey = session
            .Descriptor
            .Sources
            .Select(source => source.GraphKey)
            .FirstOrDefault(key => key is not null);

        _scope = scopeKey is null
            ? [(byte)1]
            : graphKey.Split(scopeKey);

        // WHY: Bind each indexed adjacency table to the required model entity before constructing the native reader.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < _layout.Tables.Count; index++)
        {
            var role = _layout.Tables[index];
            _tables.Add(
                role.Role,
                session.Context.Model.FindEntityType(role.EntityName)
                ?? throw Invalid("A configured adjacency role is absent from the actual model."));
        }
    }

    /// <summary>Qualifies only the actually consumed generation in the same coherent native read scope.</summary>
    internal static async ValueTask<MySqlGraphAdjacencyRead> OpenAsync(
        MySqlGraphSession session,
        GraphInstanceKey graphKey,
        CancellationToken cancellationToken
    )
    {
        var owner = new MySqlGraphAdjacencyRead(session, graphKey);
        await owner
            .QualifyAsync(cancellationToken)
            .ConfigureAwait(false);

        return owner;
    }

    /// <summary>Restricts original candidates through an indexed endpoint and complete original decoder.</summary>
    internal Expression IncidentOriginal(
        GraphSourceDescriptor source,
        Expression original,
        IReadOnlyList<Expression> anchor,
        GraphTraversalDirection direction
    )
    {
        _session.Validate(cancellationToken: _session.Execution.CancellationToken);
        var named = _session.Descriptor.IsMultigraph;
        var arcType = Table(
            named
                ? GraphAdjacencyTableRole.MultiArc
                : GraphAdjacencyTableRole.SimpleArc);

        var arc = Expression.Parameter(arcType.ClrType, "adjacentArc");
        var decoder = _layout.Originals.Single(item => item.SourcePaths.Contains(
            source.Path,
            StringComparer.Ordinal));

        var endpoint = Endpoint(arcType, arc, anchor, direction);
        Expression originalMatch;

        if (named)
        {
            // WHY: A locking derived root cannot rely on the optimizer to infer the key
            // equality through the nested owner. Keep its native index predicate explicit.
            endpoint = Expression.AndAlso(
                endpoint,
                GraphRelationalAdjacencyIdentity.LogicalOriginal(
                    arcType,
                    arc,
                    source,
                    original));

            var ownerType = Table(GraphAdjacencyTableRole.MultiOwner);
            var owner = Expression.Parameter(ownerType.ClrType, "originalOwner");
            var match = MatchNamed(ownerType, owner, arcType, arc);
            match = Expression.AndAlso(match, MatchOriginal(ownerType, owner, decoder, original));

            // WHY: An owner-led semijoin inside the arc aggregate loses the arc's direct logical
            // key lookup and can scan the generation per original. Retain both correlated probes.
            originalMatch = GraphRelationalAdjacencyIdentity.HasOriginal(
                Root(ownerType),
                Expression.Lambda(match, owner));
        }
        else
        {
            originalMatch = MatchOriginal(arcType, arc, decoder, original);
        }

        return GraphRelationalAdjacencyIdentity.HasOriginal(
            Root(arcType, originalLookup: named),
            Expression.Lambda(Expression.AndAlso(endpoint, originalMatch), arc));
    }

    private async ValueTask QualifyAsync(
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
    private async ValueTask QualifyOriginalArcIndexAsync(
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

    private Expression MatchOriginal(
        IEntityType ownerType,
        Expression owner,
        GraphAdjacencyOriginalDescriptor decoder,
        Expression original
    )
    {
        if (!_tables.TryGetValue(GraphAdjacencyTableRole.CompactOriginal, out var mapType))
        {
            return Witness(ownerType, owner, decoder, original);
        }

        var map = Expression.Parameter(mapType.ClrType, "adjacencyOriginal");
        var match = MySqlGraphProjection.Equal(
            Property(mapType, map, "Original"),
            Property(ownerType, owner, "Original"));

        if (_session.Descriptor.IsMultigraph)
        {
            match = Expression.AndAlso(match, MatchNamed(mapType, map, ownerType, owner));
        }

        match = Expression.AndAlso(match, Witness(mapType, map, decoder, original));

        return MySqlGraphSourceQuery.Any(Root(mapType), Expression.Lambda(match, map));
    }

    private static Expression Witness(
        IEntityType ownerType,
        Expression owner,
        GraphAdjacencyOriginalDescriptor decoder,
        Expression original
    )
    {
        Expression match = Expression.Constant(true);

        if (ownerType.FindProperty("Source") is { } source)
        {
            match = MySqlGraphProjection.Equal(
                MySqlGraphProjection.Property(owner, source),
                MySqlGraphProjection.Parameter(decoder.Slot, source.ClrType));
        }

        for (var index = 0; index < decoder.WitnessTuple.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(ownerType, owner, decoder.WitnessTuple[index].Name),
                    MySqlGraphProjection.Property(original, decoder.ScopedPrincipalTuple[index])));
        }

        return match;
    }

    private static Expression MatchNamed(
        IEntityType firstType,
        Expression first,
        IEntityType secondType,
        Expression second
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0;
            firstType.FindProperty("L" + index.ToString(CultureInfo.InvariantCulture)) is not null;
            index++)
        {
            var name = "L" + index.ToString(CultureInfo.InvariantCulture);
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(firstType, first, name),
                    Property(secondType, second, name)));
        }

        if (firstType.FindProperty("Kind") is not null
            && secondType.FindProperty("Kind") is not null)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(firstType, first, "Kind"),
                    Property(secondType, second, "Kind")));
        }

        return match;
    }

    private static Expression Components(
        IEntityType metadata,
        Expression row,
        string prefix,
        IReadOnlyList<Expression> values
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0; index < values.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    Property(metadata, row, prefix + index.ToString(CultureInfo.InvariantCulture)),
                    values[index]));
        }

        return match;
    }

    private IQueryable Root(
        IEntityType metadata,
        bool includeGeneration = true,
        bool originalLookup = false
    )
    {
        var row = Expression.Parameter(metadata.ClrType, "adjacencyScope");
        Expression match = Expression.Constant(true);
        var singleton = metadata.FindProperty("ScopeSlot");

        for (var index = 0; index < _scope.Length; index++)
        {
            var property = singleton
                ?? metadata.FindProperty("S" + index.ToString(CultureInfo.InvariantCulture))
                ?? throw Invalid("The complete adjacency scope column is absent.");

            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, property),
                    MySqlGraphProjection.Parameter(_scope[index], property.ClrType)));
        }

        if (includeGeneration)
        {
            var property = metadata.FindProperty("Generation")!;
            match = Expression.AndAlso(
                match,
                MySqlGraphProjection.Equal(
                    MySqlGraphProjection.Property(row, property),
                    MySqlGraphProjection.Parameter(_generation, property.ClrType)));
        }

        IQueryable root;

        var originalIndex = originalLookup
            ? _originalArcIndex
            : null;

        var frame = _session.MutationOwner;

        if (frame is not null
            || originalIndex is not null)
        {
            frame?.Validate(_session.Execution.CancellationToken);
            var store = StoreObjectIdentifier.Create(metadata, StoreObjectType.Table)
                ?? throw Invalid("An owned current adjacency root requires its actual physical table.");

            var helper = _session.Context.GetService<ISqlGenerationHelper>();
            List<MySqlGraphParameter> parameters = [];
            List<string> predicates = [];

            for (var index = 0; index < _scope.Length; index++)
            {
                var property = singleton ?? metadata.FindProperty("S" + index.ToString(CultureInfo.InvariantCulture))!;
                var name = "scope" + index.ToString(CultureInfo.InvariantCulture);
                parameters.Add(
                    new MySqlGraphParameter(
                        name,
                        property.GetRelationalTypeMapping(),
                        _scope[index],
                        false));

                predicates.Add($$"""{{helper.DelimitIdentifier(property.GetColumnName(store)!)}} = @{{name}}""");
            }

            if (includeGeneration)
            {
                var property = metadata.FindProperty("Generation")!;
                parameters.Add(
                    new MySqlGraphParameter(
                        "generation",
                        property.GetRelationalTypeMapping(),
                        _generation,
                        false));

                predicates.Add(
                    $$"""
                    {{
                        helper.DelimitIdentifier(property.GetColumnName(store)!)
                    }} = @generation
                    """);
            }

            var columns = metadata
                .GetProperties()
                .Select(property =>
                    helper.DelimitIdentifier(property.GetColumnName(store)!));

            var columnSql = string.Join(", ", columns);
            var identifierSql = helper.DelimitIdentifier(store.Name, store.Schema);
            var indexHintSql = MySqlGraphWriterSourceQuery.IndexHintSql(
                originalIndex is null
                    ? null
                    : helper.DelimitIdentifier(originalIndex),
                forceIndex: true);

            var predicateSql = string.Join(" AND ", predicates);
            var conditionSql = frame is null
                ? string.Empty
                : " LOCK IN SHARE MODE";

            var sql = $$"""
                SELECT {{columnSql}} FROM {{identifierSql}}{{indexHintSql}} WHERE
                 {{predicateSql}}{{conditionSql}}
                """;

            root = MySqlGraphSourceQuery.SqlRoot(
                _session.Context,
                metadata,
                sql,
                MySqlGraphSourceQuery.NativeParameters(_session, parameters));
        }
        else
        {
            root = MySqlGraphSourceQuery.Root(_session.Context, metadata);
        }

        return MySqlGraphSourceQuery.Where(root, Expression.Lambda(match, row));
    }

    private IEntityType Table(
        GraphAdjacencyTableRole role
    ) => _tables[role];

    private static Expression Property(
        IEntityType metadata,
        Expression row,
        string name
    ) => MySqlGraphProjection.Property(
        row,
        metadata.FindProperty(name)
        ?? throw Invalid("A selected adjacency decoder column is absent from its actual model."));

    private static GraphQueryException Invalid(
        string message
    ) => new(GraphQueryFailureReason.QualificationUndetermined, message);

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ActiveGeneration(
        ulong? Generation,
        byte? Proof,
        byte[]? Shape,
        int Format,
        byte[] Digest,
        byte[] Document,
        byte Coverage
    );
}
