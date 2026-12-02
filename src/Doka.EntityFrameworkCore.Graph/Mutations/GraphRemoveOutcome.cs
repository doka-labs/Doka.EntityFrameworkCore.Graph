namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes the ordinary result of one logical unconditional edge removal.</summary>
[PublicAPI]
public enum GraphRemoveOutcome
{
    /// <summary>The addressed logical edge was removed.</summary>
    Removed,

    /// <summary>The addressed logical edge was already absent.</summary>
    AlreadyAbsent,
}
