namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Chooses one explicitly configured node-index storage form.</summary>
[PublicAPI]
public enum GraphNodeIndexStorage
{
    /// <summary>Keeps the selected index in its explicitly owned process scope.</summary>
    Process,

    /// <summary>Persists the selected index in its mapped database tables.</summary>
    Database,
}

/// <summary>Defines when a node index incorporates executed source changes.</summary>
[PublicAPI]
public enum GraphNodeIndexVisibility
{
    /// <summary>Retains an explicitly captured snapshot until its explicit renewal.</summary>
    Fixed,

    /// <summary>Coordinates relevant source changes and index maintenance in one work scope.</summary>
    Synchronous,
}

/// <summary>Defines explicit placement of null components in an ordered index.</summary>
[PublicAPI]
public enum GraphNodeIndexNullOrder
{
    /// <summary>Does not admit nullable sort components.</summary>
    Unspecified,

    /// <summary>Places null before every nonnull component.</summary>
    First,

    /// <summary>Places null after every nonnull component.</summary>
    Last,
}

/// <summary>Identifies the closed node-index algorithm family.</summary>
internal enum GraphNodeIndexKind { Kd, Ordered }
