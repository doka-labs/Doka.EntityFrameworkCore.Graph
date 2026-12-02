namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Records requested forms and write semantics; flags never certify current row data.</summary>
[Flags]
internal enum GraphRoleFlags
{
    None = 0,
    Optional = 1,
    Signed = 2,
    Descending = 4,
    RequireFifo = 8,
    Multiple = 16,
    DeleteOnClear = 32,
    ConditionalProjection = 64,
}
