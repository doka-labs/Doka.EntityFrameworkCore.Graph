namespace Doka.EntityFrameworkCore.Graph.MySql;

/// <summary>Identifies only the explicit native Scope marker action currently being observed.</summary>
internal enum MySqlGraphNativeMarkerAction : byte
{
    Create,
    Rollback,
    Release,
}
