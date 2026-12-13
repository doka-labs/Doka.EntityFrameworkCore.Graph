namespace Doka.EntityFrameworkCore.Graph.MySql;

internal sealed partial class MySqlGraphAdjacencyHostSave
{
    private MySqlGraphWriteProtection.HostBatch? _preparedAdditions;
    private (string Source, string Target)[]? _verifiedAdditions;
    private MySqlGraphWriteProtection.HostBatch? _verifiedBatch;

    /// <summary>Shares the protected physical read between Host effect verification and direct publication.</summary>
    private MySqlGraphWriteProtection.HostBatch? BindAdditions()
    {
        if (!_captureDirect
            || _plan.Domains.Count != 0
            || _plan.Entries.Count == 0
            || _plan.Entries[0].State is not EntityState.Added
            || _envelopes is not [var envelope]
            || envelope.DependentSources.Count != 0
            || !ReferenceEquals(_scope.Binding.Descriptor, envelope.Binding.Descriptor))
        {
            return null;
        }

        // WHY: Pure additions without proof consumers or subtype exclusions need protection
        // for the original keys, but have no prior values to compare or publish.
        return envelope.Protection.BindHostBatch(_plan);
    }

    /// <summary>Verifies every mapped effect before any additions can be published.</summary>
    internal async Task VerifyAdditionsAsync(
        MySqlGraphWriteProtection.HostBatch batch,
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        var count = batch.EdgeCount;
        Retain(count);

        var pairs = new (string Source, string Target)[count];

        // WHY: Missing principals require the ordinary point path's exact reference diagnostic.
        // Verification of every saved edge still precedes that path.
        if (await batch
            .VerifyAsync(_plan, attempt, pairs, cancellationToken)
            .ConfigureAwait(false))
        {
            _verifiedAdditions = pairs;
            _verifiedBatch = batch;
        }
        else
        {
            Release(pairs.Length);
        }
    }
}
