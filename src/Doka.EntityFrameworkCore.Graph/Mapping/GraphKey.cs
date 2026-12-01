namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Creates explicit decomposition and composition for canonical mapped key types.</summary>
[PublicAPI]
public static class GraphKey
{
    /// <summary>Retains a component projection and a matching reconstruction expression.</summary>
    /// <typeparam name="TKey">The complete graph, node, edge, or recurrence key.</typeparam>
    /// <typeparam name="TParts">The explicit component shape, with stable component order and types.</typeparam>
    /// <param name="split">A member projection from the canonical key to its components.</param>
    /// <param name="compose">Construction of the canonical key using every projected component exactly once.</param>
    /// <returns>The reusable typed shape used to select existing mapped components.</returns>
    /// <remarks>
    /// Shapes may use scalar parts, named member projections, explicit member initialization, record constructors
    /// whose parameter names match readable public members, or ValueTuple constructors with positional fields.
    /// Validation checks complete member and type consumption without invoking either expression. It does not
    /// prove arbitrary constructor behavior or that user-supplied expressions are mathematical inverses.
    /// </remarks>
    /// <exception cref="ArgumentException">
    /// A projection is empty or reconstruction does not consume its complete shape.
    /// </exception>
    public static GraphKeyShape<TKey, TParts> Components<TKey, TParts>(
        Expression<Func<TKey, TParts>> split,
        Expression<Func<TParts, TKey>> compose
    )
        where TKey : notnull
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(compose);
        GraphKeyExpressionShape.Validate(split, compose);

        return new GraphKeyShape<TKey, TParts>(split, compose);
    }
}
