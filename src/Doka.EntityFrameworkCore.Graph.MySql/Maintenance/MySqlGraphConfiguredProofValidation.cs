namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Observes every selected current proof component without initializing or advancing storage.</summary>
/// <remarks>
/// An issue unit is one selected physical scalar per owner, one missing or multiply claimed private
/// owner, or one orphan private row. Nullable Host values and zero values retain their mapped meaning.
/// This observation cannot certify historical nonreuse or participation of every Host writer.
/// </remarks>
internal static partial class MySqlGraphConfiguredProofValidation
{
    /// <summary>Completes current mapped, source-private and global-private proof observations.</summary>
    internal static async Task InspectAsync<TGraphKey, TNodeKey, TEdgeKey>(
        MySqlGraphWriteProtection.MaintenanceScope scope,
        MySqlGraphAdjacencyValidation.Collector<TGraphKey, TNodeKey, TEdgeKey> collector,
        CancellationToken cancellationToken
    )
        where TGraphKey : notnull
        where TNodeKey : notnull
        where TEdgeKey : notnull
    {
        var descriptor = scope.Protection.Descriptor;

        if (descriptor.PrivateInstanceProofs is null
            && descriptor.Sources.All(source => !(source.PrivateProofs is not null
                || GraphPrivateProofSchema.HasMappedComponents(source))))
        {
            return;
        }

        var pass = new Pass<TGraphKey, TNodeKey, TEdgeKey>(scope, collector);
        await using var passDisposal = pass.ConfigureAwait(false);
        Exception? failure = null;

        try
        {
            await pass
                .InspectAsync(cancellationToken)
                .ConfigureAwait(false);
        }
        catch (Exception primary)
        {
            failure = primary;
        }

        GraphReadCleanup.Throw(
            await pass
                .ReleaseAsync(failure)
                .ConfigureAwait(false));
    }
}
