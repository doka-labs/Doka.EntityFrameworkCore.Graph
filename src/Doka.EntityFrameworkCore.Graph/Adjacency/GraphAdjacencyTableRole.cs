namespace Doka.EntityFrameworkCore.Graph;

/// <summary>Names only table roles with actual schema and native execution consumers.</summary>
internal enum GraphAdjacencyTableRole
{
    Scope, Generation, SimpleArc, MultiOwner, MultiArc, CompactNode, CompactOriginal,
}
