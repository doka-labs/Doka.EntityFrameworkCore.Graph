namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphQueryExecutor
{
    /// <inheritdoc />
    internal override void RequireRepeatedReferences(
        GraphBinding binding
    )
    {
        // WHY: MySQL cannot reopen one temporary table for two aliases in the same statement.
        // Re-running the closure would consume the search budget twice and could change the result.
        if (!binding.Descriptor.Workset.IsInstalled
            && !binding.Context.Database.IsMariaDb())
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "MySQL requires installed worksets to reference a graph relation twice in one Host query.");
        }
    }

    internal override GraphSupport QualifyHost<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable source
    )
    {
        try
        {
            _ = HostDependencies(request, source);

            return new GraphSupport(
                GraphSupportStatus.Conditional,
                [
                    new GraphSupportRequirement("TransactionalNativeHostSourcesRequired"),
                    new GraphSupportRequirement("NativeHostQueryTranslationRequired"),
                ]);
        }
        catch (GraphQueryException failure) when (failure.Reason is GraphQueryFailureReason.QualificationUndetermined)
        {
            return new GraphSupport(
                GraphSupportStatus.Undetermined,
                [new GraphSupportRequirement("QualifiedNativeHostSourcesRequired")]);
        }
    }

    internal override async Task PrepareHostAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable source,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        var dependencies = HostDependencies(request, source);
        var owner = context.GetOrCreate(request.Binding.Context, static () => new MySqlGraphSetReadOwner());
        var session = await owner
            .SessionAsync(request.Binding.HostBinding, context.Execution, cancellationToken)
            .ConfigureAwait(false);

        await session
            .RuntimeFacts
            .EnsureTransactionalAsync(session, dependencies, cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async Task PrepareResultQueryAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable query,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        var owner = context.GetOrCreate(request.Binding.Context, static () => new MySqlGraphSetReadOwner());
        var session = await owner
            .SessionAsync(request.Binding.HostBinding, context.Execution, cancellationToken)
            .ConfigureAwait(false);

        var expression = new OwnedResultRoots(owner).Visit(query.Expression);
        var visitor = new MySqlGraphSourceDependencies(request.Binding.Context.Model);
        visitor.Visit(expression);
        await session
            .RuntimeFacts
            .EnsureTransactionalAsync(session, visitor.Entities, cancellationToken)
            .ConfigureAwait(false);
    }

    private static IReadOnlyList<IEntityType> HostDependencies<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable source
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        request.Binding.Validate();

        if (!ReferenceEquals(
            source.Provider,
            request.Binding.Context.GetService<IAsyncQueryProvider>()))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.QualificationUndetermined,
                "A composed Host source must use the same actual mapped context query provider.");
        }

        var visitor = new MySqlGraphSourceDependencies(request.Binding.Context.Model);
        visitor.Visit(source.Expression);

        return visitor.Entities;
    }

    /// <summary>Removes only actual owned result SQL from dependency analysis; it never executes this tree.</summary>
    private sealed class OwnedResultRoots : ExpressionVisitor
    {
        private readonly MySqlGraphSetReadOwner _owner;

        public OwnedResultRoots(
            MySqlGraphSetReadOwner owner
        )
        {
            _owner = owner;
        }

        protected override Expression VisitExtension(
            Expression node
        ) => _owner.OwnsRoot(node)
            && node is EntityQueryRootExpression root
                ? new EntityQueryRootExpression(root.EntityType)
                : base.VisitExtension(node);
    }
}
