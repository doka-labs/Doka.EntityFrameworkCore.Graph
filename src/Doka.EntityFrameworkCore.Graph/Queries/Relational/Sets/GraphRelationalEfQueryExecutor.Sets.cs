namespace Doka.EntityFrameworkCore.Graph;

internal abstract partial class GraphRelationalEfQueryExecutor
{
    internal override GraphQueryRelation<TResult> DescribeSet<TGraphKey, TNodeKey, TEdgeKey, TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>.Describe<TResult>(
        request,
        ReadPlatform,
        ReadPlatform.WorkspaceDialect);

    protected override GraphSupport QualifySetCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        SetQueryOperation operation
    )
    {
        var read = QualifyRead(request);
        _ = request.Binding.Descriptor.Workset.RequireResult(request.Binding.Descriptor);

        return GraphQueryQualification.Combine(
            read,
            new GraphSupport(
                GraphSupportStatus.Conditional,
                [
                    new GraphSupportRequirement(
                        request.Binding.Descriptor.Workset.IsInstalled
                            ? "InstalledOperationResultStorageRequired"
                            : "TemporaryOperationResultStorageRequired"),
                ]));
    }

    protected override async ValueTask<GraphQueryRelation<TResult>>
        OpenSetCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TResult>(
            GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphQueryReadContext context,
            CancellationToken cancellationToken
        )
    {
        context.SupportsLongPageOffsets = ReadPlatform.WorkspaceDialect.SupportsLongOffsets(request.Binding.Context);
        var owner = context.GetOrCreate(request.Binding.Context, () => new GraphRelationalSetReadOwner(ReadPlatform));
        var session = await owner
            .SessionAsync(request.Binding.HostBinding, context.Execution, cancellationToken)
            .ConfigureAwait(false);

        var dialect = ReadPlatform.WorkspaceDialect;

        if (dialect.SupportsCopiedResultBasis
            && context.Operation is SetQueryOperation.Page or SetQueryOperation.ExplorePage
            && request.Binding.Options.Algorithms?.ResultBasisStrategy is GraphResultBasisStrategy.Shared
                or GraphResultBasisStrategy.SharedIndexed)
        {
            context.PageBasisPlatform ??= new GraphQueryPageBasisPlatform(
                session.Context,
                context.Execution,
                callbackCancellationToken => session.Validate(context.Execution, callbackCancellationToken),
                session.ValidateCleanup,
                dialect.CreateCopiedResultBasisSql,
                dialect.DropTemporaryTableSql,
                dialect.CountInputSql,
                dialect.CopiedResultBasisNumericOrderOnly,
                requestIndex: request.Binding.Options.Algorithms?.ResultBasisStrategy
                    is GraphResultBasisStrategy.SharedIndexed,
                canIndex: facts => dialect.CanIndexLookup(facts, session),
                createOrderIndex: (name, fields) => dialect.CreateLookupIndexSql(
                    name,
                    session
                        .Context
                        .GetService<ISqlGenerationHelper>()
                        .DelimitIdentifier(
                            "dg_basis_order_"
                            + Guid
                                .NewGuid()
                                .ToString("N")),
                    string.Join(", ", fields)));
        }

        var relation = await GraphRelationalSetRelation<TGraphKey, TNodeKey, TEdgeKey>
            .OpenAsync(
                request,
                ReadPlatform,
                ReadPlatform.WorkspaceDialect,
                session,
                cancellationToken)
            .ConfigureAwait(false);

        context.GetOrCreate(relation, () => relation);
        owner.RegisterRoots(relation.KnownRoots);

        if (relation.NativeDomainRoots is { } domains)
        {
            owner.RegisterRoots(domains);
        }

        if (relation.TemporalRoots is { } temporal)
        {
            owner.RegisterRoots(temporal);
        }

        return relation.Result<TResult>();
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

    internal override async ValueTask PrepareHostAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable source,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        var dependencies = HostDependencies(request, source);
        var owner = context.GetOrCreate(request.Binding.Context, () => new GraphRelationalSetReadOwner(ReadPlatform));
        var session = await owner
            .SessionAsync(request.Binding.HostBinding, context.Execution, cancellationToken)
            .ConfigureAwait(false);

        await session
            .RequireReadViewAsync(dependencies, cancellationToken)
            .ConfigureAwait(false);
    }

    internal override async ValueTask PrepareResultQueryAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        IQueryable query,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    )
    {
        var owner = context.GetOrCreate(request.Binding.Context, () => new GraphRelationalSetReadOwner(ReadPlatform));
        var session = await owner
            .SessionAsync(request.Binding.HostBinding, context.Execution, cancellationToken)
            .ConfigureAwait(false);

        var visitor = new GraphRelationalSourceDependencies(request.Binding.Context.Model, owner.OwnsRoot);
        visitor.Visit(query.Expression);
        await session
            .RequireReadViewAsync(visitor.Entities, cancellationToken)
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

        var visitor = new GraphRelationalSourceDependencies(request.Binding.Context.Model);
        visitor.Visit(source.Expression);

        return visitor.Entities;
    }
}
