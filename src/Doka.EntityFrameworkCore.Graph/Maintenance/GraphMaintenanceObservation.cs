namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes the observation used by a maintenance result without exporting a snapshot handle.</summary>
[PublicAPI]
public sealed class GraphMaintenanceObservation
{
    internal GraphMaintenanceObservation(
        GraphMaintenanceReadBasis kind,
        string description
    )
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(description);
        Kind = kind;
        Description = description;
    }

    /// <summary>Gets the consistency basis actually used by the operation.</summary>
    public GraphMaintenanceReadBasis Kind { get; }

    /// <summary>Gets a payload-free explanation of the observation and its consistency conditions.</summary>
    public string Description { get; }
}
