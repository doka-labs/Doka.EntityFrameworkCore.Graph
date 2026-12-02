namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains one qualified source without owning entities or a host context.</summary>
internal sealed record GraphNodeIndexSourceDescriptor(
    string SourcePath,
    LambdaExpression? Membership,
    IReadOnlyList<LambdaExpression> Coordinates,
    GraphKeyDescriptor? SortKey,
    IReadOnlyList<GraphPropertyDescriptor> Properties
)
{
    internal GraphNodeIndexSourceDescriptor Rebind(
        IModel model
    ) => new(
        SourcePath,
        Membership,
        Coordinates,
        SortKey?.Rebind(model),
        Array.AsReadOnly(
            Properties
                .Select(property => property.Rebind(model))

                // WHY: Keep this eager materialization explicit instead of using a spread.
                // ReSharper disable once UseCollectionExpression
                .ToArray()));
}
