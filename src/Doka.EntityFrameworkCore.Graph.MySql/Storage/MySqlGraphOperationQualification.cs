namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Shares the native source prerequisite check between inspection and executing terminals.</summary>
internal static class MySqlGraphOperationQualification
{
    internal const string ProviderName = "Doka.EntityFrameworkCore.MySql";

    /// <summary>Checks actual query bindings without opening a connection or establishing a read view.</summary>
    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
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
                [new GraphSupportRequirement("NativeSourceQualificationRequired")]);
        }

        // WHY: Metadata shape does not establish this execution's transactional view,
        // native identity or provider translation. The source checks them in the same execution scope.
        var requirements = new List<GraphSupportRequirement>
        {
            new("CompatibleHostReadViewRequired"),
            new("TransactionalNativeSourcesRequired"),
            new("NativeSourceIdentityQualificationRequired"),
            new("NativeQueryTranslationRequired"),
        };

        if (request.Binding.Descriptor.Adjacency is not null
            && request.Operation is not GraphStructuralOperation.ContainsNode)
        {
            requirements.Add(new GraphSupportRequirement("ValidatedAdjacencyWhenEdgesConsumed"));
        }

        if (request.Operation is GraphStructuralOperation.Reachability)
        {
            var recursive = SelectRecursive(request);
            var workset = request.Binding.Descriptor.Workset;

            if (recursive is null
                && workset.Model.FindEntityType(workset.NodeEntityName) is null)
            {
                return new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("PredeclaredWorksetRequired")]);
            }

            requirements.Add(
                new GraphSupportRequirement(
                    true switch
                    {
                        _ when recursive is not null => "NativeRecursiveCompletenessRequired",
                        _ when request.Binding.Descriptor.Workset.IsInstalled => "InstalledWorksetTransactionRequired",
                        _ => "TemporaryWorksetRequired",
                    }));
        }

        return new GraphSupport(GraphSupportStatus.Conditional, requirements);
    }

    /// <summary>Shares the metadata route decision; null selects ordinary EF reads through a workset.</summary>
    internal static MySqlGraphRecursiveShape? SelectRecursive<TGraphKey, TNodeKey, TEdgeKey>(
        GraphStructuralRequest<TGraphKey, TNodeKey, TEdgeKey> request
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => request.AsOfUtc is null
        ? MySqlGraphRecursiveQualification.Bind(request)
        : null;
}
