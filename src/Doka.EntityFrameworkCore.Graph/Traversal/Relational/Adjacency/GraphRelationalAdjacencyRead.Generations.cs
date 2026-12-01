namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalAdjacencyRead<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Joins the published scope header with its complete generation shape evidence.</summary>
    private IQueryable<ActiveGeneration> ActiveGenerationQuery(
        GraphRelationalAdjacencyShape shape
    )
    {
        var headerRoot = Root(GraphAdjacencyTableRole.Scope, false);
        var headerRow = Expression.Parameter(headerRoot.ElementType, "adjacencyHeader");
        var headerDigest = Value(headerRow, GraphAdjacencyTableRole.Scope, "ActiveShape");
        headerRoot = GraphRelationalSourceQuery.Where(
            headerRoot,
            Expression.Lambda(
                Expression.AndAlso(
                    Expression.NotEqual(headerDigest, Expression.Constant(null, typeof(byte[]))),
                    Expression.Equal(Expression.ArrayLength(headerDigest), Expression.Constant(shape.Digest.Length))),
                headerRow));

        var generationRoot = Root(GraphAdjacencyTableRole.Generation, false);
        var generationRow = Expression.Parameter(generationRoot.ElementType, "adjacencyGeneration");
        generationRoot = GraphRelationalSourceQuery.Where(
            generationRoot,
            Expression.Lambda(
                Expression.AndAlso(
                    Expression.Equal(
                        Expression.ArrayLength(
                            Value(
                                generationRow,
                                GraphAdjacencyTableRole.Generation,
                                "ShapeDocument")),
                        Expression.Constant(shape.Document.Length)),
                    Expression.Equal(
                        Expression.ArrayLength(
                            Value(
                                generationRow,
                                GraphAdjacencyTableRole.Generation,
                                "ShapeDigest")),
                        Expression.Constant(shape.Digest.Length))),
                generationRow));

        var projection = Expression.New(
            typeof(ActiveGeneration)
                .GetConstructors()
                .Single(),
            Value(headerRow, GraphAdjacencyTableRole.Scope, "ActiveGeneration"),
            headerDigest,
            Value(headerRow, GraphAdjacencyTableRole.Scope, "ActiveProof"),
            Value(headerRow, GraphAdjacencyTableRole.Scope, "TargetGeneration"),
            Expression.NotEqual(
                Value(headerRow, GraphAdjacencyTableRole.Scope, "TargetShape"),
                Expression.Constant(null, typeof(byte[]))),
            Value(generationRow, GraphAdjacencyTableRole.Generation, "ShapeFormat"),
            Value(generationRow, GraphAdjacencyTableRole.Generation, "ShapeDigest"),
            Value(generationRow, GraphAdjacencyTableRole.Generation, "ShapeDocument"),
            Value(generationRow, GraphAdjacencyTableRole.Generation, "CoverageValidated"));

        var joined = Expression.Call(
            typeof(Queryable),
            nameof(Queryable.Join),
            [headerRoot.ElementType, generationRoot.ElementType, typeof(ulong?), typeof(ActiveGeneration)],
            headerRoot.Expression,
            generationRoot.Expression,
            Expression.Quote(
                Expression.Lambda(
                    Value(
                        headerRow,
                        GraphAdjacencyTableRole.Scope,
                        "ActiveGeneration"),
                    headerRow)),
            Expression.Quote(
                Expression.Lambda(
                    Expression.Convert(
                        Value(
                            generationRow,
                            GraphAdjacencyTableRole.Generation,
                            "Generation"),
                        typeof(ulong?)),
                    generationRow)),
            Expression.Quote(Expression.Lambda(projection, headerRow, generationRow)));

        return headerRoot.Provider.CreateQuery<ActiveGeneration>(joined);
    }

    private static ulong RequireActiveGeneration(
        GraphRelationalRows<ActiveGeneration>? rows,
        GraphRelationalAdjacencyShape shape
    )
    {
        if (rows is null
            || rows.Count != 1
            || rows[0].Active is not { } generation
            || generation == 0
            || rows[0].HeaderProof != 1
            || rows[0].HeaderDigest is not { } digest
            || !digest
                .AsSpan()
                .SequenceEqual(shape.Digest)
            || rows[0].Format != shape.Format
            || rows[0].Coverage != 1
            || !rows[0]
                .Digest
                .AsSpan()
                .SequenceEqual(shape.Digest)
            || !rows[0]
                .Document
                .AsSpan()
                .SequenceEqual(shape.Document))
        {
            throw Invalid("The native adjacency has no complete active generation with matching shape and coverage.");
        }

        return generation;
    }

    /// <summary>
    /// Uses database joins as a candidate restriction while ordinary original admission remains authoritative.
    /// </summary>
    internal IQueryable Candidates(
        IQueryable originals,
        GraphSourceDescriptor original,
        TNodeKey node,
        GraphTraversalDirection direction
    )
    {
        _session.Validate(_session.Execution, CancellationToken.None);
        var row = Expression.Parameter(originals.ElementType, "adjacencyOriginal");
        var descriptor = _source.Identity.Nodes[0].Key!;
        var parts = GraphRelationalProjection.Split(descriptor, node);
        var anchor = new Expression[parts.Length];

        for (var index = 0; index < parts.Length; index++)
        {
            anchor[index] = GraphRelationalProjection.Parameter(parts[index], descriptor.Components[index].ClrType);
        }

        var exists = IncidentOriginal(original, row, anchor, direction);

        return GraphRelationalSourceQuery.Where(originals, Expression.Lambda(exists, row));
    }

    [UsedImplicitly(ImplicitUseTargetFlags.WithMembers)]
    private sealed record ActiveGeneration(
        ulong? Active,
        byte[]? HeaderDigest,
        byte? HeaderProof,
        ulong? Target,
        bool HasTargetShape,
        int Format,
        byte[] Digest,
        byte[] Document,
        byte Coverage
    );
}
