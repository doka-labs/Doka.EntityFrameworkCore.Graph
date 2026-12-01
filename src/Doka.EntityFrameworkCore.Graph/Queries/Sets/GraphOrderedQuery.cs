namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Adds subsequent native order components before identity completion.</summary>
/// <typeparam name="TResult">The selected result shape.</typeparam>
[PublicAPI]
public sealed class GraphOrderedQuery<TResult> : GraphQuery<TResult>
{
    internal GraphOrderedQuery(
        GraphQueryPlan<TResult> plan
    ) : base(plan) { }

    /// <summary>Adds an ascending component to the output order.</summary>
    /// <typeparam name="TKey">The component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> ThenBy<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, false, true);

    /// <summary>Adds a descending component to the output order.</summary>
    /// <typeparam name="TKey">The component type.</typeparam>
    /// <param name="key">The native order expression.</param>
    /// <returns>The ordered description.</returns>
    public GraphOrderedQuery<TResult> ThenByDescending<TKey>(
        Expression<Func<TResult, TKey>> key
    ) => Order(key, true, true);
}
