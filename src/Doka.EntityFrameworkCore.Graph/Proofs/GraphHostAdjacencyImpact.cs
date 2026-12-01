namespace Doka.EntityFrameworkCore.Graph;

internal enum GraphHostAdjacencyImpact : byte
{
    Point,
    NodeBirth,
    Incident,
    Original,
    Instance,
    Auxiliary,
}
