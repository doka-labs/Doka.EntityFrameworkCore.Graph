namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Preserves the native adapter seam while shared mapped components own canonical comparison.</summary>
internal static class MySqlGraphCanonicalComparer<TKey>
    where TKey : notnull
{
    /// <summary>Gets the shared exact comparer for stored SQL-canonical representatives.</summary>
    internal static IEqualityComparer<TKey> Get(
        GraphKeyDescriptor key
    ) =>
        GraphRelationalCanonicalComparer<TKey>.Get(key);

    /// <summary>Gets the same complete graph-instance family comparison used by the native adapter.</summary>
    internal static GraphReferenceComparison<TKey> GetReferenceComparison(
        GraphModelDescriptor definition,
        GraphKeyDescriptor key
    ) =>
        GraphRelationalCanonicalComparer<TKey>.GetReferenceComparison(definition, key);
}
