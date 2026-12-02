namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Composes native comparison over complete qualified canonical coordinate families.</summary>
internal static partial class GraphRelationalCanonicalIdentity
{
    /// <summary>Compares every declared coordinate of two complete direct canonical row tuples.</summary>
    internal static Expression Equal(
        GraphKeyDescriptor first,
        Expression left,
        GraphKeyDescriptor second,
        Expression right
    )
    {
        Expression match = Expression.Constant(true);

        for (var index = 0; index < first.Components.Count; index++)
        {
            match = Expression.AndAlso(
                match,
                Equal(first.Components[index], left, second.Components[index], right));
        }

        return match;
    }

    /// <summary>Compares one mapped or declared-literal coordinate without constructing a CLR key.</summary>
    internal static Expression Equal(
        GraphKeyComponentDescriptor first,
        Expression left,
        GraphKeyComponentDescriptor second,
        Expression right
    )
    {
        var firstValue = GraphRelationalProjection.Component(first, left);
        var secondValue = GraphRelationalProjection.Component(second, right);

        // WHY: Source scopes and endpoint/owner families share one literal evaluation boundary;
        // mapped row operands retain their ordinary native property comparison.
        return first.Literal is not null && second.Literal is not null
            ? GraphRelationalProjection.EqualLiterals(firstValue, secondValue)
            : GraphRelationalProjection.Equal(firstValue, secondValue);
    }
}
