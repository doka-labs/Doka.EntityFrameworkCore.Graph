namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves native translation while restoring explicit Graph offset and scalar-input contracts.</summary>
internal sealed class GraphRelationalPagingPostprocessorFactory : IQueryTranslationPostprocessorFactory
{
    private readonly IQueryTranslationPostprocessorFactory _inner;
    private readonly IServiceProvider _services;

    public GraphRelationalPagingPostprocessorFactory(
        IServiceProvider services,
        IQueryTranslationPostprocessorFactory inner
    )
    {
        _services = services;
        _inner = inner;
    }

    public QueryTranslationPostprocessor Create(
        QueryCompilationContext queryCompilationContext
    ) =>
        new Postprocessor(_services, _inner.Create(queryCompilationContext), queryCompilationContext);

    private sealed class Postprocessor : QueryTranslationPostprocessor
    {
        private readonly QueryCompilationContext _compilation;
        private readonly QueryTranslationPostprocessor _native;
        private readonly IServiceProvider _services;

        internal Postprocessor(
            IServiceProvider services,
            QueryTranslationPostprocessor native,
            QueryCompilationContext compilation
        )
            : base(services.GetRequiredService<QueryTranslationPostprocessorDependencies>(), compilation)
        {
            _native = native;
            _compilation = compilation;
            _services = services;
        }

        public override Expression Process(
            Expression query
        )
        {
            var longOffset = _compilation.Tags.Remove(GraphPagingQuery.LongOffsetTag);
            var inputProjection = _compilation.Tags.Remove(GraphRelationalInputProjection.Tag);
            _compilation.Tags.Remove(GraphQueryRelation.NativeOutputTag);
            var translated = _native.Process(query);

            if (inputProjection)
            {
                translated = GraphRelationalInputProjection.Apply(translated, _services, _compilation);
            }

            if (!longOffset)
            {
                return translated;
            }

            if (translated is not ShapedQueryExpression { QueryExpression: SelectExpression select } shaped)
            {
                throw MissingOffset();
            }

            if (select.Offset is not SqlFunctionExpression
                {
                    Name: GraphRelationalPagingComparisonPlugin.OffsetFunction, Arguments: { Count: 1 } arguments,
                })
            {
                if (select.Limit is SqlConstantExpression { Value: 0 })
                {
                    return translated;
                }

                throw MissingOffset();
            }

            // WHY: EF's public Skip shape is Int32. The marker retains the actual Int64 parameter
            // through native translation without narrowing it or replacing the provider SQL generator.
            var updated = select.Update(
                select.Tables,
                select.Predicate,
                select.GroupBy,
                select.Having,
                select.Projection,
                select.Orderings,
                arguments[0],
                select.Limit);

            return shaped.UpdateQueryExpression(updated);
        }

        private static GraphQueryException MissingOffset() => new(
            GraphQueryFailureReason.InvalidRequest,
            "The native compilation pipeline did not retain the explicit Graph Int64 page offset.");
    }
}
