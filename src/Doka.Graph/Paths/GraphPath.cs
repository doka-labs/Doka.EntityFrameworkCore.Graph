using System.Collections;

namespace Doka.Graph;

/// <summary>Owns an immutable structural path independently of disposed read buffers and later queries.</summary>
/// <typeparam name="TGraphKey">The complete graph-instance key.</typeparam>
/// <typeparam name="TNodeKey">The complete node key.</typeparam>
/// <typeparam name="TEdgeKey">The complete original edge key.</typeparam>
public sealed class GraphPath<TGraphKey, TNodeKey, TEdgeKey>
    : IReadOnlyList<GraphStep<TGraphKey, TNodeKey, TEdgeKey>>
    where TGraphKey : notnull
    where TNodeKey : notnull
    where TEdgeKey : notnull
{
    private readonly GraphStep<TGraphKey, TNodeKey, TEdgeKey>[] _steps;

    /// <summary>Takes sole ownership of an already reconstructed result array.</summary>
    internal GraphPath(
        NodeReference<TGraphKey, TNodeKey> start,
        GraphStep<TGraphKey, TNodeKey, TEdgeKey>[] steps
    )
    {
        Start = start;
        _steps = steps;
    }

    /// <summary>Gets the canonical start node, also the end of an empty reflexive path.</summary>
    public NodeReference<TGraphKey, TNodeKey> Start { get; }

    /// <summary>Gets the canonical final node.</summary>
    public NodeReference<TGraphKey, TNodeKey> End => _steps.Length == 0
        ? Start
        : _steps[^1].To;

    /// <summary>Gets a read-only contiguous view of the stable result steps.</summary>
    public ReadOnlySpan<GraphStep<TGraphKey, TNodeKey, TEdgeKey>> Steps => _steps;

    /// <summary>Gets the number of traversed edges.</summary>
    public int Count => _steps.Length;

    /// <summary>Gets a stable result step without exposing mutable backing storage.</summary>
    public GraphStep<TGraphKey, TNodeKey, TEdgeKey> this[
        int index
    ] => _steps[index];

    /// <inheritdoc />
    public IEnumerator<GraphStep<TGraphKey, TNodeKey, TEdgeKey>> GetEnumerator()
        => ((IEnumerable<GraphStep<TGraphKey, TNodeKey, TEdgeKey>>)_steps).GetEnumerator();

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => _steps.GetEnumerator();

    /// <summary>Clears a failed, never-published result while its execution relinquishes ownership.</summary>
    internal void Discard() => Array.Clear(_steps);
}
