namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reports retained existing Host locks without granting new forward mutation permission.</summary>
internal enum MySqlGraphHostProtectionRollback
{
    /// <summary>The original protected Host epoch or complete compensation was not established.</summary>
    Unverified,

    /// <summary>The same native transaction retains the acquired existing owner and range locks.</summary>
    NativeLocksRetained,
}
