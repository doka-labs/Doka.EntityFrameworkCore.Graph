namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Produces bounded explicit-scope inspection and preview results without repairing observed data.</summary>
internal static partial class GraphRelationalMaintenance
{
    private static readonly GraphMaintenanceObservation s_observation = new(
        GraphMaintenanceReadBasis.QualifiedWriteScope,
        "The existing Host transaction protects the complete captured graph source and derived-table closure.");

    internal static async ValueTask<GraphValidationReport<TGraphKey, TNodeKey, TEdgeKey>> InspectAsync
        <TGraphKey, TNodeKey, TEdgeKey>(
            GraphRelationalMutationStore store,
            GraphMutationBinding<TGraphKey> binding,
            GraphValidationOptions options,
            CancellationToken cancellationToken
        )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        options.Validate();
        using var findings = new Findings<TGraphKey, TNodeKey, TEdgeKey>(
            binding.Graph,
            options.MaximumFindings,
            store.Execution);

        var validated = (GraphValidationAreas)0;

        if ((options.Areas & GraphValidationAreas.Structure) != 0)
        {
            await InspectStructureAsync(store, binding, findings, cancellationToken)
                .ConfigureAwait(false);

            validated |= GraphValidationAreas.Structure;
        }

        if ((options.Areas & GraphValidationAreas.ConfiguredValues) != 0)
        {
            // WHY: Use indexed traversal of the source list to inspect frozen source bindings in their existing order.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var sourceIndex = 0; sourceIndex < binding.Descriptor.Sources.Count; sourceIndex++)
            {
                var source = binding.Descriptor.Sources[sourceIndex];

                if (!GraphRelationalConfiguredValues.HasValues(source))
                {
                    continue;
                }

                await foreach (var row in store
                    .ReadScanRowsAsync(source, null, cancellationToken)

                    // WHY: ReadScanRowsAsync already receives the same token;
                    // keep the enumeration cancellation contract explicit.
                    // ReSharper disable once RedundantWithCancellation
                    .WithCancellation(cancellationToken)
                    .ConfigureAwait(false))
                {
                    using (row)
                    {
                        try
                        {
                            await GraphRelationalConfiguredValues
                                .ValidateOwnerAsync(store, row, cancellationToken)
                                .ConfigureAwait(false);
                        }
                        catch (Exception failure) when (IsDataFailure(failure))
                        {
                            findings.Add(
                                GraphValidationCode.ConfiguredValues,
                                "A participating owner violates its configured graph value contract.");
                        }
                    }
                }
            }

            validated |= GraphValidationAreas.ConfiguredValues;
        }

        if ((options.Areas & GraphValidationAreas.VersionProofs) != 0)
        {
            await GraphRelationalVersions
                .InspectAsync(
                    store,

                    // WHY: InspectAsync awaits every issue callback before this using scope releases findings.
                    // ReSharper disable once AccessToDisposedClosure
                    message => findings.Add(GraphValidationCode.VersionProof, message),
                    cancellationToken)
                .ConfigureAwait(false);

            validated |= GraphValidationAreas.VersionProofs;
        }

        if ((options.Areas & GraphValidationAreas.ConfiguredDerivedStructures) != 0)
        {
            if (binding.Descriptor.Adjacency is not null)
            {
                await InspectDerivedAsync(store, findings, cancellationToken)
                    .ConfigureAwait(false);
            }

            validated |= GraphValidationAreas.ConfiguredDerivedStructures;
        }

        store.Execution.Checkpoint(cancellationToken);

        return findings.Report(options.Areas, validated);
    }
}
