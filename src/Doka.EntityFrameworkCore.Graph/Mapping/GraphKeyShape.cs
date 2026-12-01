namespace Doka.EntityFrameworkCore.Graph;

/// <summary>
/// Preserves explicit key expressions without serializing native components into an artificial identity.
/// </summary>
/// <typeparam name="TKey">The canonical key type reconstructed by this shape.</typeparam>
/// <typeparam name="TParts">The exact projected component shape.</typeparam>
[PublicAPI]
public sealed class GraphKeyShape<TKey, TParts>
    where TKey : notnull
{
    internal GraphKeyShape(
        Expression<Func<TKey, TParts>> split,
        Expression<Func<TParts, TKey>> compose
    )
    {
        Split = split;
        Compose = compose;
    }

    internal Expression<Func<TKey, TParts>> Split { get; }
    internal Expression<Func<TParts, TKey>> Compose { get; }
}
