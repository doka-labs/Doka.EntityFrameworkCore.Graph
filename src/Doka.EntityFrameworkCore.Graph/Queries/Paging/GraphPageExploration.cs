namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Separates valid candidates from a proved ordered page and an independently proved total.</summary>
/// <typeparam name="T">Visible output value type.</typeparam>
[PublicAPI]
public sealed class GraphPageExploration<T>
{
    internal GraphPageExploration(
        IEnumerable<T> candidates,
        GraphPage<T>? provenPage,
        bool totalCountRequested,
        long? provenTotalCount,
        GraphStopReason stopReason
    )
    {
        if ((!totalCountRequested && provenTotalCount is not null)
            || (provenPage is not null && provenPage.TotalCount != provenTotalCount))
        {
            throw new ArgumentException("The exploratory total and page proofs disagree.");
        }

        Candidates = provenPage is not null && ReferenceEquals(candidates, provenPage.Items)
            ? provenPage.Items

            // WHY: Keep this eager materialization explicit instead of using a spread.
            // ReSharper disable once UseCollectionExpression
            : Array.AsReadOnly(candidates.ToArray());

        ProvenPage = provenPage;
        TotalCountRequested = totalCountRequested;
        ProvenTotalCount = provenTotalCount;
        StopReason = stopReason;
    }

    /// <summary>Gets valid candidates; these are not necessarily an exact ordered page.</summary>
    public IReadOnlyList<T> Candidates { get; }

    /// <summary>Gets the page only when its order and selection are proved.</summary>
    public GraphPage<T>? ProvenPage { get; }

    /// <summary>Gets whether an exact pre-page total was requested.</summary>
    public bool TotalCountRequested { get; }

    /// <summary>Gets a proved exact total, or null when absent or still unknown.</summary>
    public long? ProvenTotalCount { get; }

    /// <summary>Gets whether every requested proof is complete.</summary>
    public bool IsComplete => ProvenPage is not null && (!TotalCountRequested || ProvenTotalCount is not null);

    /// <summary>Gets the normal completion or optional budget stop.</summary>
    public GraphStopReason StopReason { get; }
}
