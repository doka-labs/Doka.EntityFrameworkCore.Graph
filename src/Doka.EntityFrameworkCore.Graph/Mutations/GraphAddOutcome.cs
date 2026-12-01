namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Describes the ordinary result of one logical idempotent edge addition.</summary>
[PublicAPI]
public enum GraphAddOutcome
{
    /// <summary>The requested logical edge was added.</summary>
    Added,

    /// <summary>The qualified logical edge already satisfied the supplied claims.</summary>
    AlreadyPresent,
}
