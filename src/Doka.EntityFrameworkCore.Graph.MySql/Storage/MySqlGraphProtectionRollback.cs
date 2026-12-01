namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Reports actual post-marker protection facts without deciding the outer failure disposition.</summary>
internal enum MySqlGraphProtectionRollback
{
    Unverified,
    NativeLocksRetained,
    BootstrapStateLost,
}
