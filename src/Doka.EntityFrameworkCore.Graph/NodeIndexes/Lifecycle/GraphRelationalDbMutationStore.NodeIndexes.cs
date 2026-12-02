namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override Task PreparePrivateEffectsAsync(
        CancellationToken cancellationToken
    ) => EnsureMarkerAsync(cancellationToken);
}
