namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Shares metadata qualification and terminal preparation with the native operation owner.</summary>
internal abstract partial class GraphMutationExecutor
{
    /// <summary>Gets the transaction isolation the host must supply for writes.</summary>
    internal abstract IsolationLevel RequiredIsolation { get; }

    internal abstract string ProviderName { get; }

    /// <summary>Reports only the migration-owned mapping, independent of operation eligibility.</summary>
    internal virtual bool HasMappedChangeJournal(
        IModel model,
        string identity
    ) => false;

    private GraphSupport Qualify<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphEdgeMutationOperation operation,
        string? dataName = null,
        Type? dataType = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        if (!string.Equals(ProviderName, binding.Descriptor.ProviderName, StringComparison.Ordinal))
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.ProviderMismatch,
                "The mutation executor does not match this graph binding's native provider.");
        }

        var common = InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(binding, operation, dataName, dataType);

        return GraphQueryQualification.Combine(
            common,
            QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(binding));
    }

    internal Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAddAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        PrepareAdd(request, cancellationToken);
        GraphQueryQualification.EnsureExecutable(
            Qualify<TGraphKey, TNodeKey, TEdgeKey>(request.Binding, GraphEdgeMutationOperation.Ensure));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeEnsure,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteAddCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    internal Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(request.Mapping);
        PrepareAdd(request.Operation, cancellationToken);
        GraphQueryQualification.EnsureExecutable(
            Qualify<TGraphKey, TNodeKey, TEdgeKey>(
                request.Operation.Binding,
                GraphEdgeMutationOperation.Ensure,
                request.Mapping.Name,
                typeof(TData)));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeEnsure,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteAddCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    internal Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteRemoveAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();
        request.Binding.HostBinding.ValidateReferenceAddress();
        ArgumentNullException.ThrowIfNull(request.Key);
        request.Binding.RequireCompatible(request.ReferenceOperand);
        GraphQueryQualification.EnsureExecutable(
            Qualify<TGraphKey, TNodeKey, TEdgeKey>(
                request.Binding,
                request.HostChange is null
                    ? GraphEdgeMutationOperation.Remove
                    : GraphEdgeMutationOperation.RemoveUsingHost));

        return GraphOperationDiagnostics.RunAsync(
            GraphTelemetryOperation.EdgeRemove,
            ProviderName,
            (Executor: this, Request: request),
            static (state, operationCancellationToken) =>
                state.Executor.ExecuteRemoveCoreAsync(state.Request, operationCancellationToken),
            null,
            cancellationToken);
    }

    /// <summary>Inspects declarations; the native terminal rechecks current host and store prerequisites.</summary>
    protected abstract GraphSupport QualifyCore<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    /// <summary>Owns the real native execution scope, atomic maintenance and completed failure boundary.</summary>
    protected abstract Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    /// <summary>Evaluates typed claims once per native attempt without implicit data replacement.</summary>
    protected abstract Task<GraphEdgeAddReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteAddCoreAsync<TGraphKey, TNodeKey, TEdgeKey, TData>(
            GraphEdgeDataAddRequest<TGraphKey, TNodeKey, TEdgeKey, TData> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    /// <summary>Rechecks graph participation and supplied provenance even for an already absent logical edge.</summary>
    protected abstract Task<GraphEdgeRemoveReceipt<TGraphKey, TNodeKey, TEdgeKey>>
        ExecuteRemoveCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            GraphEdgeRemoveRequest<TGraphKey, TNodeKey, TEdgeKey> request,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull;

    internal static GraphSupport Inspect<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphEdgeMutationOperation operation,
        string? dataName = null,
        Type? dataType = null
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var executor = binding.FindExecutor();

        return executor is not null
            ? executor.Qualify<TGraphKey, TNodeKey, TEdgeKey>(binding, operation, dataName, dataType)
            : GraphQueryQualification.Combine(
                InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(binding, operation, dataName, dataType),
                new GraphSupport(
                    GraphSupportStatus.Unsupported,
                    [new GraphSupportRequirement("MutationExecutorRequired")]));
    }

    private static void PrepareAdd<TGraphKey, TNodeKey, TEdgeKey>(
        GraphEdgeAddRequest<TGraphKey, TNodeKey, TEdgeKey> request,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        ArgumentNullException.ThrowIfNull(request);
        cancellationToken.ThrowIfCancellationRequested();

        // WHY: One terminal check protects direct internal requests and no-ops without reparsing
        // connection configuration at every immutable fluent derivation or metadata inquiry.
        request.Binding.HostBinding.ValidateReferenceAddress();
        ArgumentNullException.ThrowIfNull(request.Key);
        request.Binding.RequireCompatible(request.ReferenceOperand);
        _ = request.Binding.ResolveKind(request.Structure);
    }

    internal static GraphSupport InspectCommon<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphEdgeMutationOperation operation,
        string? dataName,
        Type? dataType,
        bool explicitTemporalOperation = false
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();

        if (operation is not (GraphEdgeMutationOperation.Ensure
            or GraphEdgeMutationOperation.Remove
            or GraphEdgeMutationOperation.RemoveUsingHost
            or GraphEdgeMutationOperation.ReplaceWithNamed
            or GraphEdgeMutationOperation.ReplaceWithNew))
        {
            throw new ArgumentOutOfRangeException(nameof(operation));
        }

        var descriptor = binding.Descriptor;
        List<GraphSupportRequirement> requirements = [];

        if (descriptor.GraphKeyType != typeof(TGraphKey)
            || descriptor.NodeKeyType != typeof(TNodeKey)
            || descriptor.EdgeKeyType != typeof(TEdgeKey))
        {
            requirements.Add(new GraphSupportRequirement("MutationKeyTypesRequired"));
        }

        if (operation is GraphEdgeMutationOperation.ReplaceWithNamed or GraphEdgeMutationOperation.ReplaceWithNew
            && !descriptor.IsMultigraph)
        {
            requirements.Add(new GraphSupportRequirement("IndependentMultigraphEdgeRequired"));
        }

        if (binding.Restricted)
        {
            requirements.Add(new GraphSupportRequirement("UnrestrictedMutationScopeRequired"));
        }

        var temporal = descriptor.TimePolicy is not null
            || descriptor.Sources.Any(source =>
                source.Kind is GraphSourceKind.Window or GraphSourceKind.Recurrence or GraphSourceKind.DurationSection
                || source.Roles.Any(role => role.Kind is GraphRoleKind.ValidityStart
                    or GraphRoleKind.ValidityEnd
                    or GraphRoleKind.ValidityPresence
                    or GraphRoleKind.RecurrenceRead
                    or GraphRoleKind.DurationRead
                    or GraphRoleKind.DurationConstant));

        if (!explicitTemporalOperation
            && binding is { ExplicitStructural: false, AsOfUtc: null }
            && temporal)
        {
            requirements.Add(new GraphSupportRequirement("ExplicitStructuralViewRequired"));
        }

        if (dataName is null != dataType is null
            || (operation is GraphEdgeMutationOperation.Remove or GraphEdgeMutationOperation.RemoveUsingHost
                && dataName is not null))
        {
            throw new ArgumentException("A data claim requires a complete typed role on an ensure operation.");
        }

        if (dataName is not null
            && descriptor.Sources.All(source => !(source.Kind is GraphSourceKind.Edge
                && source.Roles.Any(role => role.Kind is GraphRoleKind.DataAssignment
                    && string.Equals(role.Name, dataName, StringComparison.Ordinal)
                    && role.ValueType == dataType))))
        {
            requirements.Add(new GraphSupportRequirement("MappedEdgeDataRequired"));
        }

        // WHY: Insertion ownership and required creation values depend on the actual presence outcome.
        // No-data presence must not fail because a hypothetical insert has ambiguous or missing inputs.
        return requirements.Count == 0
            ? GraphSupport.Supported
            : new GraphSupport(GraphSupportStatus.Unsupported, requirements);
    }
}
