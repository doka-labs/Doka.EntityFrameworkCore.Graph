namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Retains only one bounded Current portion; consumers keep it until its candidates finish.</summary>
internal sealed class GraphWorksetPortion<TNodeKey> : IDisposable
    where TNodeKey : notnull
{
    private Action? _release;

    internal GraphWorksetPortion(
        IReadOnlyList<TNodeKey> nodes,
        long firstSequence,
        long lastSequence,
        Action release
    )
    {
        Nodes = nodes;
        FirstSequence = firstSequence;
        LastSequence = lastSequence;
        _release = release;
    }

    internal IReadOnlyList<TNodeKey> Nodes { get; }
    internal long FirstSequence { get; }
    internal long LastSequence { get; }

    public void Dispose()
    {
        var release = _release;
        _release = null;
        release?.Invoke();
    }
}
