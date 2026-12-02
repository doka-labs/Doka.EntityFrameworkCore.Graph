namespace Doka.EntityFrameworkCore.Graph;

[Flags]
internal enum GraphAdjacencyContributionDefect
{
    None = 0,
    Orientations = 1,
    OwnerOrMap = 2,
}
