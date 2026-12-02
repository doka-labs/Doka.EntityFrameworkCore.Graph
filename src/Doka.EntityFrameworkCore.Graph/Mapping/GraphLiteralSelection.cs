namespace Doka.EntityFrameworkCore.Graph;

/// <summary>A source-only virtual coordinate; it never creates or stands in for a host property.</summary>
internal sealed class GraphLiteralSelection : GraphSelection
{
    public GraphLiteralSelection(
        Type entityType,
        GraphConstantValue literal
    )
        : base(entityType, literal.ValueType)
    {
        Literal = literal;
    }

    internal GraphConstantValue Literal { get; }

    internal override bool EquivalentTo(
        GraphSelection other
    ) => other is GraphLiteralSelection selected
        && EntityType == selected.EntityType
        && Literal == selected.Literal;
}
