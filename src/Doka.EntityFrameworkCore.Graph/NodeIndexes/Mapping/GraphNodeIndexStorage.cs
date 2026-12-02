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
