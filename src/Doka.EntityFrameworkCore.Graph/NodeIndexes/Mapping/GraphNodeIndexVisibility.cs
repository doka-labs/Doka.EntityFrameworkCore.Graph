namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Defines when a node index incorporates executed source changes.</summary>
[PublicAPI]
public enum GraphNodeIndexVisibility
{
    /// <summary>Retains an explicitly captured snapshot until its explicit renewal.</summary>
    Fixed,

    /// <summary>Coordinates relevant source changes and index maintenance in one work scope.</summary>
    Synchronous,
}
