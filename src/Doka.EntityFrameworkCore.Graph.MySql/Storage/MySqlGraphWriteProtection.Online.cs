namespace Doka.EntityFrameworkCore.Graph.MySql;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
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
    internal Task AcquireOnlineActivationBarrierAsync(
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
