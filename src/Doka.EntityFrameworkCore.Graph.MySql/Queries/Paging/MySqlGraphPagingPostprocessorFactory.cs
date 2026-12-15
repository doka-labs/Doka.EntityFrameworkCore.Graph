namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves the actual Host/native postprocessor and replaces only the explicit long page offset.</summary>
internal sealed class MySqlGraphPagingPostprocessorFactory : IQueryTranslationPostprocessorFactory
{
    private readonly IQueryTranslationPostprocessorFactory _inner;
    private readonly IServiceProvider _services;

    public MySqlGraphPagingPostprocessorFactory(
        IServiceProvider services,
        IQueryTranslationPostprocessorFactory inner
    )
    {
        _services = services;
        _inner = inner;
    }

    public QueryTranslationPostprocessor Create(
        QueryCompilationContext queryCompilationContext
    ) => new Postprocessor(_services, _inner.Create(queryCompilationContext), queryCompilationContext);

    private sealed class Postprocessor : QueryTranslationPostprocessor
    {
        private readonly QueryCompilationContext _compilation;
        private readonly DbContext _context;
        private readonly QueryTranslationPostprocessor _inner;
        private readonly IServiceProvider _services;

        internal Postprocessor(
            IServiceProvider services,
            QueryTranslationPostprocessor inner,
            QueryCompilationContext compilation
        ) : base(services.GetRequiredService<QueryTranslationPostprocessorDependencies>(), compilation)
        {
            _inner = inner;
            _compilation = compilation;
            _context = services.GetRequiredService<ICurrentDbContext>()
                .Context;

            _services = services;
        }

        public override Expression Process(
            Expression query
        )
        {
            var longOffset = _compilation.Tags.Remove(GraphPagingQuery.LongOffsetTag);
            var inputProjection = _compilation.Tags.Remove(GraphRelationalInputProjection.Tag);
            var graphOutput = _compilation.Tags.Remove(GraphQueryRelation.NativeOutputTag);
            var initialization = _compilation.Tags.Remove(MySqlGraphPrivateProofInitializationScope.QueryTag);

            if (graphOutput)
            {
                // WHY: This marker must reach the command text. Results are read in key order, and a page continues
                // after the last key of the previous one.
                _compilation.Tags.Add(MySqlGraphExactSort.Tag);
            }

            // WHY: Private markers are translation metadata; Host tags remain on the original native pipeline.
            var translated = _inner.Process(query);

            if (initialization)
            {
                translated = MySqlGraphPrivateProofInitializationScope.CurrentRoots(translated, _context);
            }

            if (inputProjection)
            {
                translated = GraphRelationalInputProjection.Apply(translated, _services, _compilation);
            }

            if (!longOffset
                && !graphOutput)
            {
                return translated;
            }

            if (translated is not ShapedQueryExpression
                {
                    QueryExpression: SelectExpression select,
                } shaped)
            {
                throw MissingOffset();
            }

            var nativeOffset = select.Offset;

            if (longOffset)
            {
                if (select.Offset is SqlFunctionExpression
                    {
                        Name: GraphRelationalPagingComparisonPlugin.OffsetFunction, Arguments: { Count: 1 } arguments,
                    })
                {
                    nativeOffset = arguments[0];
                }
                else if (select.Limit is not SqlConstantExpression { Value: 0 })
                {
                    throw MissingOffset();
                }
            }

            var projections = select.Projection;

            if (graphOutput)
            {
                ProjectionExpression[]? mapped = null;

                for (var index = 0; index < select.Projection.Count; index++)
                {
                    var projection = select.Projection[index];
                    var expression = MySqlGraphBinaryProjection.Remap(projection.Expression);

                    if (ReferenceEquals(expression, projection.Expression))
                    {
                        continue;
                    }

                    // WHY: Keep this eager materialization explicit instead of using a spread.
                    // ReSharper disable once UseCollectionExpression
                    mapped ??= select.Projection.ToArray();
                    mapped[index] = new ProjectionExpression(expression, projection.Alias);
                }

                if (mapped is not null)
                {
                    projections = mapped;
                }
            }

            var updated = select.Update(
                select.Tables,
                select.Predicate,
                select.GroupBy,
                select.Having,
                projections,
                select.Orderings,
                nativeOffset,
                select.Limit);

            // WHY: Reader mappings and offsets keep the native projection shape, aliases and ordinals unchanged.
            return ReferenceEquals(updated, select)
                ? translated
                : shaped.UpdateQueryExpression(updated);
        }

        private static GraphQueryException MissingOffset() => new(
            GraphQueryFailureReason.InvalidRequest,
            "The native page offset was not retained by the configured query translation pipeline.");
    }
}
