namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Invalidates all readers of a provisional generation if its producing operation fails.</summary>
internal sealed class GraphNodeIndexSnapshotLifetime
{
    private bool _invalid;

    internal void Invalidate() => _invalid = true;

    internal void Validate()
    {
        if (_invalid)
        {
            throw new GraphQueryException(
                GraphQueryFailureReason.InvalidRequest,
                "The captured index generation belongs to a failed publication boundary.");
        }
    }
}
