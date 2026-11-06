namespace Doka.Graph;

/// <summary>Separates population membership, traversal admission and qualified canonical identity.</summary>
internal readonly struct GraphNodeInspection<TNodeKey>
    where TNodeKey : notnull
{
    private readonly TNodeKey? _canonicalKey;

    /// <summary>Creates an existing population member using the source's qualified identity domain.</summary>
    internal GraphNodeInspection(
        TNodeKey canonicalKey,
        bool isAdmitted = true
    )
    {
        ArgumentNullException.ThrowIfNull(canonicalKey);
        _canonicalKey = canonicalKey;
        Exists = true;
        IsAdmitted = isAdmitted;
    }

    /// <summary>Gets whether the required key belongs to this graph's qualified node population.</summary>
    internal bool Exists { get; }

    /// <summary>Gets whether an existing node may participate in this traversal.</summary>
    internal bool IsAdmitted { get; }

    /// <summary>Gets the canonical key, rejecting the default missing inspection.</summary>
    internal TNodeKey CanonicalKey => Exists
        ? _canonicalKey!
        : throw new InvalidOperationException("A missing node has no canonical key.");
}
