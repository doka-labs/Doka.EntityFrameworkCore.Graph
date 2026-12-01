namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Identifies the qualified consistency basis used by maintenance.</summary>
[PublicAPI]
public enum GraphMaintenanceReadBasis
{
    /// <summary>One suitable native statement supplied the described observation.</summary>
    SingleStatement,

    /// <summary>A compatible qualified Host read scope supplied the observation.</summary>
    QualifiedHostReadScope,

    /// <summary>A qualified protected Host write scope supplied the observation.</summary>
    QualifiedWriteScope,
}
