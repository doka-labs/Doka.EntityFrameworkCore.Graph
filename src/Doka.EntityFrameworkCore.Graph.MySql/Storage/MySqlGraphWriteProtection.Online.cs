namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphWriteProtection
{
    /// <summary>Acquires a short header barrier without draining every authoritative source.</summary>
    internal static async ValueTask<MaintenanceScope> AcquireOnlineAsync<TGraphKey>(
        MySqlGraphMutationScope frame,
        GraphBinding binding,
        TGraphKey graphKey,
        IReadOnlyList<GraphSourceDescriptor> requiredSources,
        MySqlGraphNativeProofGuard? sourceGuard,
        CancellationToken cancellationToken,
        IReadOnlyList<GraphPrivateProofSchema.Binding>? privateStorage = null
    )
        where TGraphKey : notnull
    {
        var protection = await CreateAsync(
                frame,
                binding,
                GraphInstanceKey.Of(graphKey),
                binding,
                AcquisitionKind.Online,
                cancellationToken,
                sourceGuard,
                requiredSources,
                privateStorage)
            .ConfigureAwait(false);

        return new MaintenanceScope(protection);
    }

    /// <summary>Closes all source populations only for final validation and atomic activation.</summary>
    internal ValueTask AcquireOnlineActivationBarrierAsync(
        CancellationToken cancellationToken
    )
    {
        if (_acquisitionKind is not AcquisitionKind.Online)
        {
            throw Invariant("Online activation requires its actual short-phase acquisition.");
        }

        // WHY: Global identity/membership validation needs complete native scope operands. Only
        // activation closes those populations; bounded copying never becomes a full write-paused rebuild.
        return LockPhysicalScopesAsync(cancellationToken);
    }
}
