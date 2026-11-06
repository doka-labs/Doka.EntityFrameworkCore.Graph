namespace Doka.EntityFrameworkCore.Graph;

internal sealed partial class GraphRelationalDbMutationStore
{
    /// <inheritdoc />
    internal override async ValueTask<GraphRelationalMutationInputStage> CreateInputStageAsync(
        IReadOnlyList<GraphRelationalMutationInputColumn> columns,
        CancellationToken cancellationToken
    )
    {
        Validate(cancellationToken);
        var qualified = new GraphRelationalMutationInputColumn[columns.Count];

        for (var index = 0; index < qualified.Length; index++)
        {
            var column = columns[index];

            if (column.Property is { } property)
            {
                var facts = await _session
                    .CapturePhysicalCoordinateAsync(
                        Binding.Descriptor,
                        property,
                        cancellationToken)
                    .ConfigureAwait(false);

                column = column with { NativeFacts = facts };
            }

            qualified[index] = column;
        }

        return new GraphRelationalDbMutationInputStage(
            Lease,
            _session,
            ReadPlatform.WorkspaceDialect,
            _dialect,
            _boundary,
            qualified,
            OwnsNativeProjectionRoot);
    }
}
