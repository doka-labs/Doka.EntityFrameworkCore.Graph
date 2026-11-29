namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphQueryExecutor
{
    internal override GraphQueryRelation<TResult> DescribeSet<TGraphKey, TNodeKey, TEdgeKey, TResult>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>.Describe<TResult>(request);

    protected override GraphSupport QualifySetCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        SetQueryOperation operation
    )
    {
        if (!string.Equals(request.Binding.Descriptor.ProviderName, ProviderName, StringComparison.Ordinal))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("MatchingNativeProviderRequired")]);
        }

        try
        {
            MySqlGraphReadSource<TGraphKey, TNodeKey, TEdgeKey>.ValidateShape(request);

            if (request.Binding.Descriptor.Workset.Model.FindEntityType(
                request.Binding.Descriptor.Workset.ResultEntityName) is null)
            {
                return new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("NativeOperationResultCarrierRequired")]);
            }
        }
        catch (GraphQueryException failure) when (failure.Reason is GraphQueryFailureReason.UnsupportedCombination)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("NativeSourceShapeRequired")]);
        }
        catch (GraphQueryException failure) when (failure.Reason is GraphQueryFailureReason.QualificationUndetermined)
        {
            return new GraphSupport(
                GraphSupportStatus.Undetermined,
                [new GraphSupportRequirement("QualifiedNativeSourceRequired")]);
        }

        return new GraphSupport(
            GraphSupportStatus.Conditional,
            [
                new GraphSupportRequirement("CompatibleHostReadViewRequired"),
                new GraphSupportRequirement("TransactionalNativeSourcesRequired"),
                new GraphSupportRequirement("NativeQueryTranslationRequired"),
                new GraphSupportRequirement(
                    request.Binding.Descriptor.Workset.IsInstalled
                        ? "InstalledOperationResultStorageRequired"
                        : "TemporaryOperationResultStorageRequired"),
            ]);
    }

    protected override async ValueTask<GraphQueryRelation<TResult>>
        OpenSetCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TResult>(
            GraphSetRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            GraphQueryReadContext context,
            CancellationToken cancellationToken
        )
    {
        context.SupportsLongPageOffsets = request.Binding.Context.GetService<
                IQueryCompilationContextFactory>()
            is MySqlGraphPagingCompilationContextFactory { IsQualified: true };

        if (!context.SupportsLongPageOffsets)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.UnsupportedCombination,
                "The configured compilation pipeline has no qualified Graph query adapter.");
        }

        var owner = context.GetOrCreate(request.Binding.Context, static () => new MySqlGraphSetReadOwner());
        var session = await owner
            .SessionAsync(request.Binding.HostBinding, context.Execution, cancellationToken)
            .ConfigureAwait(false);

        if (context.Operation is SetQueryOperation.Page or SetQueryOperation.ExplorePage
            && request.Binding.Options.Algorithms?.ResultBasisStrategy is GraphResultBasisStrategy.Shared
                or GraphResultBasisStrategy.SharedIndexed)
        {
            context.PageBasisPlatform ??= new GraphQueryPageBasisPlatform(
                session.Context,
                context.Execution,
                session.Validate,
                callbackCancellationToken =>
                {
                    callbackCancellationToken.ThrowIfCancellationRequested();
                    session.ReadScope.Validate();
                },
                static (name, select) => $$"""
                    CREATE TEMPORARY TABLE {{name}} ENGINE=InnoDB ROW_FORMAT=DYNAMIC AS {{select}}
                    """,
                static name => $$"""DROP TEMPORARY TABLE {{name}}""",
                static name => $$"""SELECT COUNT(*) FROM {{name}}""",
                canCopyDirect: query =>
                {
                    var dependencies = new GraphRelationalSourceDependencies(session.Context.Model, owner.OwnsRoot);
                    dependencies.Visit(query.Expression);

                    // WHY: InnoDB INSERT SELECT can use a stronger/current source read under RR.
                    // Only owned private rows can use that copy; Host facts retain ordinary SELECT pages.
                    return dependencies.Entities.Count == 0;
                },
                canRepeatHostRows: (query, callbackCancellationToken) =>
                {
                    var dependencies = new GraphRelationalSourceDependencies(session.Context.Model, owner.OwnsRoot);
                    dependencies.Visit(query.Expression);

                    return session.RuntimeFacts.HasMaterializedHostColumnsAsync(
                        session,
                        dependencies.Entities,
                        callbackCancellationToken);
                },
                requestIndex: request.Binding.Options.Algorithms?.ResultBasisStrategy
                    is GraphResultBasisStrategy.SharedIndexed,

                // WHY: Sixteen complete integer cells require at most 128 bytes; actual page capacity
                // is still checked by the same native DYNAMIC key budget as other private worksets.
                canIndex: facts => facts.Count <= 16
                    && MySqlGraphWorksetModelPolicy.MaximumKeyBytes(session.RuntimeFacts.PageSize) is >= 128,
                createIndexed: static (name, select, fields) => $$"""
                    CREATE TEMPORARY TABLE {{name}} (KEY `DokaBasisOrder` ({{string.Join(", ", fields)}}))
                     ENGINE=InnoDB ROW_FORMAT=DYNAMIC AS {{select}}
                    """);
        }

        var relation = await MySqlGraphSetRelation<TGraphKey, TNodeKey, TEdgeKey>
            .OpenAsync(
                request,
                session,
                cancellationToken)
            .ConfigureAwait(false);

        context.GetOrCreate(relation, () => relation);
        owner.RegisterRoots(relation.KnownRoots);

        if (relation.TemporalRoots is { } temporalRoots)
        {
            // WHY: Result admission contains this live temporal owner's exact published SQL roots.
            // Unknown Host SQL remains subject to the ordinary dependency qualification rejection.
            owner.RegisterRoots(temporalRoots);
        }

        return relation.Result<TResult>();
    }
}
