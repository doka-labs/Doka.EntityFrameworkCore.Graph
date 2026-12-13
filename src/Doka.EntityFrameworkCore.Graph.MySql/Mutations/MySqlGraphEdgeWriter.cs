namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Writes authoritative originals while borrowing the shared protected native mutation boundary.</summary>
internal static partial class MySqlGraphEdgeWriter
{
    /// <summary>Inspects source shape only; current presence never chooses a hypothetical insertion owner.</summary>
    internal static GraphSupport Inspect<TGraphKey>(
        GraphMutationBinding<TGraphKey> binding,
        bool requireOriginalSource = true
    )
        where TGraphKey : notnull
    {
        var edges = 0;
        var sourceSupport = GraphSupport.Supported;

        try
        {
            // WHY: Inspect each declared edge source in definition order before selecting native mutation support.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
            {
                var source = binding.Descriptor.Sources[index];

                if (source.Kind is GraphSourceKind.Edge)
                {
                    MySqlGraphWriterSourceQuery.ValidatePhysicalShape(source.Metadata);
                    edges++;
                }

                if (source.Kind is GraphSourceKind.Instance
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Edge)
                {
                    sourceSupport = GraphQueryQualification.Combine(
                        sourceSupport,
                        MySqlGraphWriterSourceQuery.InspectShape(binding.HostBinding, source));
                }
            }
        }
        catch (GraphQueryException failure) when (failure.Reason is GraphQueryFailureReason.UnsupportedCombination
            or GraphQueryFailureReason.QualificationUndetermined)
        {
            var status = failure.Reason is GraphQueryFailureReason.QualificationUndetermined
                ? GraphSupportStatus.Undetermined
                : GraphSupportStatus.Unsupported;

            return new GraphSupport(
                status,
                [new GraphSupportRequirement("QualifiedCurrentWriterSourcesRequired")]);
        }

        if (requireOriginalSource && edges == 0)
        {
            return new GraphSupport(
                GraphSupportStatus.Unsupported,
                [new GraphSupportRequirement("MappedOriginalEdgeSourceRequired")]);
        }

        List<GraphSupportRequirement> requirements =
        [
            new("CompatibleHostMutationTransactionRequired"),
            new("TransactionalNativeSourcesRequired"),
            new("CompleteCurrentWriterProtectionRequired"),
            new("QualifiedAtomicMutationBoundaryRequired"),
        ];

        if (binding.Descriptor.Adjacency is not null)
        {
            requirements.Add(new GraphSupportRequirement("CompleteRetainedAdjacencyCoverageRequired"));
        }

        if (binding.Descriptor.HostReadProofs.Count != 0)
        {
            requirements.Add(new GraphSupportRequirement("CompleteCoordinatedHostProofRequired"));
        }

        return GraphQueryQualification.Combine(
            new GraphSupport(GraphSupportStatus.Conditional, requirements),
            sourceSupport);
    }

    /// <summary>Runs a structure-only ensure without fabricating a typed data claim.</summary>
    internal static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        EnsureAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            null,
            cancellationToken),
        cancellationToken);

    /// <summary>Runs a typed ensure with one actual input object and explicitly declared assignments.</summary>
    internal static Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        EnsureAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new AddUnit<TGraphKey, TNodeKey, TEdgeKey>(
            request.Operation,
            new GraphMutationValues.Input<TData>(request.Mapping, request.Values),
            cancellationToken),
        cancellationToken);

    /// <summary>Runs removal through the same original/derived boundary and exact no-op checks.</summary>
    internal static Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        RemoveAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new RemoveUnit<TGraphKey, TNodeKey, TEdgeKey>(
            request,
            cancellationToken),
        cancellationToken);

    // WHY: Mapped column values and key components carry the CLR types of their EF Core properties; EF Core and ADO.NET
    // exchange them as object.
    /// <summary>Verifies actual physical withdrawal rather than trusting an interceptor's affected count.</summary>
    private static Task RequireDeletedAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> address,
        CancellationToken cancellationToken
    )
    {
        protection.Validate();
        var parameters = new List<MySqlGraphParameter>(address.Count);
        var predicate = table.Match(address, parameters);

        return RequireDeletedAsync(protection, table, predicate, parameters, cancellationToken);
    }

    private static async Task RequireDeletedAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        string predicate,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        protection.Validate();
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            // WHY: The existing protected original/range owns concurrency exclusion. This
            // constant projection proves withdrawal; it does not replace full-row protection.
            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    $$"""SELECT 1 FROM {{table.Address}} WHERE {{predicate}} LOCK IN SHARE MODE""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (await reader
                .DbDataReader
                .ReadAsync(cancellationToken)
                .ConfigureAwait(false))
            {
                protection.Frame.Execution.AcquireTransition();

                throw Invalid("The removed authoritative original still exists at its protected native locator.");
            }
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        failure = await MySqlGraphMutationCleanup
            .DisposeAsync(protection.Frame.Boundary, reader, failure)
            .ConfigureAwait(false);

        GraphReadCleanup.Throw(failure);
        protection.Validate();
    }

    private static TKey Canonical<TKey>(
        MySqlGraphWriteProtection.ProtectedRow row
    )
        where TKey : notnull
    {
        var key = row.Source.Key ?? throw Invalid("The actual protected row has no canonical identity.");
        var parts = row.Root.Components(key, row.Values);

        return MySqlGraphProjection.Compose<TKey>(key, parts);
    }

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private static GraphQueryException UnprotectedDomain() => new(
        GraphQueryFailureReason.UnsupportedCombination,
        "Every affected declared domain must be known and protected before original data can change.");
}
