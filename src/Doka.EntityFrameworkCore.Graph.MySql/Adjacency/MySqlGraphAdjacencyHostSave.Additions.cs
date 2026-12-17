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
            || _plan.Entries[0].State is not (EntityState.Added or EntityState.Deleted)
            || _envelopes is not [var envelope]
            || envelope.DependentSources.Count != 0
            || !ReferenceEquals(_scope.Binding.Descriptor, envelope.Binding.Descriptor))
        {
            return null;
        }

        // WHY: A removed node can end lifecycles and incident ranges, which need their individual captures.
        // Pure edge changes and node additions without proof consumers or subtype exclusions need protection
        // for the original keys, but have no prior values to compare or publish.
        return envelope.Protection.BindHostBatch(_plan);
    }

    /// <summary>Reads all removed edges before the save, or returns the save to its individual captures.</summary>
    internal async Task<bool> CaptureRemovalsAsync(
        MySqlGraphWriteProtection.HostBatch batch,
        CancellationToken cancellationToken
    )
    {
        if (batch.RemovedCount == 0)
        {
            return true;
        }

        Retain(batch.RemovedCount);
        var pairs = new (string Source, string Target)[batch.RemovedCount];

        if (await batch
            .CaptureRemovalsAsync(_plan, pairs, cancellationToken)
            .ConfigureAwait(false))
        {
            _verifiedRemoval = pairs;

            return true;
        }

        Release(pairs.Length);
        _preparedAdditions = null;

        return false;
    }

    /// <summary>Verifies every mapped effect before any additions can be published.</summary>
    internal async Task VerifyAdditionsAsync(
        MySqlGraphWriteProtection.HostBatch batch,
        GraphHostProofSaveAttempt attempt,
        CancellationToken cancellationToken
    )
    {
        // WHY: A saved group proved before the save that neither a trigger nor a referential action can write a graph
        // table, and EF Core requires one affected row for every DELETE. The removed rows are then gone and stay
        // locked until commit, so a further read would only repeat that proof.
        if (_scope.SavedChanges is null)
        {
            await batch
                .VerifyRemovalsAsync(_plan, cancellationToken)
                .ConfigureAwait(false);
        }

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
