namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override ValueTask PreparePrivateEffectsAsync(
        CancellationToken cancellationToken
    ) => EnsureMarkerAsync(cancellationToken);
}
