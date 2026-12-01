namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Checks both directions of actual derived data under one complete native maintenance acquisition.</summary>
internal static partial class MySqlGraphAdjacencyValidation
{
    internal const int BatchSize = 64;

    /// <summary>Inspects current participating sources and every selected stored role without Graph DML.</summary>
    internal static async ValueTask<Inspection<TGraphKey, TNodeKey, TEdgeKey>> InspectAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphValidationOptions options,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        return await InspectCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
                binding,
                scope,
                options,
                false,
                cancellationToken)
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Validates the actual rebuilding acquisition's repaired generations before coverage publication.
    /// </summary>
    internal static ValueTask<Inspection<TGraphKey, TNodeKey, TEdgeKey>> ValidateRebuildAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope scope,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        scope.RequireRebuildGeneration(
            scope.Protection.GenerationState.TargetGeneration
            ?? throw Invalid("The rebuild lost its owned target."));

        return InspectCoreAsync<TGraphKey, TNodeKey, TEdgeKey>(
            binding,
            scope,
            new GraphValidationOptions { Areas = MySqlGraphAdjacencyRebuild.RebuildAreas },
            true,
            cancellationToken);
    }

    // WHY: Longer than the 100-line guide value. Only synchronous steps are extracted; moving an await into its own
    // async helper would allocate that helper's state machine on every suspending call.
    private static async ValueTask<Inspection<TGraphKey, TNodeKey, TEdgeKey>> InspectCoreAsync<
        TGraphKey, TNodeKey, TEdgeKey>(
        GraphMutationBinding<TGraphKey> binding,
        MySqlGraphWriteProtection.MaintenanceScope scope,
        GraphValidationOptions options,
        bool rebuilding,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        options.Validate();
        var collector = new Collector<TGraphKey, TNodeKey, TEdgeKey>(
            binding.Graph,
            options,
            scope.Protection.Frame.Execution);

        try
        {
            var validated = (GraphValidationAreas)0;
            var setPopulation = MySqlGraphSetPopulation.TryCreate(scope);

            if ((options.Areas & GraphValidationAreas.Structure) != 0)
            {
                if (setPopulation is null
                    || !await MySqlGraphSetPopulation
                        .StructureAsync(
                            scope,
                            setPopulation,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    await InspectAuthoritativeStructureAsync(scope, collector, cancellationToken)
                        .ConfigureAwait(false);
                }

                validated |= GraphValidationAreas.Structure;
            }

            if ((options.Areas & GraphValidationAreas.ConfiguredValues) != 0)
            {
                if (scope.Protection.Descriptor.Sources.Any(MySqlGraphFeatureSource.HasValues))
                {
                    await MySqlGraphConfiguredValueValidation
                        .InspectAsync(scope, collector, cancellationToken)
                        .ConfigureAwait(false);
                }

                validated |= GraphValidationAreas.ConfiguredValues;
            }

            if ((options.Areas & GraphValidationAreas.VersionProofs) != 0)
            {
                await MySqlGraphConfiguredProofValidation
                    .InspectAsync(scope, collector, cancellationToken)
                    .ConfigureAwait(false);

                await scope
                    .ValidateCapturedProofsAsync(cancellationToken)
                    .ConfigureAwait(false);

                validated |= GraphValidationAreas.VersionProofs;
            }

            var descriptor = scope.Protection.Descriptor;

            if (descriptor.Adjacency is null
                || (options.Areas & GraphValidationAreas.ConfiguredDerivedStructures) == 0)
            {
                return collector.Complete(scope, validated);
            }

            if (!rebuilding)
            {
                InspectCoverage(scope, collector);
            }

            await QualifyRolesAsync(scope, cancellationToken)
                .ConfigureAwait(false);

            // WHY: InspectCoreAsync walks scope.Protection.GenerationState.Generations in stored order, completing
            // each native operation before advancing.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var generationIndex = 0;
                generationIndex < scope.Protection.GenerationState.Generations.Count;
                generationIndex++)
            {
                var generation = scope.Protection.GenerationState.Generations[generationIndex];

                if (setPopulation is not null
                    && await MySqlGraphSetPopulation
                        .GenerationAsync(
                            scope,
                            setPopulation,
                            generation,
                            cancellationToken)
                        .ConfigureAwait(false))
                {
                    continue;
                }

                await InspectSourcesAsync(scope, generation, collector, cancellationToken)
                    .ConfigureAwait(false);

                await InspectStoredAsync(scope, generation, collector, cancellationToken)
                    .ConfigureAwait(false);
            }

            return collector.Complete(scope, validated | GraphValidationAreas.ConfiguredDerivedStructures);
        }
        catch
        {
            collector.Dispose();

            throw;
        }
    }

    private static int PageSize(
        GraphExecutionScope execution
    ) => execution.RemainingRetainedRecords is { } remaining
        ? (int)Math.Max(1, Math.Min(BatchSize, (remaining - 3) / 2))
        : BatchSize;

    private static int PageSize(
        GraphExecutionScope execution,
        int locatorWidth
    ) => execution.RemainingRetainedRecords is { } remaining
        ? (int)Math.Max(1, Math.Min(BatchSize, (remaining - 4) / (locatorWidth + 2)))
        : BatchSize;

    private static GraphMutationRejectedException Invalid(
        string message
    ) => new(GraphMutationRejectionReason.StateInvariantViolation, message);
}
