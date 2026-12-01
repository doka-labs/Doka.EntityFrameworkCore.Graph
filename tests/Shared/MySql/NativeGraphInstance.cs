namespace Doka.EntityFrameworkCore.Graph.MySql.Tests;

/// <summary>An existing host row defining a graph population.</summary>
public sealed class NativeGraphInstance : INativeHostEntity
{
    /// <summary>Creates a host row and records construction during observed query execution.</summary>
    public NativeGraphInstance()
    {
        NativeCommandProbe.ObserveConstruction();
    }

    /// <summary>Gets or sets the complete graph instance identity.</summary>
    public long Id { get; set; }
}
