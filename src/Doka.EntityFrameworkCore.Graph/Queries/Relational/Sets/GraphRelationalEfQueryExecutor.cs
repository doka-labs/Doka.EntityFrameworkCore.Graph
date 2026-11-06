namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Binds shared query semantics to qualified EF relational sources and native workspace storage.</summary>
internal abstract partial class GraphRelationalEfQueryExecutor : GraphRelationalQueryExecutor
{
    /// <summary>Gets the selected provider's native read, equality, ordering and workspace facts.</summary>
    protected abstract GraphRelationalReadPlatform ReadPlatform { get; }

    /// <inheritdoc />
    protected override IGraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>
        CreateSource<TGraphKey, TNodeKey, TEdgeKey>(
            GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
        ) =>
        new GraphRelationalReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, ReadPlatform);

    /// <inheritdoc />
    protected override IGraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>
        CreateCostSource<TGraphKey, TNodeKey, TEdgeKey, TCost>(
            GraphCostRequest<TGraphKey, TNodeKey, TEdgeKey, TCost> request
        ) =>
        new GraphRelationalCostReadSource<TGraphKey, TNodeKey, TEdgeKey, TCost>(request, ReadPlatform);

    /// <inheritdoc />
    protected override IGraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>
        CreateJourneySource<TGraphKey, TNodeKey, TEdgeKey>(
            GraphJourneyReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
        ) =>
        new GraphRelationalJourneyReadSource<TGraphKey, TNodeKey, TEdgeKey>(request, ReadPlatform);

    /// <inheritdoc />
    protected override GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    ) => QualifyRead(request);

    private GraphSupport QualifyRead<TGraphKey, TNodeKey, TEdgeKey>(
        GraphReadRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        request.Binding.Validate();

        if (!string.Equals(request.Binding.Descriptor.ProviderName, ProviderName, StringComparison.Ordinal))
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("MatchingNativeProviderRequired")]);
        }

        try
        {
            GraphRelationalQueryShape.Validate(request);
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
            ]);
    }
}
