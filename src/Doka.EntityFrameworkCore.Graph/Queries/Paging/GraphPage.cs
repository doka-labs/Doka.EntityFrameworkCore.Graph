namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Owns an ordered page and the exact boundaries of its actual output rows.</summary>
/// <typeparam name="T">Visible output value type.</typeparam>
public sealed class GraphPage<T>
{
    private readonly GraphPagePosition[] _positions;

    /// <summary>Takes exclusive ownership of completed private output arrays.</summary>
    /// <remarks>Internal callers must not mutate or publish the arrays after this transfer.</remarks>
    internal GraphPage(
        T[] ownedItems,
        long? totalCount,
        GraphPagePosition[] ownedPositions
    )
    {
        if (ownedItems.Length != ownedPositions.Length)
        {
            throw new ArgumentException("Every page item requires its own order position.", nameof(ownedPositions));
        }

        Items = Array.AsReadOnly(ownedItems);
        TotalCount = totalCount;
        _positions = ownedPositions;
    }

    /// <summary>Gets the output entries in the effective presentation order.</summary>
    public IReadOnlyList<T> Items { get; }

    /// <summary>Gets the exact pre-page total, or null when not requested or not yet proved.</summary>
    public long? TotalCount { get; }

    /// <summary>Gets the first output boundary, or null for an empty page.</summary>
    /// <remarks>A boundary does not prove that additional rows exist.</remarks>
    public GraphPagePosition? Before => _positions.Length == 0
        ? null
        : _positions[0];

    /// <summary>Gets the last output boundary, or null for an empty page.</summary>
    /// <remarks>A boundary does not prove that additional rows exist.</remarks>
    public GraphPagePosition? After => _positions.Length == 0
        ? null
        : _positions[_positions.Length - 1];

    /// <summary>Returns boundary values for the actual row selected by the caller's output index.</summary>
    /// <param name="index">Zero-based index of an output entry.</param>
    /// <returns>An owned position independent of the original session and anchor row.</returns>
    public GraphPagePosition PositionAt(
        int index
    ) => _positions[index];
}
