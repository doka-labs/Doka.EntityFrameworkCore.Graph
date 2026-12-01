namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies whether a maintenance count is known and how accurately it was obtained.</summary>
[PublicAPI]
public enum GraphCountAccuracy
{
    /// <summary>No qualified count was determined.</summary>
    Unknown,

    /// <summary>The value is explicitly an estimate for the reported scope.</summary>
    Estimated,

    /// <summary>The value is exact for the reported observation.</summary>
    Exact,
}
