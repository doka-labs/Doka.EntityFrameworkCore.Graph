namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
internal static partial class MySqlGraphVersions
{
    /// <summary>Initializes only absent actual owners and verifies every selected component afterward.</summary>
    internal static async ValueTask<(long Initialized, long Existing)> InitializeAsync(
        MySqlGraphWriteProtection protection,
        CancellationToken cancellationToken
    )
    {
        var initialized = 0L;
        var existing = 0L;
        using var scope = protection.BorrowVersionScope();
        using var features = new MySqlGraphFeatureSource(scope);
        var populations = new MySqlGraphObservedRelations(scope);
        await using var populationsDisposal = populations.ConfigureAwait(false);

        // WHY: InitializeAsync walks protection.Descriptor.Sources in stored order, completing each native operation
        // before advancing.
        // ReSharper disable once ForCanBeConvertedToForeach
        for (var index = 0; index < protection.Descriptor.Sources.Count; index++)
        {
            var source = protection.Descriptor.Sources[index];
            if (source.PrivateProofs is null)
            {
                continue;
            }

            var binding = GraphPrivateProofSchema.Bind(protection.Descriptor, source);
            using var stored = scope.OpenProofSource(binding);
            using var domains = await MySqlGraphPrivateProofDomains
                .OpenAsync(
                    scope,
                    binding,
                    stored.Columns,
                    cancellationToken)
                .ConfigureAwait(false);

            using var current = features.Open(source);
            while (true)
            {
                using var page = await current
                    .ReadAsync(MySqlGraphAdjacencyValidation.BatchSize, cancellationToken)
                    .ConfigureAwait(false);

                if (page is null)
                {
                    break;
                }

                await UsePrivateOwnerPageAsync(
                        scope,
                        features,
                        stored,
                        domains,
                        populations,
                        page,
                        InitializeOwnerAsync,
                        cancellationToken)
                    .ConfigureAwait(false);
            }
        }

        if (protection.Descriptor.PrivateInstanceProofs is not null)
        {
            await UsePrivateAsync(protection, null, InitializeOwnerAsync, cancellationToken)
                .ConfigureAwait(false);
        }

        return (initialized, existing);

        async Task InitializeOwnerAsync(
            GraphPrivateProofSchema.Binding binding,
            MySqlGraphMutationTable table,
            MySqlGraphPhysicalSource.PointGroup point,
            MySqlGraphPhysicalSource.Page? current,
            CancellationToken operationCancellationToken
        )
        {
            if (current is null)
            {
                await WritePrivateAsync(
                        protection,
                        binding,
                        table,
                        point,
                        null,
                        initialize: true,
                        operationCancellationToken)
                    .ConfigureAwait(false);

                initialized = checked(initialized + 1);
            }
            else
            {
                RequireComplete(protection, binding, current);
                existing = checked(existing + 1);
            }
        }
    }

    private static void RequireComplete(
        MySqlGraphWriteProtection protection,
        GraphPrivateProofSchema.Binding binding,
        MySqlGraphPhysicalSource.Page current
    )
    {
        // WHY: Check binding.Components in stored order and stop at the first invalid coordinate.
        // ReSharper disable once ForCanBeConvertedToForeach, LoopCanBeConvertedToQuery
        for (var component = 0; component < binding.Components.Count; component++)
        {
            if (current.IsNull(0, binding.Components[component], protection.Frame))
            {
                throw Invalid("Existing private proof components must be complete before initialization.");
            }
        }
    }
}
