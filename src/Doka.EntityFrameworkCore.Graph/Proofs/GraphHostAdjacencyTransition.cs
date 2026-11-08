namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Orders affected Host adjacency work without owning native rows or the Host transaction.</summary>
internal sealed class GraphHostAdjacencyTransition
{
    private byte _phase;

    /// <summary>Freezes every affected before-image before any adapter withdraws its derived witnesses.</summary>
    internal async ValueTask PrepareAsync(
        IGraphHostAdjacencyPreparation owner,
        CancellationToken cancellationToken
    )
    {
        if (_phase != 0)
        {
            throw Invalid();
        }

        // WHY: A failed prefix is not reusable. Its native boundary owns rollback, and no
        // later Host callback may reinterpret a partially withdrawn relation as a new baseline.
        _phase = 1;
        await owner
            .CaptureBeforeAsync(cancellationToken)
            .ConfigureAwait(false);

        await owner
            .WithdrawBeforeAsync(cancellationToken)
            .ConfigureAwait(false);

        _phase = 2;
    }

    /// <summary>Publishes verified Host effects in the same principal/dependent order for every adapter.</summary>
    internal async ValueTask CompleteAsync(
        IGraphHostAdjacencyPublication owner,
        CancellationToken cancellationToken
    )
    {
        if (_phase != 2)
        {
            throw Invalid();
        }

        _phase = 3;
        await owner
            .CaptureAfterAsync(cancellationToken)
            .ConfigureAwait(false);

        for (var phase = 0; phase <= (int)GraphHostAdjacencyPublicationPhase.Auxiliary; phase++)
        {
            await owner
                .PublishAfterAsync((GraphHostAdjacencyPublicationPhase)phase, cancellationToken)
                .ConfigureAwait(false);
        }

        await owner
            .CompleteAfterAsync(cancellationToken)
            .ConfigureAwait(false);

        _phase = 4;
    }

    /// <summary>Classifies source impact using written participation inputs, not the existence of a filter.</summary>
    internal static GraphHostAdjacencyImpact Impact(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected
    )
    {
        var source = selected.Source;

        if (source.Kind is GraphSourceKind.Edge)
        {
            return GraphHostAdjacencyImpact.Original;
        }

        if (source.Kind is not (GraphSourceKind.Instance or GraphSourceKind.Node or GraphSourceKind.HostNode))
        {
            return GraphHostAdjacencyImpact.Auxiliary;
        }

        if (entry.State is EntityState.Added)
        {
            return source.Kind is GraphSourceKind.Instance
                ? GraphHostAdjacencyImpact.Instance
                : GraphHostAdjacencyImpact.NodeBirth;
        }

        var changed = entry.State is EntityState.Deleted;
        var properties = GraphModelFactSelection.ParticipationProperties(source);

        for (var index = 0; !changed && index < properties.Count; index++)
        {
            changed = selected.Properties.GetValueOrDefault((IProperty)properties[index]) is { } property
                && entry.IsWritten(property);
        }

        return changed switch
        {
            true => true switch
            {
                _ when source.Kind is GraphSourceKind.Instance => GraphHostAdjacencyImpact.Instance,
                _ => GraphHostAdjacencyImpact.Incident,
            },
            _ => GraphHostAdjacencyImpact.Point,
        };
    }

    /// <summary>Places births before dependents and edge retirements before node/instance retirement.</summary>
    internal static GraphHostAdjacencyPublicationPhase Publication(
        GraphSourceKind kind,
        bool absentAfter
    ) => (kind, absentAfter) switch
    {
        (GraphSourceKind.Instance, false) or (GraphSourceKind.Edge, true) =>
            GraphHostAdjacencyPublicationPhase.Instance,
        (GraphSourceKind.Node or GraphSourceKind.HostNode, _) => GraphHostAdjacencyPublicationPhase.Node,
        (GraphSourceKind.Edge, false) or (GraphSourceKind.Instance, true) =>
            GraphHostAdjacencyPublicationPhase.Original,
        _ => GraphHostAdjacencyPublicationPhase.Auxiliary,
    };

    /// <summary>Distinguishes identity movement from a written participation or payload input.</summary>
    internal static bool MovesNodeIdentity(
        GraphHostMutationPlan.EntrySnapshot entry,
        GraphHostAdjacencyBinding selected
    )
    {
        if (entry.State is not EntityState.Modified)
        {
            return false;
        }

        for (var role = 0; role < 2; role++)
        {
            var key = role == 0
                ? selected.Source.GraphKey
                : selected.Source.Key;

            if (key is null)
            {
                continue;
            }

            // WHY: Keep ordered index access to stop at the first selected written node-key property.
            // ReSharper disable once ForCanBeConvertedToForeach
            for (var index = 0; index < key.Properties.Count; index++)
            {
                if (selected.Properties.GetValueOrDefault(key.Properties[index].Metadata) is { } property
                    && entry.IsWritten(property))
                {
                    return true;
                }
            }
        }

        return false;
    }

    private static GraphMutationRejectedException Invalid() => new(
        GraphMutationRejectionReason.StateInvariantViolation,
        "Host adjacency maintenance requires one complete before transition and one verified after transition.");
}

/// <summary>Supplies native before capture and withdrawal under the already admitted operation boundary.</summary>
internal interface IGraphHostAdjacencyPreparation
{
    /// <summary>Captures all applicable before witnesses without withdrawing a later capture's baseline.</summary>
    ValueTask CaptureBeforeAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Withdraws only captured dependents before the Host can change authoritative owners.</summary>
    ValueTask WithdrawBeforeAsync(
        CancellationToken cancellationToken
    );
}

/// <summary>Supplies native after-image verification and ordered publication without owning Host persistence.</summary>
internal interface IGraphHostAdjacencyPublication
{
    /// <summary>Verifies persisted Host outputs before any shared publication phase runs.</summary>
    ValueTask CaptureAfterAsync(
        CancellationToken cancellationToken
    );

    /// <summary>Publishes the adapter's contribution to one shared principal/dependent phase.</summary>
    ValueTask PublishAfterAsync(
        GraphHostAdjacencyPublicationPhase phase,
        CancellationToken cancellationToken
    );

    /// <summary>Completes selected auxiliary maintenance and final graph revision accounting.</summary>
    ValueTask CompleteAfterAsync(
        CancellationToken cancellationToken
    );
}

internal enum GraphHostAdjacencyPublicationPhase : byte
{
    Instance,
    Node,
    Original,
    Auxiliary,
}

internal enum GraphHostAdjacencyImpact : byte
{
    Point,
    NodeBirth,
    Incident,
    Original,
    Instance,
    Auxiliary,
}
