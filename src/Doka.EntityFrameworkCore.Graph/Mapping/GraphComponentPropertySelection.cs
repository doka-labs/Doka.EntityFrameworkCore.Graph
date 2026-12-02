namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Preserves each mapped component as an independent native property selection.</summary>
internal sealed class GraphComponentPropertySelection : GraphPropertySelection
{
    internal GraphComponentPropertySelection(
        Type entityType,
        Type valueType,
        LambdaExpression expression
    )
        : base(entityType, valueType, expression, null) { }
}
