namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Keeps construction type-safe before expressions are erased for compiler traversal.</summary>
internal sealed class GraphPropertySelection<TEntity, TValue> : GraphPropertySelection
{
    internal GraphPropertySelection(
        Expression<Func<TEntity, TValue>>? expression,
        string? propertyName
    )
        : base(typeof(TEntity), typeof(TValue), expression, propertyName) { }
}
