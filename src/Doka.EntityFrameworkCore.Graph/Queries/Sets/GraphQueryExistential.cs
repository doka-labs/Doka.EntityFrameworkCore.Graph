namespace Doka.EntityFrameworkCore.Graph;

// WHY: The ValueTask<T> members of this type keep ValueTask<T>. Measured on .NET 10.0.15 (Release, 200,000 calls): a
// synchronously completing async ValueTask<T> allocates 0 B per call against 72 B for Task<T>; a suspending call
// allocates 104 B against 96 B. Task<T> would allocate on every synchronous completion.
/// <summary>Qualifies an existence-only specialization before opening its exact native source.</summary>
internal abstract class GraphQueryExistential<TResult>
{
    internal abstract GraphQueryExistential<TResult>? Where(
        Expression<Func<TResult, bool>> predicate
    );

    internal abstract ValueTask<GraphQueryRelation<TResult>?> TryOpenAsync(
        LambdaExpression correlation,
        GraphQueryReadContext context,
        CancellationToken cancellationToken
    );
}
