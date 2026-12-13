namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalFeatureReadSource<TGraphKey, TNodeKey, TEdgeKey>
{
    /// <summary>Qualifies direct comparison in the same read view as the original feature projection.</summary>
    internal async Task<bool> IsValidAsync(
        GraphSourceDescriptor owner,
        GraphRelationalIntervalPredicate interval,
        CancellationToken cancellationToken
    )
    {
        var roles = GraphRelationalAvailabilityPreparation<TNodeKey>.Roles(owner);
        RequireSource(owner, roles);
        _session.Validate(_session.Execution, cancellationToken);
        await QualifyAsync(owner, roles, cancellationToken)
            .ConfigureAwait(false);

        var root = _source.Identity.BindNativeDomains(_source.Identity.Root(owner));
        var invalid = await interval
            .HasInvalidAsync(root, cancellationToken)
            .ConfigureAwait(false);

        _session.Validate(_session.Execution, cancellationToken);

        return !invalid;
    }
}
