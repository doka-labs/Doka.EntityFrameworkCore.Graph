namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Coordinates protected derived inspection, preview and rebuild through the shared native boundary.</summary>
internal static partial class MySqlGraphAdjacencyRebuild
{
    internal const GraphValidationAreas RebuildAreas = GraphValidationAreas.Structure
        | GraphValidationAreas.ConfiguredDerivedStructures;

    internal static GraphSupport InspectSupport<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphMaintenanceOperation operation
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        binding.Validate();
        var requirements = new List<GraphSupportRequirement>();

        if (binding.Restricted)
        {
            requirements.Add(new GraphSupportRequirement("UnrestrictedMaintenanceScopeRequired"));
        }

        if (binding is { ExplicitStructural: false, Descriptor.TimePolicy: not null })
        {
            requirements.Add(new GraphSupportRequirement("ExplicitStructuralViewRequired"));
        }

        if (binding.Descriptor.GraphKeyType != typeof(TGraphKey)
            || binding.Descriptor.NodeKeyType != typeof(TNodeKey)
            || binding.Descriptor.EdgeKeyType != typeof(TEdgeKey))
        {
            requirements.Add(new GraphSupportRequirement("MaintenanceKeyTypesRequired"));
        }

        if (operation is GraphMaintenanceOperation.PlanOnlineRebuild
            && binding.Descriptor.Adjacency?.Declaration.OnlineRebuild is not true)
        {
            requirements.Add(new GraphSupportRequirement("QualifiedOnlineRebuildProtocolRequired"));
        }

        // WHY: InspectSupport appends binding.Descriptor.Sources entries directly in their existing traversal order.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < binding.Descriptor.Sources.Count; index++)
        {
            var source = binding.Descriptor.Sources[index];

            if (source.Kind is GraphSourceKind.Instance
                or GraphSourceKind.Node
                or GraphSourceKind.HostNode
                or GraphSourceKind.Edge)
            {
                try
                {
                    _ = MySqlGraphWriterSourceQuery.InspectShape(binding.HostBinding, source);
                }
                catch (GraphQueryException failure) when (failure.Reason is
                    GraphQueryFailureReason.UnsupportedCombination or GraphQueryFailureReason.QualificationUndetermined)
                {
                    requirements.Add(new GraphSupportRequirement("QualifiedMaintenanceSourceBasisRequired"));

                    break;
                }
            }
        }

        return requirements.Count == 0
            ? new GraphSupport(
                GraphSupportStatus.Conditional,
                [new GraphSupportRequirement("CompatibleProtectedHostTransactionRequired")])
            : new GraphSupport(GraphSupportStatus.Unsupported, requirements);
    }

    internal static Task<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ValidateAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new ValidationUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            options,
            cancellationToken),
        cancellationToken);

    internal static Task<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> PlanRebuildAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        GraphRebuildMode mode,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new PreviewUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            mode,
            cancellationToken),
        cancellationToken);

    internal static Task<GraphRebuildReceipt<TGraphKey>> RebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull => MySqlGraphMutationBoundaryRunner.RunAsync(
        new RebuildUnit<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            cancellationToken),
        cancellationToken);

    /// <summary>Rebuilds within an existing operation without opening another frame or publishing a failure.</summary>
    internal static async ValueTask BuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope acquisition,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var protection = acquisition.Protection;
        var target = protection.GenerationState.TargetGeneration
            ?? throw Invalid("The rebuild acquisition has no actual owned target.");

        acquisition.RequireRebuildGeneration(target);

        // WHY: Every compatible retained generation remains a required writer/reader relation.
        // A valid new active generation cannot leave an older required generation damaged.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            var generation = protection.GenerationState.Generations[index];
            await ClearAsync(acquisition, generation, cancellationToken)
                .ConfigureAwait(false);

            await PopulateNodesAsync(acquisition, generation, cancellationToken)
                .ConfigureAwait(false);

            await PopulateOriginalsAsync(acquisition, generation, cancellationToken)
                .ConfigureAwait(false);
        }

        using var inspection = await MySqlGraphAdjacencyValidation
            .ValidateRebuildAsync<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                acquisition,
                cancellationToken)
            .ConfigureAwait(false);

        inspection.RequireCandidate(acquisition);
        await acquisition
            .RecheckInstanceAsync(cancellationToken)
            .ConfigureAwait(false);

        inspection.ClaimCandidate(acquisition);
        await PublishAsync(acquisition, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask ClearAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        scope.RequireRebuildGeneration(generation);
        await MySqlGraphAdjacencyStore
            .ClearGenerationRowsAsync(scope.Protection, generation, cancellationToken)
            .ConfigureAwait(false);
    }

    private static async ValueTask PopulateNodesAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;

        if (protection.Descriptor.Adjacency!.Tables.All(table => !(table.Role is GraphAdjacencyTableRole.CompactNode)))
        {
            return;
        }

        // WHY: PopulateNodesAsync walks protection.Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = protection.Descriptor.Sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Node or GraphSourceKind.HostNode))
            {
                continue;
            }

            using var current = scope.OpenSource(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(MySqlGraphAdjacencyValidation.BatchSize, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                for (var row = 0; row < page.Count; row++)
                {
                    await MySqlGraphCompactReferences
                        .ResolveRebuildNodeAsync(
                            scope,
                            generation,
                            page,
                            page[row],
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private static async ValueTask PopulateOriginalsAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        ulong generation,
        CancellationToken cancellationToken
    )
    {
        if (await MySqlGraphSetPopulation
            .TryPopulateAsync(scope, generation, cancellationToken)
            .ConfigureAwait(false))
        {
            return;
        }

        var protection = scope.Protection;

        // WHY: PopulateOriginalsAsync walks protection.Descriptor.Sources in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < protection.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = protection.Descriptor.Sources[sourceIndex];

            if (source.Kind is not GraphSourceKind.Edge)
            {
                continue;
            }

            using var current = scope.OpenSource(source);

            while (true)
            {
                using var page = await current
                    .ReadAsync(MySqlGraphAdjacencyValidation.BatchSize, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                for (var row = 0; row < page.Count; row++)
                {
                    await MySqlGraphAdjacencyStore
                        .PutRebuildOriginalAsync(
                            scope,
                            generation,
                            page,
                            page[row],
                            cancellationToken)
                        .ConfigureAwait(false);
                }
            }
        }
    }

    private static async ValueTask PublishAsync(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        CancellationToken cancellationToken
    )
    {
        var protection = scope.Protection;
        var target = protection.GenerationState.TargetGeneration
            ?? throw Invalid("The checked rebuild lost its actual owned target.");

        var generations = protection.Table(GraphAdjacencyTableRole.Generation);

        // WHY: PublishAsync walks protection.GenerationState.Generations in stored order, completing each native
        // operation before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.GenerationState.Generations.Count; index++)
        {
            var identity = protection.ScopeValues(generations);
            identity.Add(generations.Property("Generation"), protection.GenerationState.Generations[index]);
            identity.Add(generations.Property("ShapeFormat"), scope.ShapeFormat);
            identity.Add(generations.Property("ShapeDigest"), scope.ShapeDigest.ToArray());
            identity.Add(generations.Property("ShapeDocument"), scope.ShapeDocument.ToArray());
            var observed =
                scope.ObservedGenerations.Single(row =>
                    row.Generation == protection.GenerationState.Generations[index]);

            identity.Add(generations.Property("CoverageValidated"), observed.Coverage);
            var parameters = new List<MySqlGraphParameter>();

            if (observed.Coverage == 1)
            {
                await RequireExactTupleAsync(protection, generations, identity, parameters, cancellationToken)
                    .ConfigureAwait(false);

                continue;
            }

            var assignments = generations.Assign(
                new Dictionary<IProperty, object?>
                {
                    [generations.Property("CoverageValidated")] = (byte)1,
                },
                parameters);

            var predicate = generations.Match(identity, parameters);
            protection.BeforeEffect();
            var affected = await MySqlGraphCommand
                .ExecuteAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    $$"""UPDATE {{generations.Address}} SET {{assignments}} WHERE {{predicate}}""",
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            // WHY: Only an actual coverage transition is updated. Retained coverage1 is read
            // back separately, so affected-row reporting options cannot turn it into false absence.
            if (affected != 1)
            {
                throw Invalid("The checked retained generation lost its exact full-shape publication address.");
            }

            // WHY: A reported affected count is not the final coverage witness. Check the actual
            // complete new tuple before it can participate in active publication.
            identity[generations.Property("CoverageValidated")] = (byte)1;
            await RequireExactTupleAsync(protection, generations, identity, [], cancellationToken)
                .ConfigureAwait(false);
        }

        var header = protection.Table(GraphAdjacencyTableRole.Scope);
        var expected = Snapshot(scope.Header.BeforeValues);
        expected[header.Property("TargetGeneration")] = target;
        expected[header.Property("TargetShape")] = scope.ShapeDigest.ToArray();
        var headerParameters = new List<MySqlGraphParameter>();
        var online = protection.Descriptor.Adjacency!.Declaration.OnlineRebuild;
        var capturing = online && protection.GenerationState.IsPartialOnlineGeneration(target);
        var publishedValues = GraphAdjacencyMaintenance.ActivePublication(
            new MySqlGraphAdjacencyColumns(header),
            target,
            scope.ShapeDigest.ToArray(),
            capturing);

        if (online && !capturing)
        {
            for (var index = GraphAdjacencyMaintenance.ScopeFenceCount(false);
                index < GraphAdjacencyMaintenance.ScopeFenceCount(true);
                index++)
            {
                var property = header.Property(GraphAdjacencyMaintenance.ScopeFence(index));
                expected[property] = null;
                publishedValues.Add(property, null);
            }
        }

        var set = header.Assign(publishedValues, headerParameters);

        // Allocation advanced this exact counter once after the old header snapshot.
        var nextProperty = header.Property("NextGeneration");
        expected[nextProperty] = checked(target + 1);
        var where = header.Match(expected, headerParameters);
        await scope
            .RecheckInstanceAsync(cancellationToken)
            .ConfigureAwait(false);

        protection.BeforeEffect();
        var published = await MySqlGraphCommand
            .ExecuteAsync(
                protection.Frame.Lease,
                protection.Frame.Execution,
                $$"""UPDATE {{header.Address}} SET {{set}} WHERE {{where}}""",
                headerParameters,
                cancellationToken)
            .ConfigureAwait(false);

        if (published != 1)
        {
            throw Invalid("The checked rebuild no longer owns the exact target and old active publication tuple.");
        }

        foreach (var (property, value) in publishedValues)
        {
            expected[property] = value;
        }

        await RequireExactTupleAsync(protection, header, expected, [], cancellationToken)
            .ConfigureAwait(false);

        scope.MarkPublished();
    }

    private static async ValueTask RequireExactTupleAsync(
        MySqlGraphWriteProtection protection,
        MySqlGraphMutationTable table,
        IReadOnlyDictionary<IProperty, object?> identity,
        List<MySqlGraphParameter> parameters,
        CancellationToken cancellationToken
    )
    {
        RelationalDataReader? reader = null;
        Exception? failure = null;

        try
        {
            var sql = $$"""
                SELECT COUNT(*) FROM {{table.Address}} WHERE {{table.Match(identity, parameters)}}
                 LOCK IN SHARE MODE
                """;

            reader = await MySqlGraphCommand
                .ReadAsync(
                    protection.Frame.Lease,
                    protection.Frame.Execution,
                    sql,
                    parameters,
                    cancellationToken)
                .ConfigureAwait(false);

            if (!await reader
                    .DbDataReader
                    .ReadAsync(cancellationToken)
                    .ConfigureAwait(false)
                || reader.DbDataReader.GetInt64(0) != 1)
            {
                throw Invalid("The checked metadata publication lost its exact complete native tuple.");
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

    private static Dictionary<IProperty, object?> Snapshot(
        IReadOnlyDictionary<IProperty, object?> values
    )
    {
        var result = new Dictionary<IProperty, object?>(values.Count);

        foreach (var (property, value) in values)
        {
            result.Add(
                property,
                property
                    .GetKeyValueComparer()
                    .Snapshot(value));
        }

        return result;
    }

    private static async ValueTask RequireDeclaredColumnsAsync(
        MySqlGraphMutationScope scope,
        GraphBinding binding,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        CancellationToken cancellationToken
    )
    {
        var requirements = new List<(IProperty Property, GraphNativePropertyFacts Facts)>();
        var addresses = new List<MySqlGraphNativeColumnFacts.Address>();
        var positions = new Dictionary<MySqlGraphNativeColumnFacts.Address, int>();
        var requiredPositions = new List<int>();
        var selected = new HashSet<IProperty>();

        // WHY: Collect declared source columns before reading the native inventory for rebuild qualification.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
        {
            var source = binding.Descriptor.Sources[sourceIndex];

            if (source.Kind is not (GraphSourceKind.Instance
                    or GraphSourceKind.Node
                    or GraphSourceKind.HostNode
                    or GraphSourceKind.Edge)
                && !requiredSources.Contains(source))
            {
                continue;
            }

            var properties = MySqlGraphWriteProtection
                .MaintenanceScope
                .RequiredProperties(source)
                .Concat(MySqlGraphSourceQuery.Locator(source))
                .Concat(
                    requiredSources.Contains(source)
                        ? source
                            .Roles
                            .SelectMany(role => role.Properties)
                            .Select(property => property.Metadata)
                        : []);

            foreach (var property in properties)
            {
                Add(property);
            }
        }

        if (binding.Descriptor.Adjacency is { } adjacency)
        {
            // WHY: RequireDeclaredColumnsAsync checks adjacency.Tables in stored order and stops at the first invalid
            // coordinate.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var roleIndex = 0; roleIndex < adjacency.Tables.Count; roleIndex++)
            {
                var metadata = binding.Context.Model.FindEntityType(adjacency.Tables[roleIndex].EntityName)
                    ?? throw Invalid("An actual derived role is absent from its captured model.");

                foreach (var property in metadata.GetProperties())
                {
                    Add(property);
                }
            }
        }

        var columns = await MySqlGraphNativeColumnFacts
            .ReadAsync(scope, addresses, cancellationToken)
            .ConfigureAwait(false);

        // WHY: RequireDeclaredColumnsAsync checks requirements in stored order and stops at the first invalid
        // coordinate.
        // ReSharper disable once LoopCanBeConvertedToQuery
        for (var index = 0; index < requirements.Count; index++)
        {
            var requirement = requirements[index];

            if (!MySqlGraphNativeColumnFacts.MatchesDeclaredColumn(
                columns[requiredPositions[index]],
                requirement.Property,
                requirement.Facts))
            {
                throw new GraphQueryException(
                    GraphQueryFailureReason.UnsupportedCombination,
                    "A consumed maintenance column differs from its own declared native representation.");
            }
        }

        void Add(
            IProperty property
        )
        {
            if (!selected.Add(property))
            {
                return;
            }

            var entity = (IEntityType)property.DeclaringType;
            var store = StoreObjectIdentifier.Table(entity.GetTableName()!, entity.GetSchema());
            var column = property.GetColumnName(store)
                ?? throw Invalid("A consumed maintenance property lost its actual column mapping.");

            var facts = binding.Descriptor.NativeFacts?.Properties.SingleOrDefault(candidate =>
                    candidate.EntityName == entity.Name
                    && candidate.PropertyName == property.Name
                    && candidate.TableName == store.Name
                    && candidate.Schema == store.Schema
                    && candidate.ColumnName == column)
                ?? throw Invalid("A consumed maintenance column has no captured native declaration.");

            var address = new MySqlGraphNativeColumnFacts.Address(store.Schema, store.Name, column);

            if (!positions.TryGetValue(address, out var position))
            {
                position = addresses.Count;
                positions.Add(address, position);
                addresses.Add(address);
            }

            requiredPositions.Add(position);
            requirements.Add((property, facts));
        }
    }

    private static GraphDerivedStructure[] Targets(
        GraphModelDescriptor descriptor
    ) => descriptor.Adjacency is null
        ? []
        : [new GraphDerivedStructure("Adjacency")];

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);

    private abstract class Unit<TGraphKey, T> : IMySqlGraphMutationUnit<T>
        where TGraphKey : notnull
    {
        protected readonly GraphMutationBinding<TGraphKey> Request;
        protected MySqlGraphWriteProtection.MaintenanceScope? Acquisition;
        private MySqlGraphWriteProtection.GenerationProtection.HeaderObservation? _before;
        private MySqlGraphMutationBoundary? _boundary;
        private MySqlGraphMutationTable? _header;
        private Dictionary<IProperty, object?>? _headerIdentity;
        private MySqlGraphWriteProtection? _protection;
        private MySqlGraphRuntimeFacts? _runtime;

        protected Unit(
            GraphMutationBinding<TGraphKey> request,
            GraphExecutionScope? execution,
            CancellationToken cancellationToken
        )
        {
            Request = request;
            Execution = execution ?? new GraphExecutionScope(request.Options, cancellationToken);
        }

        protected MySqlGraphNativeProofGuard? SourceGuard { get; private set; }

        protected IReadOnlyList<GraphPrivateProofSchema.Binding>? PrivateStorage { get; private set; }

        public GraphBinding Binding => Request.HostBinding;
        public GraphExecutionScope Execution { get; }

        public abstract ValueTask<T> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        );

        public ValueTask QuiesceAsync(
            Exception? primary
        ) => Acquisition?.QuiesceObservedAsync() ?? ValueTask.CompletedTask;

        public async ValueTask<MySqlGraphMutationReconciliation> ReconcileRollbackAsync(
            MySqlGraphMutationScope scope,
            MySqlGraphMutationBoundary boundary,
            MySqlGraphMutationWitness witness,
            CancellationToken cleanupCancellationToken
        )
        {
            witness.RequireFor(scope);

            if (_runtime is { } runtime
                && MySqlGraphMutationBoundaryRunner.IsQualifiedNativeHostAbort(scope, boundary, witness, runtime))
            {
                return MySqlGraphMutationReconciliation.NativeHostAborted;
            }

            var proof = SourceGuard is null
                ? MySqlGraphMutationReconciliation.NoTouchedState
                : await SourceGuard
                    .ReconcileRollbackAsync(scope, boundary, witness, cleanupCancellationToken)
                    .ConfigureAwait(false);

            if (!witness.Active
                || witness.AddressFailure is not null
                || Acquisition is null
                || proof is MySqlGraphMutationReconciliation.Unverified)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            if (!boundary.EffectsMayHaveDispatched)
            {
                return MySqlGraphMutationReconciliation.NoTouchedState;
            }

            if (!boundary.HasQualifiedRollbackMarker
                || !boundary.MarkerRolledBack
                || !boundary.MarkerReleased
                || boundary.CleanupFailures.Count != 0
                || _header is null
                || _headerIdentity is null
                || _before is null)
            {
                return MySqlGraphMutationReconciliation.Unverified;
            }

            var parameters = new List<MySqlGraphParameter>();
            var values = _before.CreatedHere
                ? _headerIdentity
                : Snapshot(_before.BeforeValues);

            var sql = $$"""
                SELECT COUNT(*) FROM {{_header.Address}} WHERE {{_header.Match(values, parameters)}}
                """;

            RelationalDataReader? reader = null;
            Exception? failure = null;
            var matched = -1L;

            try
            {
                reader = await MySqlGraphCommand
                    .ReadCleanupAsync(scope.Lease, sql, parameters, cleanupCancellationToken)
                    .ConfigureAwait(false);

                if (!await reader
                    .DbDataReader
                    .ReadAsync(cleanupCancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("The cleanup header observation returned no native evidence.");
                }

                matched = reader.DbDataReader.GetInt64(0);

                if (await reader
                    .DbDataReader
                    .ReadAsync(cleanupCancellationToken)
                    .ConfigureAwait(false))
                {
                    throw Invalid("The cleanup header observation returned ambiguous native evidence.");
                }
            }
            catch (Exception primary)
            {
                failure = primary;
            }

            failure = await MySqlGraphMutationCleanup
                .DisposeAsync(boundary, reader, failure)
                .ConfigureAwait(false);

            GraphReadCleanup.Throw(failure);
            _ = (_protection ?? throw Invalid("The actual maintenance protection is unavailable."))
                .ReconcileRollback();

            return matched
                == (_before.CreatedHere
                    ? 0
                    : 1)
                    ? MySqlGraphMutationReconciliation.ProtectedPrefixRestored
                    : MySqlGraphMutationReconciliation.Unverified;
        }

        public void Complete(
            MySqlGraphMutationScope scope
        ) => SourceGuard?.Complete(scope);

        public ValueTask DisposeAsync()
        {
            var acquisition = Acquisition;
            Acquisition = null;
            var proofs = SourceGuard;
            SourceGuard = null;
            var failure = GraphReadCleanup.Capture(proofs, null);
            var cleanup = GraphReadCleanup.Capture(acquisition, null);

            if (cleanup is not null)
            {
                failure = _boundary is { } boundary
                    ? MySqlGraphMutationCleanup.Append(boundary, failure, cleanup)
                    : GraphReadCleanup.Combine(failure, cleanup);
            }

            GraphReadCleanup.Throw(failure);

            return ValueTask.CompletedTask;
        }

        protected async ValueTask<IReadOnlyList<GraphSourceDescriptor>> PrepareAsync(
            MySqlGraphMutationScope scope,
            GraphValidationAreas areas,
            CancellationToken cancellationToken
        )
        {
            _boundary = scope.Boundary;
            _runtime = await scope
                .GetRuntimeFactsAsync(cancellationToken)
                .ConfigureAwait(false);

            var values = (areas & GraphValidationAreas.ConfiguredValues) != 0
                ? MySqlGraphFeatureSource.RequiredSources(Binding.Descriptor)
                : Array.Empty<GraphSourceDescriptor>();

            var proofs = (areas & GraphValidationAreas.VersionProofs) != 0
                ? GraphPrivateProofSchema.RequiredSources(Binding.Descriptor)
                : Array.Empty<GraphSourceDescriptor>();

            var required = true switch
            {
                _ when values.Count == 0 => proofs,
                _ when proofs.Count == 0 => values,
                _ => Binding
                    .Descriptor
                    .Sources
                    .Where(source => values.Contains(source) || proofs.Contains(source))
                    .ToArray(),
            };

            if ((areas & GraphValidationAreas.VersionProofs) != 0)
            {
                List<GraphPrivateProofSchema.Binding>? storage = null;

                // WHY: PrepareAsync appends Binding.Descriptor.Sources entries directly in their existing traversal
                // order.
                // ReSharper disable once ForCanBeConvertedToForeach
                for (var index = 0; index < Binding.Descriptor.Sources.Count; index++)
                {
                    var source = Binding.Descriptor.Sources[index];

                    if (source.PrivateProofs is not null)
                    {
                        (storage ??= []).Add(GraphPrivateProofSchema.Bind(Binding.Descriptor, source));
                    }
                }

                if (Binding.Descriptor.PrivateInstanceProofs is not null)
                {
                    (storage ??= []).Add(GraphPrivateProofSchema.Bind(Binding.Descriptor, null));
                }

                PrivateStorage = storage;
            }

            await RequireDeclaredColumnsAsync(scope, Binding, required, cancellationToken)
                .ConfigureAwait(false);

            if (Binding.Descriptor.HostReadProofs.Count != 0)
            {
                var requests =
                    new MySqlGraphHostDomainProtection.DomainRequest[Binding.Descriptor.HostReadProofs.Count];

                for (var index = 0; index < requests.Length; index++)
                {
                    requests[index] = new MySqlGraphHostDomainProtection.DomainRequest(
                        Binding,
                        Binding.Descriptor.HostReadProofs[index],
                        Request.Graph.Key,
                        []);
                }

                SourceGuard = new MySqlGraphNativeProofGuard(scope);
                await SourceGuard
                    .ProtectAsync(requests, cancellationToken)
                    .ConfigureAwait(false);
            }

            return required;
        }

        protected async ValueTask FinishSourcesAsync(
            CancellationToken cancellationToken
        )
        {
            if (Acquisition is { } acquisition)
            {
                await acquisition
                    .ObserveCreatedRelationsAsync(cancellationToken)
                    .ConfigureAwait(false);
            }

            if (SourceGuard is not null)
            {
                // WHY: Derived target writes do not mutate Host participation. Keep all original
                // before-pages admissible until every requested pass and candidate scan has ended.
                SourceGuard.SealSourceBefore();
                await SourceGuard
                    .VerifyUnchangedAsync(cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        protected void RememberAcquisition(
            MySqlGraphWriteProtection.MaintenanceScope acquisition
        )
        {
            Acquisition = acquisition;
            _protection = acquisition.Protection;

            if (Request.Descriptor.Adjacency is not null)
            {
                _header = acquisition.Protection.Table(GraphAdjacencyTableRole.Scope);
                _headerIdentity = acquisition.Protection.ScopeValues(_header);
                _before = acquisition.Header;
            }
        }
    }

    private sealed class ValidationUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphValidationOptions _options;

        internal ValidationUnit(
            GraphMutationBinding<TGraphKey> binding,
            GraphValidationOptions options,
            CancellationToken cancellationToken
        ) : base(binding, execution: null, cancellationToken: cancellationToken)
        {
            _options = options;
        }

        public override async ValueTask<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var required = await PrepareAsync(scope, _options.Areas, cancellationToken)
                .ConfigureAwait(false);

            var acquisition = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    Request.Graph.Key,
                    required,
                    SourceGuard,
                    cancellationToken,
                    PrivateStorage)
                .ConfigureAwait(false);

            RememberAcquisition(acquisition);
            using var inspection = await MySqlGraphAdjacencyValidation
                .InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    Request,
                    acquisition,
                    _options,
                    cancellationToken)
                .ConfigureAwait(false);

            await FinishSourcesAsync(cancellationToken)
                .ConfigureAwait(false);

            return inspection.Report;
        }
    }

    private sealed class PreviewUnit<TGraphKey, TNodeKey, TEdgeKey>
        : Unit<TGraphKey, GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        private readonly GraphRebuildMode _mode;

        internal PreviewUnit(
            GraphMutationBinding<TGraphKey> binding,
            GraphRebuildMode mode,
            CancellationToken cancellationToken
        ) : base(binding, execution: null, cancellationToken: cancellationToken)
        {
            _mode = mode;
        }

        public override async ValueTask<GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var required = await PrepareAsync(scope, RebuildAreas, cancellationToken)
                .ConfigureAwait(false);

            var acquisition = await MySqlGraphWriteProtection
                .InspectAsync(
                    scope,
                    Binding,
                    Request.Graph.Key,
                    required,
                    SourceGuard,
                    cancellationToken,
                    PrivateStorage)
                .ConfigureAwait(false);

            RememberAcquisition(acquisition);
            var validationOptions = new GraphValidationOptions { Areas = RebuildAreas };
            using var inspection = await MySqlGraphAdjacencyValidation
                .InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
                    Request,
                    acquisition,
                    validationOptions,
                    cancellationToken)
                .ConfigureAwait(false);

            await FinishSourcesAsync(cancellationToken)
                .ConfigureAwait(false);

            var report = inspection.Report;
            var online = _mode is GraphRebuildMode.Online;
            var blockers = report
                .Findings
                .Where(finding => online
                    || finding.Code is not GraphValidationCode.DerivedState)
                .ToList();

            var blocked = report
                .FindingCounts
                .Where(count => online
                    || count.Code is not GraphValidationCode.DerivedState)
                .Sum(count => count.Count.Value ?? 0);

            if (online && acquisition.Header.Exists)
            {
                var ownership = await acquisition
                    .Protection
                    .GenerationState
                    .ObserveOnlineAsync(null, cancellationToken)
                    .ConfigureAwait(false);

                if (!ownership.IsCoherent
                    || ownership.Recovery is not GraphRecoveryRequirement.NotRequired)
                {
                    blocked = checked(blocked + 1);

                    if (blockers.Count < validationOptions.MaximumFindings)
                    {
                        blockers.Add(
                            new GraphValidationIssue<TGraphKey, TNodeKey, TEdgeKey>(
                                GraphValidationCode.HostPrerequisite,
                                new GraphIssueTarget<TGraphKey, TNodeKey, TEdgeKey>.Instance(Request.Graph),
                                "Recover the existing online ownership before preparing another replacement."));
                    }
                }
            }

            return new GraphRebuildPlan<TGraphKey, TNodeKey, TEdgeKey>(
                Request.Graph,
                _mode,
                report.Observation,
                Targets(Request.Descriptor),
                true switch
                {
                    _ when Request.Descriptor.Adjacency is null => GraphRebuildReadiness.NoConfiguredTargets,
                    _ when blocked != 0 => GraphRebuildReadiness.Blocked,
                    _ => GraphRebuildReadiness.Ready,
                },
                blockers,
                blocked,
                GraphCount.Unknown,
                GraphCount.Unknown,
                GraphCount.Unknown);
        }
    }

    private sealed class RebuildUnit<TGraphKey, TNodeKey, TEdgeKey> : Unit<TGraphKey, GraphRebuildReceipt<TGraphKey>>
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        internal RebuildUnit(
            GraphMutationBinding<TGraphKey> binding,
            CancellationToken cancellationToken
        )
            : base(binding, execution: null, cancellationToken: cancellationToken) { }

        public override async ValueTask<GraphRebuildReceipt<TGraphKey>> ExecuteAsync(
            MySqlGraphMutationScope scope,
            CancellationToken cancellationToken
        )
        {
            var required = await PrepareAsync(scope, RebuildAreas, cancellationToken)
                .ConfigureAwait(false);

            if (Request.Descriptor.Adjacency is null)
            {
                RememberAcquisition(
                    await MySqlGraphWriteProtection
                        .InspectAsync(
                            scope,
                            Binding,
                            Request.Graph.Key,
                            required,
                            SourceGuard,
                            cancellationToken,
                            PrivateStorage)
                        .ConfigureAwait(false));

                await FinishSourcesAsync(cancellationToken)
                    .ConfigureAwait(false);

                return new GraphRebuildReceipt<TGraphKey>(Request.Graph, GraphRebuildMode.WritePaused, []);
            }

            var acquisition = await MySqlGraphWriteProtection
                .AcquireRebuildAsync(
                    scope,
                    Binding,
                    Request.Graph.Key,
                    required,
                    SourceGuard,
                    cancellationToken,
                    PrivateStorage)
                .ConfigureAwait(false);

            RememberAcquisition(acquisition);
            await BuildAsync<TGraphKey, TNodeKey, TEdgeKey>(Request, acquisition, cancellationToken)
                .ConfigureAwait(false);

            await FinishSourcesAsync(cancellationToken)
                .ConfigureAwait(false);

            return new GraphRebuildReceipt<TGraphKey>(
                Request.Graph,
                GraphRebuildMode.WritePaused,
                Targets(Request.Descriptor));
        }
    }
}
